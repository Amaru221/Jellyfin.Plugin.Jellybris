# Plugin Jellybris — almacenamiento SQLite (E4-T4)

- **Fecha:** 2026-12-16
- **Tarea:** E4-T4 — Almacenamiento persistente
- **Implementación:** `Jellyfin.Plugin.Jellybris/Services/SqliteAnnotationStore.cs`
- **Contrato:** `Jellyfin.Plugin.Jellybris/Services/IAnnotationStore.cs`
- **Paquete:** `Microsoft.Data.Sqlite` 10.0.16 (SQLitePCLRaw 2.1.14)

## Ubicación

La base de datos se guarda en la carpeta de datos del plugin dentro del
`DataPath` de Jellyfin:

```text
<Jellyfin DataPath>/Jellybris/annotations.db
```

La ruta se resuelve mediante `SqliteAnnotationStore.GetDefaultDatabasePath` y
se registra como singleton `SqliteAnnotationStore` en el contenedor DI de
Jellyfin desde `PluginServiceRegistrator`; `IAnnotationStore`,
`IReadingProgressStore`, `IClientDataBlobStore` e `IReadingSessionStore`
resuelven esa misma instancia.

## Esquema (versión 4)

La base de datos incluye cuatro tablas: `Annotations` (versión 1),
`ReadingProgress` (versión 2, E6-T1/E6-T2), `ClientDataBlobs` (versión 3,
E6-T3) y `ReadingSessions` (versión 4, E6-T4).

### Tabla `Annotations`

| Columna | Tipo SQLite | Notas |
| --- | --- | --- |
| `Id` | `TEXT` | UUID de cliente; parte de la clave primaria `(UserId, Id)`. |
| `UserId` | `TEXT` | GUID del usuario propietario; parte de la clave primaria. |
| `ItemId` | `TEXT` | GUID del elemento de biblioteca. |
| `Kind` | `TEXT` | `highlight`, `note` o `bookmark`. |
| `Format` | `TEXT` | `epub`, `pdf`, `cbz`, `cbr`, ... |
| `CfiStart` / `CfiEnd` | `TEXT` | Localizadores EPUB. |
| `Page` | `INTEGER` | Página de PDF/cómic (0 si no aplica). |
| `Rects` | `TEXT` | Array JSON de rectángulos normalizados. |
| `SelectedText` | `TEXT` | Texto seleccionado. |
| `Note` | `TEXT` | Nota libre. |
| `Color` | `INTEGER` | ARGB de 64 bits (por ejemplo `0xFFFFEB3B`). |
| `CreatedAt` | `TEXT` | ISO-8601 UTC (`O`), se conserva entre ediciones. |
| `UpdatedAt` | `TEXT` | ISO-8601 UTC (`O`) asignado por el servidor en cada escritura. |
| `DeletedAt` | `TEXT NULL` | Tombstone ISO-8601 UTC; `NULL` si está activa. |
| `Revision` | `INTEGER` | Revisión monótona por anotación (empieza en 1). |

Índices:

- `IX_Annotations_UserId_ItemId` sobre `(UserId, ItemId)`.
- `IX_Annotations_UserId_UpdatedAt` sobre `(UserId, UpdatedAt)`.
- `IX_Annotations_UpdatedAt` sobre `(UpdatedAt)`.

La clave primaria compuesta `(UserId, Id)` garantiza aislamiento estricto entre
usuarios aunque dos clientes generen el mismo UUID.

### Tabla `ReadingProgress` (esquema versión 2)

Progreso de lectura por usuario y libro con los tres niveles de E6-T1:

| Columna | Tipo SQLite | Notas |
| --- | --- | --- |
| `UserId` | `TEXT` | GUID del usuario propietario; parte de la clave primaria `(UserId, ItemId)`. |
| `ItemId` | `TEXT` | GUID del elemento de biblioteca normalizado. |
| `Percentage` | `REAL` | Porcentaje `0..100`. |
| `Position` | `TEXT` | Token opaco (CFI, offset, etc.). |
| `IsFinished` | `INTEGER` | `0`/`1`; libro marcado como terminado. |
| `CurrentPage` / `TotalPages` | `INTEGER` | Nivel 2: página actual y total. |
| `ChapterIndex` | `INTEGER` | Nivel 3: índice de capítulo. |
| `ChapterTitle` | `TEXT` | Nivel 3: título del capítulo. |
| `PageInChapter` / `TotalPagesInChapter` | `INTEGER` | Nivel 3: página dentro del capítulo y total. |
| `DeviceId` | `TEXT` | Dispositivo del último escritor. |
| `LastReadAt` | `TEXT` | ISO-8601 UTC (`O`); timestamp del evento de lectura del cliente. |
| `UpdatedAt` | `TEXT` | ISO-8601 UTC (`O`) asignado por el servidor. |
| `Revision` | `INTEGER` | Revisión monótona por `(UserId, ItemId)`; empieza en `1`. |

Índices:

- `IX_ReadingProgress_UserId_ItemId` sobre `(UserId, ItemId)`.
- `IX_ReadingProgress_UserId_UpdatedAt` sobre `(UserId, UpdatedAt)`.
- `IX_ReadingProgress_UpdatedAt` sobre `(UpdatedAt)`.

La clave primaria compuesta `(UserId, ItemId)` garantiza aislamiento entre
usuarios. La API y el conflicto `409` se documentan en `docs/plugin-progress.md`.

### Tabla `ClientDataBlobs` (esquema versión 3)

Blobs JSON opacos de cliente por usuario y libro (E6-T3):

| Columna | Tipo SQLite | Notas |
| --- | --- | --- |
| `UserId` | `TEXT` | GUID del usuario propietario; parte de la clave primaria `(UserId, ItemId)`. |
| `ItemId` | `TEXT` | GUID del elemento de biblioteca normalizado. |
| `Data` | `TEXT` | Texto JSON literal sin transformación ni inspección semántica; máximo 65 536 bytes UTF-8 validado en la API. |
| `DeviceId` | `TEXT` | Dispositivo del último escritor (`''` si no se indicó). |
| `UpdatedAt` | `TEXT` | ISO-8601 UTC (`O`); timestamp de modificación del cliente usado como vector de conflicto. |
| `ServerUpdatedAt` | `TEXT` | ISO-8601 UTC (`O`) asignado por el servidor en cada escritura aceptada. |
| `Revision` | `INTEGER` | Revisión monótona por `(UserId, ItemId)`; empieza en `1`. |

Índices:

- `IX_ClientDataBlobs_UserId_ItemId` sobre `(UserId, ItemId)`.
- `IX_ClientDataBlobs_UserId_UpdatedAt` sobre `(UserId, UpdatedAt)`.
- `IX_ClientDataBlobs_UpdatedAt` sobre `(UpdatedAt)`.

La clave primaria compuesta `(UserId, ItemId)` garantiza aislamiento entre
usuarios. La API, límites, prohibición de secretos y conflicto `409` se
documentan en `docs/plugin-blobs.md`.

### Tabla `ReadingSessions` (esquema versión 4)

Sesiones de lectura por usuario y libro (E6-T4):

| Columna | Tipo SQLite | Notas |
| --- | --- | --- |
| `Id` | `TEXT` | GUID de sesión generado por el servidor; parte de la clave primaria `(UserId, Id)`. |
| `UserId` | `TEXT` | GUID del usuario propietario. |
| `ItemId` | `TEXT` | GUID del elemento de biblioteca normalizado. |
| `DeviceId` | `TEXT` | Dispositivo que inició la sesión (`''` si no se indicó). |
| `StartedAt` | `TEXT` | ISO-8601 UTC (`O`) asignado por el servidor al hacer `start`. |
| `LastActivityAt` | `TEXT` | ISO-8601 UTC (`O`); último `start`/`heartbeat`. |
| `EndedAt` | `TEXT NULL` | ISO-8601 UTC (`O`) de cierre; `NULL` mientras está activa. En timeout coincide con `LastActivityAt`. |
| `DurationSeconds` | `INTEGER` | Duración cerrada en segundos enteros; `0` mientras está activa. |
| `Status` | `TEXT` | `active`, `ended` o `timed_out`. |

Índices:

- `IX_ReadingSessions_UserId_ItemId` sobre `(UserId, ItemId)`.
- `IX_ReadingSessions_UserId_StartedAt` sobre `(UserId, StartedAt)`.
- `IX_ReadingSessions_Status_LastActivityAt` sobre `(Status, LastActivityAt)`.

La clave primaria compuesta `(UserId, Id)` garantiza aislamiento entre
usuarios. La API, la tarea programada y el timeout configurable se documentan en
`docs/plugin-sessions.md`.

## Migraciones

- Versión actual: `CurrentSchemaVersion = 4` (v1: `Annotations`; v2:
  `ReadingProgress`; v3: `ClientDataBlobs`; v4: `ReadingSessions`).
- La versión se guarda en `PRAGMA user_version`. Al arrancar, las migraciones
  pendientes se aplican en orden y conservan los datos existentes (una BD v1
  actualiza a v2 sin perder `Annotations`).
- `InitializeAsync` es idempotente y está protegido con un semáforo.
- Si la base tiene una versión superior a la soportada, se rechaza con
  `InvalidOperationException` en lugar de abrirla a ciegas.
- Las migraciones futuras se añaden como nuevas entradas en el array
  `Migrations`; cada una se ejecuta en su propia transacción y actualiza
  `user_version`.

## Operaciones

- `GetByIdAsync`: lectura por `(UserId, Id)`.
- `ListAsync`: filtra por usuario, opcionalmente por `itemId`, y excluye
  tombstones salvo `includeDeleted = true`; orden por `CreatedAt`, `Id`.
- `UpsertAsync`: crea o actualiza una anotación conservando `CreatedAt`,
  asignando `UpdatedAt` del reloj del servidor e incrementando `Revision`.
- `UpsertManyAsync`: lote atómico para `Sync`; todos los cambios comparten
  timestamp y cada anotación actualiza su revisión dentro de la transacción.
- `SoftDeleteAsync`: crea/actualiza el tombstone con `DeletedAt = UpdatedAt` e
  incrementa `Revision`; es idempotente si ya estaba borrada.
- `GetChangesSinceAsync`: devuelve las anotaciones del usuario con
  `UpdatedAt > since`, incluidos tombstones, con filtro opcional por `itemId`.
- `CreateBackupAsync`: copia consistente mediante la API de backup online de
  SQLite (`SqliteConnection.BackupDatabase`); rechaza sobrescribir la propia BD.
- `CheckIntegrityAsync`: ejecuta `PRAGMA integrity_check`.
- `GetProgressAsync`: lectura de `ReadingProgress` por `(UserId, ItemId)`.
- `UpsertProgressAsync`: transacción atómica que lee el registro actual y, si
  `existing.LastReadAt > incoming.LastReadAt`, devuelve conflicto (`409`) con el
  estado actual sin sobrescribirlo; si no, inserta o actualiza con
  `UpdatedAt` del servidor y `Revision` incrementada. `LastReadAt` omitido usa
  el reloj del servidor.
- `UpsertProgressBatchAsync`: aplica varios registros en una única transacción
  SQLite con el mismo reloj de servidor; devuelve un resultado por entrada en
  orden, marcando conflictos individuales sin descartar las escrituras válidas
  del lote.
- `GetBlobAsync`: lectura de `ClientDataBlobs` por `(UserId, ItemId)`.
- `UpsertBlobAsync`: transacción atómica que lee el blob actual y, si
  `existing.UpdatedAt > incoming.UpdatedAt`, devuelve conflicto con el estado
  actual sin sobrescribirlo; si no, inserta o actualiza guardando `Data`
  literalmente, con `ServerUpdatedAt` del servidor y `Revision` incrementada.
  `UpdatedAt` omitido usa el reloj del servidor.
- `UpsertBlobBatchAsync`: versión por lotes de `UpsertBlobAsync` en una sola
  transacción SQLite y con el mismo reloj de servidor para todas las entradas.
- `StartSessionAsync`: crea una sesión `active` con `Id` generado por el
  servidor y `StartedAt = LastActivityAt = now`.
- `GetSessionAsync`: lectura de `ReadingSessions` por `(UserId, Id)`.
- `HeartbeatSessionAsync`: transacción atómica que actualiza `LastActivityAt`
  solo si la sesión está `active`; devuelve `Updated`, `AlreadyClosed` (con el
  registro actual) o `NotFound`.
- `EndSessionAsync`: transacción atómica que cierra una sesión `active`
  (`Status = ended`, `EndedAt = LastActivityAt = now`, `DurationSeconds =
  floor(now - StartedAt)`); si ya estaba cerrada devuelve `AlreadyClosed` con el
  registro existente (idempotente).
- `CloseInactiveSessionsAsync(timeout)`: transacción atómica que cierra las
  sesiones `active` con `LastActivityAt <= now - timeout` como `timed_out`,
  fijando `EndedAt = LastActivityAt` y `DurationSeconds = floor(LastActivityAt -
  StartedAt)`; devuelve cuántas cerró.
- `ListSessionsAsync`: lista todas las sesiones del usuario (activas y
  cerradas) ordenadas por `StartedAt` y `Id`; alimenta las estadísticas.
- `CountFinishedBooksAsync`: cuenta los elementos de `ReadingProgress` del
  usuario con `IsFinished = 1`.

## Concurrencia y recuperación

- Cada operación abre su propia conexión con `Pooling = true`.
- `PRAGMA busy_timeout = 5000`, `PRAGMA foreign_keys = ON` y
  `PRAGMA journal_mode = WAL` para reducir bloqueos con accesos concurrentes.
- Las escrituras y los lotes se ejecutan dentro de transacciones SQLite.
- Las copias de seguridad se pueden hacer con `CreateBackupAsync`; para
  restaurar, detener Jellyfin, sustituir `annotations.db` (y retirar los
  ficheros `-wal`/`-shm` asociados) por la copia y volver a arrancar. La copia
  se puede verificar con `CheckIntegrityAsync` o abriéndola con una nueva
  instancia de `SqliteAnnotationStore`.

## Pruebas

`Jellyfin.Plugin.Jellybris.Tests/SqliteAnnotationStoreTests.cs` cubre
esquema/índices/versión, round-trip de todos los campos, revisión y timestamps,
aislamiento entre usuarios, filtros, cambios incrementales con tombstones,
borrado lógico idempotente/restauración, lotes atómicos, backup legible e
integridad, y persistencia entre instancias.

`Jellyfin.Plugin.Jellybris.Tests/ReadingProgressStoreTests.cs` cubre el esquema
v2, la migración v1→v2 conservando anotaciones, el round-trip de los tres
niveles, la detección de conflictos por `lastReadAt`, el aislamiento por
usuario/libro, la persistencia entre instancias, los backups y el lote
transaccional (`UpsertProgressBatchAsync`) con conflictos por elemento.

`Jellyfin.Plugin.Jellybris.Tests/ClientDataBlobStoreTests.cs` cubre el esquema
v3, la migración v2→v3 conservando el progreso, el almacenamiento literal de
JSON, la detección de conflictos por `updatedAt`, el aislamiento
usuario/libro, el lote transaccional (`UpsertBlobBatchAsync`), la persistencia
entre instancias y los backups.

`Jellyfin.Plugin.Jellybris.Tests/ReadingSessionStoreTests.cs` cubre el esquema
v4, la migración v3→v4 conservando blobs, el ciclo de vida de sesiones,
duración, idempotencia, aislamiento, cierre por inactividad, persistencia y
backups. `ReadingStatisticsServiceTests` cubre la agregación de estadísticas
(sesiones + progreso) y `ReadingStatisticsControllerTests` el endpoint de solo
lectura.
