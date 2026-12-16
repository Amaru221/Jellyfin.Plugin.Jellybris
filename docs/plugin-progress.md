# Plugin Jellybris - sincronización de progreso de lectura (E6-T1 / E6-T2)

- **Fecha:** 2026-12-16
- **Tareas:**
  - E6-T1 - Reading Progress Sync (3 niveles + conflicto 409)
  - E6-T2 - Batch Progress Sync (`PUT /Jellybris/Progress/batch`)
- **Controlador:** `Jellyfin.Plugin.Jellybris/Controllers/ProgressController.cs`
- **Contrato de almacenamiento:** `Jellyfin.Plugin.Jellybris/Services/IReadingProgressStore.cs`
- **Implementación:** `Jellyfin.Plugin.Jellybris/Services/SqliteAnnotationStore.cs`
- **DTOs:** `Jellyfin.Plugin.Jellybris/Models/ReadingProgressDtos.cs`
- **Registro persistente:** `Jellyfin.Plugin.Jellybris/Models/ReadingProgressRecord.cs`
- **Validación:** `Jellyfin.Plugin.Jellybris/Validation/ReadingProgressValidator.cs`

## Autenticación y acceso

- Todas las rutas usan `[Authorize]` y `[ApiController]`.
- El usuario propietario se obtiene **siempre** de la identidad autenticada por
  Jellyfin (claim `Jellyfin-UserId`, con `ClaimTypes.NameIdentifier` como
  alternativa). Nunca se acepta `userId` desde la ruta, query ni cuerpo.
- Antes de leer o escribir se comprueba el acceso al elemento mediante
  `ILibraryManager.GetItemById<BaseItem>(itemId, userId)`.
- La clave primaria de almacenamiento es `(UserId, ItemId)`: cada usuario tiene
  su propio progreso por libro y no puede leer ni modificar el de otro.

## Endpoints

Base: `/Jellybris/Progress`

| Método | Ruta | Descripción |
| --- | --- | --- |
| `GET` | `/Jellybris/Progress/{itemId}` | Devuelve el progreso del usuario autenticado para el libro. |
| `PUT` | `/Jellybris/Progress/{itemId}` | Crea o actualiza el progreso del usuario autenticado para el libro. |
| `PUT` | `/Jellybris/Progress/batch` | Crea o actualiza hasta 100 libros en una sola petición offline-first. |

- `{itemId}` debe ser un GUID no vacío (se normaliza a minúsculas).
- `GET` devuelve `404` con `ApiErrorResponse code="not_found"` si todavía no hay
  progreso guardado para ese usuario y libro.
- `PUT` devuelve `200` con el progreso guardado, o `409 Conflict` con el estado
  actual del servidor cuando el `lastReadAt` recibido es más antiguo.

### Cuerpo de escritura (`ReadingProgressUpdateRequest`)

```json
{
  "percentage": 42.5,
  "position": "epubcfi(/6/14!/4/2/8/1:5)",
  "isFinished": false,
  "currentPage": 12,
  "totalPages": 40,
  "chapterIndex": 3,
  "chapterTitle": "Chapter Four",
  "pageInChapter": 2,
  "totalPagesInChapter": 9,
  "deviceId": "phone-1",
  "lastReadAt": "2026-12-16T10:00:00.0000000Z"
}
```

Los campos cubren los tres niveles de progreso:

| Nivel | Campos | Uso |
| --- | --- | --- |
| 1 - Universal | `percentage` (`0..100`), `position` (token opaco: CFI, offset, etc.), `isFinished` | Cualquier formato. |
| 2 - Página | `currentPage`, `totalPages` | PDF, CBZ/CBR y formatos paginados. |
| 3 - Capítulo | `chapterIndex`, `chapterTitle`, `pageInChapter`, `totalPagesInChapter` | EPUB, FB2 y formatos con capítulos. |

Metadatos:

- `lastReadAt` (opcional): timestamp UTC del último evento de lectura en el
  cliente. Si se omite o es `null`, el servidor usa su propio reloj. Es el
  vector de detección de conflictos (ver abajo).
- `deviceId` (opcional): identificador del dispositivo que realizó la lectura.
- `itemId`, `userId`, `updatedAt`, `revision` no se aceptan del cliente: se
  derivan de la ruta, la identidad autenticada y el servidor.

### Respuesta (`ReadingProgressDto`)

```json
{
  "userId": "11111111-1111-1111-1111-111111111111",
  "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
  "percentage": 42.5,
  "position": "epubcfi(/6/14!/4/2/8/1:5)",
  "isFinished": false,
  "currentPage": 12,
  "totalPages": 40,
  "chapterIndex": 3,
  "chapterTitle": "Chapter Four",
  "pageInChapter": 2,
  "totalPagesInChapter": 9,
  "deviceId": "phone-1",
  "lastReadAt": "2026-12-16T10:00:00.0000000Z",
  "updatedAt": "2026-12-16T10:05:00.0000000Z",
  "revision": 1
}
```

- `revision` es monótona por `(UserId, ItemId)` y empieza en `1`.
- `updatedAt` es siempre el reloj del servidor en cada escritura aceptada.
- `lastReadAt` conserva el timestamp del cliente (o el del servidor si se omitió).

## Detección de conflictos (`409 Conflict`)

La escritura es atómica en SQLite (`UpsertProgressAsync` lee y escribe dentro de
la misma transacción):

1. Si existe un registro del usuario para el libro y su `LastReadAt` almacenado
   es **mayor** que el `lastReadAt` entrante, la escritura se rechaza y se
   devuelve `409 Conflict` con el `ReadingProgressDto` **actual del servidor**
   como cuerpo (sin envoltorio), para que el cliente pueda fusionar sin perder
   progreso.
2. Si el `lastReadAt` entrante es igual o más reciente que el almacenado, la
   escritura se acepta, incrementa `revision` y actualiza `updatedAt`.
3. Si no existe registro previo, se crea con `revision = 1`.

El registro almacenado no se modifica en un conflicto. Un conflicto no es un
error de validación ni de acceso: indica que el cliente debe reconciliar su
estado con el cuerpo devuelto.

## Actualización masiva (`PUT /Jellybris/Progress/batch`)

Permite reconciliar al reconectar hasta **100 libros** en una sola petición.

### Cuerpo (`ReadingProgressBatchRequest`)

```json
{
  "changes": [
    {
      "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
      "percentage": 42.5,
      "position": "epubcfi(/6/14!/4/2/8/1:5)",
      "isFinished": false,
      "currentPage": 12,
      "totalPages": 40,
      "chapterIndex": 3,
      "chapterTitle": "Chapter Four",
      "pageInChapter": 2,
      "totalPagesInChapter": 9,
      "deviceId": "phone-1",
      "lastReadAt": "2026-12-16T10:00:00.0000000Z"
    }
  ]
}
```

- `changes` es un array de hasta 100 entradas; `[]` es válido y devuelve
  `applied = 0`, `conflicts = 0`, `results = []`.
- Cada entrada tiene los mismos campos que `PUT /Progress/{itemId}` más su
  `itemId` (GUID válido y no vacío).
- No se permiten `itemId` duplicados dentro del lote (comparados como GUID, sin
  distinguir mayúsculas/minúsculas). Se rechaza el lote completo con `400`.
- Validación y control de acceso son previos a cualquier escritura: si una
  entrada es inválida o el usuario no tiene acceso a su `itemId`, se rechaza el
  lote completo (`400`/`403`) sin aplicar cambios parciales.
- Las escrituras válidas se aplican en una única transacción SQLite; los
  conflictos por `lastReadAt` **no** descartan los demás cambios del lote.

### Respuesta (`ReadingProgressBatchResponse`)

La respuesta es siempre `200 OK` cuando el lote es válido y accesible, aunque
existan conflictos; cada resultado se devuelve en el mismo orden que `changes`:

```json
{
  "applied": 1,
  "conflicts": 1,
  "results": [
    {
      "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
      "conflict": false,
      "progress": {
        "userId": "11111111-1111-1111-1111-111111111111",
        "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
        "percentage": 42.5,
        "revision": 2
      }
    },
    {
      "itemId": "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
      "conflict": true,
      "progress": {
        "userId": "11111111-1111-1111-1111-111111111111",
        "itemId": "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
        "percentage": 80,
        "revision": 1
      }
    }
  ]
}
```

- `conflict = false`: la entrada se guardó; `progress` es el `ReadingProgressDto`
  resultante.
- `conflict = true`: la entrada tenía un `lastReadAt` más antiguo que el
  almacenado; no se sobrescribió y `progress` contiene el estado actual del
  servidor para que el cliente lo fusione.
- `applied` cuenta las entradas guardadas y `conflicts` las rechazadas por
  conflicto.
- `lastReadAt` omitido o `null` usa el reloj del servidor (el mismo instante
  para todo el lote).

## Validación y límites

Centralizada en `ReadingProgressValidator`:

| Campo | Regla |
| --- | --- |
| `percentage` | Número finito entre `0` y `100` (rechaza `NaN` e infinitos). |
| `position` | Opcional; máximo 1024 caracteres; sin caracteres de control. |
| `currentPage` / `totalPages` | Enteros entre `0` y `1 000 000`; si `totalPages > 0`, `currentPage <= totalPages`. |
| `chapterIndex` | Entero entre `0` y `1 000 000`. |
| `chapterTitle` | Opcional; máximo 500 caracteres; permite `\n`, `\r` y `\t`, sin otros caracteres de control. |
| `pageInChapter` / `totalPagesInChapter` | Enteros entre `0` y `1 000 000`; si `totalPagesInChapter > 0`, `pageInChapter <= totalPagesInChapter`. |
| `deviceId` | Opcional; máximo 128 caracteres; sin caracteres de control. |
| `lastReadAt` | Opcional; si se envía debe ser un timestamp válido distinto de `default`. |
| `changes` (batch) | Array de hasta 100 entradas; cada una con `itemId` GUID válido y único, y el resto de reglas anteriores. |

Los textos (`position`, `chapterTitle`, `deviceId`) se recortan en los extremos.

## Códigos de error

| Código | `code` | Situación |
| --- | --- | --- |
| `200` | - | Lectura, escritura o lote correctos (los conflictos del lote van por elemento en `results`). |
| `400` | `validation_error` | `itemId` no es GUID válido, cuerpo ausente o inválido, límites superados, lote con más de 100 entradas, `itemId` inválido/duplicado o entrada inválida. |
| `401` | - | Sin identidad autenticada o claim de usuario válido. |
| `403` | - | El `itemId` no existe o el usuario no tiene acceso a él (en batch, cualquier entrada inaccesible rechaza el lote sin escrituras parciales). |
| `404` | `not_found` | No hay progreso guardado para ese usuario y libro (`GET`). |
| `409` | - | `lastReadAt` entrante más antiguo que el del servidor en `PUT /Progress/{itemId}`; el cuerpo es el `ReadingProgressDto` actual. |

## Pruebas

- `ReadingProgressStoreTests`: migración v1→v2, esquema/índices, round-trip de
  los 3 niveles, revisión/timestamps, `lastReadAt` omitido, conflicto sin
  sobrescritura, `lastReadAt` igual/nuevo, aislamiento por usuario/libro,
  persistencia entre instancias, backups y lote transaccional con conflictos
  por elemento sin perder cambios válidos.
- `ProgressControllerTests`: atributos/rutas, autenticación, validación de ruta
  y cuerpo, acceso al elemento, `userId` derivado del claim, `404`, `409` con
  estado actual, reloj del servidor, contrato JSON camelCase y batch
  (`PUT /batch`): límite de 100, duplicados, rechazo atómico por acceso,
  aplicación de cambios válidos y reporte de conflictos por elemento.
- `ReadingProgressValidatorTests`: límites, `NaN`/infinitos, páginas/capítulos,
  textos de control, `lastReadAt` y validación de lotes (tamaño, nulos,
  `itemId` inválidos/duplicados, errores internos con índice).
- `PluginServiceRegistratorTests`: `IReadingProgressStore` y `IAnnotationStore`
  resuelven la misma instancia singleton de `SqliteAnnotationStore`.
