# Plugin Jellybris - estadísticas de lectura (E6-T5)

- **Fecha:** 2026-12-16
- **Tarea:** E6-T5 - Reading Statistics
- **Controlador:** `Jellyfin.Plugin.Jellybris/Controllers/StatisticsController.cs`
- **Servicio:** `Jellyfin.Plugin.Jellybris/Services/ReadingStatisticsService.cs`
- **Calculadora de agregación:** `Jellyfin.Plugin.Jellybris/Services/ReadingStatisticsCalculator.cs`
- **DTOs:** `Jellyfin.Plugin.Jellybris/Models/ReadingStatisticsDtos.cs`
- **Fuentes de datos:** `IReadingSessionStore.ListSessionsAsync` y
  `IReadingProgressStore.CountFinishedBooksAsync` (SQLite, ver
  `docs/plugin-storage.md`)

## Endpoint

Base: `/Jellybris/Statistics`

| Método | Ruta | Descripción |
| --- | --- | --- |
| `GET` | `/Jellybris/Statistics` | Devuelve las estadísticas del usuario autenticado (solo lectura). |

- Ruta autenticada (`[Authorize]` + `[ApiController]`).
- El usuario se obtiene **siempre** de la identidad autenticada por Jellyfin
  (claim `Jellyfin-UserId`, con `ClaimTypes.NameIdentifier` como alternativa);
  nunca se acepta `userId` por query, ruta ni cuerpo.
- Cada usuario solo ve sus propias estadísticas (sesiones y progreso aislados
  por `UserId` en SQLite).
- No tiene efectos secundarios ni escribe en la base de datos.
- Sin identidad autenticada o claim válido devuelve `401`.

## Respuesta (`ReadingStatisticsDto`)

```json
{
  "totalReadingSeconds": 1300,
  "totalSessions": 6,
  "booksFinished": 2,
  "activeDays": 4,
  "dailyAverageSeconds": 325,
  "currentStreakDays": 3,
  "longestStreakDays": 5,
  "last30Days": [
    { "date": "2026-11-17", "readingSeconds": 0, "sessions": 0 },
    { "date": "2026-11-18", "readingSeconds": 120, "sessions": 1 }
  ],
  "timePerBook": [
    { "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", "readingSeconds": 1020, "sessions": 3 },
    { "itemId": "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb", "readingSeconds": 280, "sessions": 3 }
  ]
}
```

- `last30Days` contiene siempre **30 entradas**, de la más antigua a la más
  reciente, terminando en el día UTC actual, incluidos los días sin actividad
  (`readingSeconds = 0`, `sessions = 0`).

## Semántica de cálculo

Las estadísticas se calculan en `ReadingStatisticsCalculator` a partir de todas
las sesiones del usuario (`ReadingSessions`) y del progreso
(`ReadingProgress`), usando el reloj UTC del servidor:

| Campo | Cálculo |
| --- | --- |
| Duración efectiva de sesión | Sesiones cerradas (`ended`/`timed_out`): `durationSeconds`. Sesiones `active`: `floor(lastActivityAt - startedAt)` (tiempo conocido hasta el último `start`/`heartbeat`; una sesión recién iniciada contribuye `0`). Nunca negativa. |
| `totalReadingSeconds` | Suma de la duración efectiva de todas las sesiones del usuario. |
| `totalSessions` | Número total de sesiones del usuario (activas y cerradas), incluidas las de duración `0`. |
| `booksFinished` | Número de elementos de `ReadingProgress` del usuario con `isFinished = true`. |
| `activeDays` | Número de días UTC distintos (según `startedAt` de la sesión) con `readingSeconds > 0`. |
| `dailyAverageSeconds` | `totalReadingSeconds / activeDays`, redondeado a 2 decimales (`AwayFromZero`); `0` si no hay días activos. |
| `currentStreakDays` | Días consecutivos con actividad terminando en el día UTC actual; si hoy aún no hay actividad, cuenta la racha que termina ayer. Si no hay actividad hoy ni ayer, es `0`. |
| `longestStreakDays` | Racha máxima de días UTC consecutivos con actividad en todo el historial. |
| `last30Days` | Desglose diario de los últimos 30 días UTC (desde `hoy - 29` hasta `hoy`), con `readingSeconds` y número de sesiones iniciadas cada día. |
| `timePerBook` | Agrupado por `itemId`: suma de duración efectiva y número de sesiones; ordenado por `readingSeconds` descendente y, a empate, por `itemId` ascendente. |

Reglas de coherencia:

- Cada sesión se atribuye al día UTC de su `startedAt` (no se reparte entre
  días si cruza medianoche) y a su `itemId`.
- Las sesiones con duración `0` cuentan en `totalSessions`, `sessions` diario y
  `sessions` por libro, pero no convierten un día en activo ni afectan a las
  rachas ni a `activeDays`.
- `last30Days` incluye los 30 días naturales completos aunque el usuario no
  tenga sesiones; las rachas y `activeDays` usan todo el historial, no solo la
  ventana de 30 días.
- Las fechas de `last30Days` usan formato ISO `yyyy-MM-dd`.

## Errores

| Código | `code` | Situación |
| --- | --- | --- |
| `200` | - | Estadísticas del usuario autenticado. |
| `401` | - | Sin identidad autenticada o claim de usuario válido. |

## Pruebas

- `ReadingStatisticsServiceTests`:
  - `ReadingStatisticsCalculator.Compute` sin datos: ceros, 30 días vacíos,
    `dailyAverageSeconds = 0`, `timePerBook` vacío.
  - Agregación completa: totales, sesión activa con duración efectiva hasta
    `lastActivityAt`, `booksFinished`, `activeDays`, media diaria, rachas,
    ventana de 30 días con días activos/vacíos con sesiones de duración 0,
    `timePerBook` y ordenación.
  - Racha actual terminando ayer, racha actual `0` si la última actividad es
    anterior a ayer, y racha más larga histórica mayor que la actual.
  - Redondeo de la media diaria a 2 decimales.
  - Integración con SQLite real y reloj controlado: sesiones cerradas, sesión
    activa con heartbeat, progreso terminado/no terminado y aislamiento entre
    usuarios.
- `ReadingStatisticsControllerTests`: atributos/ruta de solo lectura `GET`,
  `401` sin autenticación, `userId` derivado de claims (`Jellyfin-UserId` y
  `ClaimTypes.NameIdentifier`), aislamiento entre usuarios y contrato JSON
  camelCase con fechas ISO.
- `PluginServiceRegistratorTests`: `ReadingStatisticsService` registrado como
  singleton y resoluble desde DI.
