# Panel de administración y diagnóstico del plugin

- **Página dashboard:** `Jellyfin.Plugin.Jellybris/Configuration/configPage.html`
  (recurso embebido `Jellyfin.Plugin.Jellybris.Configuration.configPage.html`,
  expuesto mediante `Plugin.GetPages()` / `IHasWebPages`).
- **API:** `Jellyfin.Plugin.Jellybris/Controllers/AdminController.cs`
  (`/Jellybris/Admin`, `[Authorize(Policy = "RequiresElevation")]`).
- **Diagnóstico/backup/restore SQLite:** `SqliteAnnotationStore` implementa
  `IAdminStore`.
- **Persistencia entre actualizaciones:** `PluginConfigurationSnapshot` +
  `Plugin.SaveConfiguration` / `PluginConfigurationStore`.
- **Versión:** `0.2.7.0`.

## Página de configuración (solo administradores)

Accesible desde **Dashboard → Plugins → Jellybris**. La interfaz se adapta al
tema claro/oscuro de Jellyfin, usa variables de color del servidor cuando
están disponibles y ofrece un diseño responsive para escritorio y móvil.

### Cabecera y resumen

- Identidad del plugin, estado (`Activo` / `ABI no compatible`) y botón de
  actualización con aviso si hay cambios sin guardar.
- Tarjetas de resumen: versión, módulos activos, salud de la base de datos y
  compatibilidad con Jellyfin.
- Esqueleto de carga, estado de error con reintento y avisos tipo toast
  accesibles (`aria-live`).

### Módulos de sincronización

Interruptores con descripción para activar/desactivar:

- **Anotaciones:** subrayados, notas y marcapáginas por usuario y libro.
- **Progreso de lectura:** posición por libro, Continuar leyendo y lotes con
  resolución de conflictos `409`.
- **Client Data Blobs:** ajustes del lector, logros, valoraciones y datos
  propios del cliente. Incluye una tarjeta informativa de **Logros y
  valoraciones**, que se sincronizan mediante los blobs globales reservados y
  requieren este módulo activo.
- **Sesiones de lectura:** inicio, latido y cierre automático por inactividad.
- **Estadísticas:** tiempo total, sesiones, libros terminados, rachas y
  actividad reciente.
- **Favoritos:** lista por usuario con tombstones y sincronización.

Los módulos desactivados responden `503 Service Unavailable` con
`ApiErrorResponse code="module_disabled"` en su API correspondiente.

### Sesiones y límites

- **Timeout de inactividad:** `InactiveSessionTimeoutMinutes` (`1–10080`),
  con presets de 15 min, 30 min, 1 hora y 4 horas, validación en vivo y valor
  efectivo visible.
- **Límites de sincronización:** cambios máximos por sync de anotaciones,
  entradas por lote de progreso y de blobs, y bytes máximos por blob JSON
  (`1024–1048576`), con equivalencia legible (por ejemplo `64 KiB`) y botón
  para restaurar los valores recomendados.
- **Barra de guardado sticky:** indica si hay cambios pendientes, valida los
  campos antes de guardar, permite descartar cambios y deshabilita el guardado
  cuando no hay nada que aplicar. Los cambios sin guardar también avisan al
  cerrar/recargar la página.

### Diagnóstico y copias de seguridad

- **Base de datos:** tamaño total con desglose de archivo principal, WAL y SHM
  (barra visual y leyenda), esquema (`user_version` actual vs soportada),
  resultado de `PRAGMA integrity_check` y recuentos de anotaciones, progreso,
  blobs, sesiones (incluidas activas) y favoritos.
- **Backup:** descarga un archivo SQLite consistente mediante
  `SqliteConnection.BackupDatabase` con nombre `jellybris-backup-<fecha>.db`,
  tamaño y SHA-256.
- **Restore:** selector de archivo con arrastrar y soltar, confirmación modal
  destructiva, validación en servidor de base64, SHA-256 opcional, integridad
  SQLite y versión de esquema (rechaza versiones más nuevas); aplica el backup
  con migración automática si es de una versión anterior.

### Conservación de configuración al actualizar

- La configuración vive en el XML de Jellyfin (`Jellybris.xml`) y, además, el
  plugin mantiene un snapshot independiente de la versión en
  `<Jellyfin DataPath>/Jellybris/configuration-snapshot.json`.
- Cada guardado (incluida la API `PUT /Jellybris/Admin/Configuration`)
  actualiza ambos. Al arrancar, si Jellyfin hubiera recreado el XML con todos
  los valores por defecto pero existe un snapshot con personalizaciones, el
  plugin restaura automáticamente los módulos, timeout y límites guardados.
- Los campos nuevos que se añadan en futuras versiones toman su valor por
  defecto sin perder los valores ya guardados.

### Usuarios y gestión de datos

La sección **Usuarios y datos** del panel lista los usuarios de Jellyfin y los
usuarios presentes en la base del plugin, con contadores por módulo. Al
seleccionar uno se muestran:

- Resumen con estadísticas de lectura (tiempo total, sesiones, libros
  terminados, días activos, rachas).
- Anotaciones, progreso, logros, valoraciones, sesiones, favoritos y blobs
  del usuario, aislados estrictamente por `userId`.
- Acciones de borrado por módulo o de todos los datos del usuario, con
  confirmación modal. Los logros, valoraciones y ajustes se borran desde sus
  blobs globales reservados. Los clientes con datos locales pendientes podrían
  volver a sincronizar algún dato tras un borrado en servidor.

## Endpoints (`/Jellybris/Admin`, requieren elevación)

| Método | Ruta | Descripción |
| --- | --- | --- |
| `GET` | `/Jellybris/Admin/Status` | Estado del plugin/ABI, configuración, límites y diagnóstico SQLite. |
| `PUT` | `/Jellybris/Admin/Configuration` | Actualización parcial validada de módulos, límites y timeout; devuelve el estado. |
| `GET` | `/Jellybris/Admin/Backup` | Backup SQLite en base64 con SHA-256 y metadatos. |
| `POST` | `/Jellybris/Admin/Restore` | Restaura un backup validado (`contentBase64`, `sha256` opcional). |
| `GET` | `/Jellybris/Admin/Users` | Lista usuarios de Jellyfin y de la base con contadores por módulo. |
| `GET` | `/Jellybris/Admin/Users/{userId}/Summary` | Resumen del usuario y estadísticas de lectura. |
| `GET` | `/Jellybris/Admin/Users/{userId}/Annotations` | Anotaciones del usuario (incluye tombstones). |
| `GET` | `/Jellybris/Admin/Users/{userId}/Progress` | Progreso de lectura del usuario. |
| `GET` | `/Jellybris/Admin/Users/{userId}/Favorites` | Favoritos del usuario (incluye tombstones). |
| `GET` | `/Jellybris/Admin/Users/{userId}/Sessions` | Sesiones de lectura del usuario. |
| `GET` | `/Jellybris/Admin/Users/{userId}/Blobs` | Blobs del usuario, clasificando logros, valoraciones y ajustes. |
| `GET` | `/Jellybris/Admin/Users/{userId}/Statistics` | Estadísticas de lectura del usuario. |
| `DELETE` | `/Jellybris/Admin/Users/{userId}/{module}` | Borra un módulo (`annotations`, `progress`, `blobs`, `sessions`, `favorites`, `achievements`, `ratings`, `settings`, `all`), opcionalmente filtrado por `itemId`. |

## Diagnóstico de compatibilidad

- `PluginInfoService` lee `TargetAbi`, `MinServerVersion`,
  `MaxServerVersion` y `TestedServerVersion` desde `plugin.xml` embebido/copiado
  junto al ensamblado, expone el runtime .NET y calcula `AbiCompatible`
  (`net10.0`).
- Si el runtime no es compatible el estado aparece como `UnsupportedAbi` con
  una nota clara para el administrador.

## Pruebas

- `AdminControllerTests`: atributo `RequiresElevation` y rutas; página
  embebida y `IHasWebPages` (incluida la información de logros); valores
  efectivos/clamps de configuración; estado con metadatos/ABI/diagnóstico;
  actualización parcial, rechazo de valores fuera de rango y error 500 al
  guardar; round-trip de backup/restore SQLite y rechazo de
  base64/SHA/archivo corrupto/esquema más nuevo; módulos desactivados
  devuelven `503 module_disabled` en todos los controladores; límites
  configurados aplicados en anotaciones/progreso/blobs.
- `PluginTests`: identidad y singleton; snapshot de configuración ida y vuelta;
  restauración de ajustes cuando el XML vuelve a valores por defecto; guardado
  del snapshot desde `UpdateConfiguration`; round-trip de `PluginConfiguration`.
- `AdminUsersControllerTests`: combinación de usuarios de Jellyfin y de la base
  con contadores, listados aislados por usuario, borrado por módulo/item,
  borrado de logros/valoraciones, borrado total, validación de parámetros y
  presencia de la sección de usuarios en la UI embebida.
