# Panel de administración y diagnóstico del plugin (E7-T6)

- **Fecha:** 2026-12-16
- **Tarea:** E7-T6 — Panel de administración y diagnóstico del plugin en Jellyfin
- **Página dashboard:** `Jellyfin.Plugin.Jellybris/Configuration/configPage.html`
  (recurso embebido `Jellyfin.Plugin.Jellybris.Configuration.configPage.html`,
  expuesto mediante `Plugin.GetPages()` / `IHasWebPages`).
- **API:** `Jellyfin.Plugin.Jellybris/Controllers/AdminController.cs`
  (`/Jellybris/Admin`, `[Authorize(Policy = "RequiresElevation")]`).
- **Diagnóstico/backup/restore SQLite:** `SqliteAnnotationStore` implementa
  `IAdminStore`.
- **Versión:** `0.2.2.0`.

## Página de configuración (solo administradores)

Accesible desde **Dashboard → Plugins → Jellybris** (página de configuración
del plugin). Muestra y permite:

- **Estado y compatibilidad:** nombre/id/versión del plugin, estado (`Active` o
  `UnsupportedAbi`), `TargetAbi`, rango `MinServerVersion`–`MaxServerVersion`,
  versión probada, runtime .NET y nota de compatibilidad.
- **Módulos:** activar/desactivar anotaciones, progreso de lectura, client data
  blobs, sesiones de lectura y estadísticas. Los módulos desactivados responden
  `503 Service Unavailable` con `ApiErrorResponse code="module_disabled"` en su
  API correspondiente.
- **Límites:** cambios máximos por sync de anotaciones, entradas máximas por
  batch de progreso y de blobs, y bytes máximos por blob JSON. Se aplican en
  los controladores mediante validadores con límites opcionales.
- **Timeout de sesiones:** `InactiveSessionTimeoutMinutes` (1–10080) usado por
  la tarea programada que cierra sesiones inactivas.
- **Base de datos:** tamaño de la BD + WAL/SHM, versión de esquema
  (`user_version` actual vs soportada), resultado de `PRAGMA integrity_check`,
  y recuentos de anotaciones, progreso, blobs, sesiones y sesiones activas.
- **Backup:** descarga un archivo SQLite consistente mediante
  `SqliteConnection.BackupDatabase` con nombre `jellybris-backup-<fecha>.db`,
  tamaño y SHA-256.
- **Restore:** sube un `.db`; el servidor valida base64, SHA-256 opcional,
  integridad SQLite, versión de esquema (rechaza versiones más nuevas) y aplica
  el backup con migración automática si es de una versión anterior.

## Endpoints (`/Jellybris/Admin`, requieren elevación)

| Método | Ruta | Descripción |
| --- | --- | --- |
| `GET` | `/Jellybris/Admin/Status` | Estado del plugin/ABI, configuración, límites y diagnóstico SQLite. |
| `PUT` | `/Jellybris/Admin/Configuration` | Actualización parcial validada de módulos, límites y timeout; devuelve el estado. |
| `GET` | `/Jellybris/Admin/Backup` | Backup SQLite en base64 con SHA-256 y metadatos. |
| `POST` | `/Jellybris/Admin/Restore` | Restaura un backup validado (`contentBase64`, `sha256` opcional). |

## Diagnóstico de compatibilidad

- `PluginInfoService` lee `TargetAbi`, `MinServerVersion`,
  `MaxServerVersion` y `TestedServerVersion` desde `plugin.xml` embebido/copiado
  junto al ensamblado, expone el runtime .NET y calcula `AbiCompatible`
  (`net10.0`).
- Si el runtime no es compatible el estado aparece como `UnsupportedAbi` con
  una nota clara para el administrador.

## Pruebas

- `AdminControllerTests`: atributo `RequiresElevation` y rutas; página
  embebida y `IHasWebPages`; valores efectivos/clamps de configuración; estado
  con metadatos/ABI/diagnóstico; actualización parcial, rechazo de valores fuera
  de rango y error 500 al guardar; round-trip de backup/restore SQLite y rechazo
  de base64/SHA/archivo corrupto/esquema más nuevo; módulos desactivados
  devuelven `503 module_disabled` en todos los controladores; límites
  configurados aplicados en anotaciones/progreso/blobs.
- `SqliteAnnotationStore` y pruebas existentes: 142/142 en verde.
