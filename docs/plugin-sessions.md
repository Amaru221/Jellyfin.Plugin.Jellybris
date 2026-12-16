# Plugin Jellybris - sesiones de lectura (E6-T4)

- **Fecha:** 2026-12-16
- **Tarea:** E6-T4 - Reading Sessions
- **Controlador:** `Jellyfin.Plugin.Jellybris/Controllers/SessionsController.cs`
- **Contrato de almacenamiento:** `Jellyfin.Plugin.Jellybris/Services/IReadingSessionStore.cs`
- **Implementación:** `Jellyfin.Plugin.Jellybris/Services/SqliteAnnotationStore.cs`
- **DTOs:** `Jellyfin.Plugin.Jellybris/Models/ReadingSessionDtos.cs`
- **Registro persistente:** `Jellyfin.Plugin.Jellybris/Models/ReadingSessionRecord.cs`
- **Validación:** `Jellyfin.Plugin.Jellybris/Validation/ReadingSessionValidator.cs`
- **Tarea programada:** `Jellyfin.Plugin.Jellybris/Tasks/CloseInactiveReadingSessionsTask.cs`
- **Configuración:** `Jellyfin.Plugin.Jellybris/Configuration/PluginConfiguration.cs`

## Autenticación y acceso

- Todas las rutas usan `[Authorize]` y `[ApiController]`.
- El usuario propietario se obtiene **siempre** de la identidad autenticada por
  Jellyfin (claim `Jellyfin-UserId`, con `ClaimTypes.NameIdentifier` como
  alternativa). Nunca se acepta `userId` desde la ruta, query ni cuerpo.
- `start` valida el acceso al `itemId` mediante
  `ILibraryManager.GetItemById<BaseItem>(itemId, userId)`.
- `heartbeat` y `end` recuperan la sesión por `(UserId, sessionId)`: una sesión
  de otro usuario responde `404` (no se revela su existencia). Antes de mutarla
  se vuelve a comprobar el acceso al libro de la sesión (`403` si se revocó).
- La clave primaria de almacenamiento es `(UserId, Id)`, garantizando
  aislamiento estricto entre usuarios.

## Endpoints

Base: `/Jellybris/Sessions`

| Método | Ruta | Descripción |
| --- | --- | --- |
| `POST` | `/Jellybris/Sessions/start` | Inicia una sesión de lectura activa para el usuario autenticado. |
| `POST` | `/Jellybris/Sessions/{sessionId}/heartbeat` | Registra actividad en una sesión activa; devuelve `409` si ya está cerrada. |
| `POST` | `/Jellybris/Sessions/{sessionId}/end` | Cierra una sesión activa; es idempotente si ya estaba cerrada. |

### Inicio (`POST /Jellybris/Sessions/start`)

```json
{
  "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
  "deviceId": "phone-1"
}
```

- `itemId` es obligatorio y debe ser un GUID no vacío; se normaliza a minúsculas.
- `deviceId` es opcional (máximo 128 caracteres, sin caracteres de control, se
  recorta en los extremos).
- El servidor genera el `sessionId` y asigna `startedAt` y `lastActivityAt`
  con su propio reloj. La sesión nace con `status = "active"`, `endedAt = null`
  y `durationSeconds = 0`.

Respuesta `200 OK` (`ReadingSessionDto`):

```json
{
  "sessionId": "99999999-9999-9999-9999-999999999999",
  "userId": "11111111-1111-1111-1111-111111111111",
  "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
  "deviceId": "phone-1",
  "startedAt": "2026-12-16T10:00:00.0000000Z",
  "lastActivityAt": "2026-12-16T10:00:00.0000000Z",
  "endedAt": null,
  "durationSeconds": 0,
  "status": "active"
}
```

### Heartbeat (`POST /Jellybris/Sessions/{sessionId}/heartbeat`)

- `sessionId` debe ser un GUID no vacío (`400` si no lo es).
- Si la sesión no existe para el usuario autenticado: `404` con
  `ApiErrorResponse code="not_found"`.
- Si está activa: actualiza `lastActivityAt` al reloj del servidor y devuelve
  `200` con el `ReadingSessionDto` actualizado.
- Si ya está cerrada (`ended` o `timed_out`): no se modifica y se devuelve
  `409 Conflict` con el `ReadingSessionDto` actual como cuerpo, para que el
  cliente sepa que la sesión terminó.

### Fin (`POST /Jellybris/Sessions/{sessionId}/end`)

- `sessionId` debe ser un GUID no vacío (`400` si no lo es).
- Si la sesión no existe para el usuario autenticado: `404`.
- Si está activa: asigna `endedAt = now`, `lastActivityAt = now`,
  `durationSeconds = floor(now - startedAt)` y `status = "ended"`, y devuelve
  `200` con el `ReadingSessionDto`.
- Si ya está cerrada (`ended` o `timed_out`): es idempotente y devuelve `200`
  con la sesión cerrada sin cambios.

### Estados

| `status` | Significado |
| --- | --- |
| `active` | Sesión abierta; admite `heartbeat` y `end`. |
| `ended` | Cerrada explícitamente por el cliente con `end`. |
| `timed_out` | Cerrada automáticamente por la tarea programada por inactividad. |

- `durationSeconds` es la duración en segundos enteros; `0` mientras está activa.
- En sesiones cerradas por timeout, `endedAt` es `lastActivityAt` y
  `durationSeconds` es `floor(lastActivityAt - startedAt)`, de modo que el
  tiempo inactivo posterior al último heartbeat no se cuenta como lectura.

## Cierre automático y configuración

`CloseInactiveReadingSessionsTask` implementa `IScheduledTask` de Jellyfin y se
registra como singleton en el contenedor DI (`IScheduledTask`).

- **Key:** `JellybrisCloseInactiveReadingSessions`.
- **Categoría:** `Jellybris`.
- **Trigger por defecto:** intervalo de **1 minuto**.
- En cada ejecución lee el timeout configurado y llama a
  `CloseInactiveSessionsAsync(timeout)`: cierra toda sesión `active` cuyo
  `lastActivityAt <= now - timeout` (es decir, con al menos el timeout de
  inactividad), marcándola como `timed_out`.

La configuración vive en `PluginConfiguration` (`Jellyfin.Plugin.Jellybris.Configuration`):

| Propiedad | Valor por defecto | Rango | Notas |
| --- | --- | --- | --- |
| `InactiveSessionTimeoutMinutes` | `30` | `1..10080` (7 días) | Minutos sin actividad para cerrar sesiones activas. Valores `<= 0` usan el valor por defecto `30`; los superiores al máximo se limitan a `10080`. |

`ReadingSessionTimeoutProvider` resuelve el timeout efectivo desde la
configuración viva del plugin (`Plugin.Instance.Configuration`), con fallback
a `30` minutos si el plugin no está inicializado.

## Validación y errores

`ReadingSessionValidator.ValidateStart`:

| Campo | Regla |
| --- | --- |
| `itemId` | Obligatorio; GUID válido y no vacío. |
| `deviceId` | Opcional; máximo 128 caracteres; sin caracteres de control. |

| Código | `code` | Situación |
| --- | --- | --- |
| `200` | - | Operación correcta (`start`, `heartbeat` activo, `end` activo o idempotente). |
| `400` | `validation_error` | Cuerpo ausente, `itemId` inválido, `deviceId` inválido o `sessionId` no GUID. |
| `401` | - | Sin identidad autenticada o claim de usuario válido. |
| `403` | - | El usuario no tiene acceso al libro (`start`) o se revocó el acceso a la sesión (`heartbeat`/`end`). |
| `404` | `not_found` | Sesión inexistente o perteneciente a otro usuario. |
| `409` | - | `heartbeat` sobre una sesión ya cerrada; el cuerpo es el `ReadingSessionDto` actual. |

## Pruebas

- `ReadingSessionStoreTests`: esquema v4/índices, migración v3→v4 conservando
  blobs, `start`/`heartbeat`/`end`, duración, idempotencia de `end`, rechazo de
  heartbeat tras cierre, aislamiento entre usuarios, cierre por inactividad
  (límite exacto, `EndedAt = LastActivityAt`, duración hasta la última
  actividad, no recierre de sesiones cerradas) y persistencia/backups.
- `ReadingSessionControllerTests`: rutas/atributos, autenticación, validación,
  acceso al libro, `userId` derivado de claims, `404`, `409` con sesión cerrada,
  idempotencia de `end`, `timed_out`, revocación de acceso y contrato JSON.
- `ReadingSessionValidatorTests`: `itemId` y `deviceId`.
- `ReadingSessionTaskTests`: configuración por defecto/clampeo, proveedor de
  timeout, metadatos/trigger de la tarea programada y cierre automático con
  timeout configurado.
- `PluginServiceRegistratorTests`: `IReadingSessionStore` comparte la instancia
  de `SqliteAnnotationStore`; `IScheduledTask` resuelve
  `CloseInactiveReadingSessionsTask` como singleton.
