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
se registra como singleton `IAnnotationStore` en el contenedor DI de Jellyfin
desde `PluginServiceRegistrator`.

## Esquema (versión 1)

Tabla `Annotations`:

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

## Migraciones

- Versión actual: `CurrentSchemaVersion = 1`.
- La versión se guarda en `PRAGMA user_version`.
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
