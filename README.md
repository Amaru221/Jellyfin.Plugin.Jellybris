# Jellyfin.Plugin.Jellybris

Plugin propio de Jellyfin para sincronizar entre dispositivos los datos de
lectura de **Jellybris**: anotaciones (subrayados, notas y marcadores),
progreso de lectura en 3 niveles (universal, página y capítulo), blobs JSON
opacos del cliente, favoritos por usuario, sesiones de lectura con cierre automático por inactividad y
estadísticas de lectura.

- **Servidor:** Jellyfin 12.x como mínimo; versión de referencia validada 12.4.0.
- **Plataforma:** .NET 10 (`net10.0`), C#.
- **Almacenamiento:** SQLite en `<Jellyfin DataPath>/Jellybris/annotations.db`.
- **Licencia:** MIT (ver `LICENSE`).
- **Repositorio de la app:** https://github.com/Amaru221/Jellybris

## Estado

| Tarea | Estado | Contenido |
| --- | --- | --- |
| E4-T1 | Completada | Alcance del MVP congelado (`docs/plugin-mvp.md`). |
| E4-T2 | Completada | Proyecto de plugin Jellyfin 12.x en .NET 10, `BasePlugin`, DI, `plugin.xml`/`meta.json` y tests. |
| E4-T3 | Completada | Controlador REST autenticado `/Jellybris/Annotations` (`docs/plugin-api.md`). |
| E4-T4 | Completada | Almacenamiento SQLite con migraciones, índices, backups e integridad (`docs/plugin-storage.md`). |
| E4-T5 | Completada | Límites y validación centralizada, errores estructurados y pruebas unitarias/de integración (`docs/plugin-api.md`). |
| E4-T11 | Completada | Empaquetado ZIP con checksum, `manifest.json` de repositorio Jellyfin y guía de instalación (`docs/plugin-installation.md`). |
| E4-T6..T10, E4-T12 | Pendiente | Cliente/sync en Flutter y validación E2E contra Jellyfin 12.4. |
| E6-T1 | Completada | Sincronización de progreso de lectura en 3 niveles + conflicto `409` (`docs/plugin-progress.md`). |
| E6-T2 | Completada | Actualización masiva de progreso (`PUT /Jellybris/Progress/batch`, hasta 100 libros, conflictos por elemento) (`docs/plugin-progress.md`). |
| E6-T3 | Completada | Blobs JSON opacos por usuario/libro (`GET/PUT /Jellybris/Blobs/{itemId}` y `PUT /Jellybris/Blobs/batch`, límite 64 KiB, conflictos `409` por `updatedAt`) (`docs/plugin-blobs.md`). |
| E6-T4 | Completada | Sesiones de lectura (`POST /Jellybris/Sessions/start`, `/{sessionId}/heartbeat`, `/{sessionId}/end`) y tarea programada de Jellyfin que cierra inactivas según timeout configurable (30 min por defecto) (`docs/plugin-sessions.md`). |
| E6-T5 | Completada | Estadísticas de lectura por usuario (`GET /Jellybris/Statistics`): tiempo total, sesiones, libros terminados, media diaria, rachas actual/más larga, desglose de 30 días y tiempo por libro (`docs/plugin-statistics.md`). |
| E7-T5 (plugin) | Completada | Blob global reservado (`6a8a7f1e-4b1c-4c3c-9a3a-6a8a7f1e4b1c`) accesible sin ítem de biblioteca para sincronizar ajustes globales del lector. |
| Favoritos y Continuar Leyendo | Completada | `GET/PUT /Jellybris/Favorites` (listado, consulta y batch con tombstones y conflicto 409 por `updatedAt`) y `GET /Jellybris/Progress` con todos los registros del usuario para sincronizar la estantería Continuar Leyendo; SQLite v5. |
| E7-T6 (plugin) | Completada | Panel de administración en el dashboard (`IHasWebPages` + `configPage.html`) y API `/Jellybris/Admin` solo administradores: estado/versión/ABI, activación de módulos, límites, timeout de sesiones, backup/restore SQLite validado y diagnóstico de tamaño/esquema/integridad/recuentos (`docs/plugin-admin.md`). |
| Panel de administración v2 (0.2.6.2) | Completada | Rediseño del panel en el dashboard con tema claro/oscuro, tarjetas de estado, interruptores descriptivos, información de logros y valoraciones, validación en vivo, presets de timeout, barra de cambios sin guardar, diagnóstico SQLite con desglose de almacenamiento, backup/restore con confirmación modal y arrastrar/soltar, y conservación de módulos/configuración al actualizar mediante snapshot version-independiente (`docs/plugin-admin.md`). |
| Gestión de usuarios (0.2.7.0) | Completada | Sección **Usuarios y datos** en el panel: lista usuarios de Jellyfin y de la base con contadores, consulta por usuario de anotaciones, progreso, logros, valoraciones, sesiones, favoritos, blobs y estadísticas, y borrado por módulo/item o total con confirmación; API `/Jellybris/Admin/Users` y `/Users/{userId}/...` (`docs/plugin-admin.md`). |

## Estructura

```text
├── global.json
├── Jellyfin.Plugin.Jellybris.sln
├── manifest.json                    # Manifiesto de repositorio de plugins Jellyfin
├── Jellyfin.Plugin.Jellybris/       # Código del plugin
├── Jellyfin.Plugin.Jellybris.Tests/ # Tests xUnit
├── scripts/package_plugin.ps1       # Empaquetado ZIP + checksums + manifest
└── docs/
    ├── plugin-mvp.md
    ├── plugin-development.md
    ├── plugin-api.md
    ├── plugin-storage.md
    ├── plugin-progress.md
    ├── plugin-blobs.md
    ├── plugin-sessions.md
    ├── plugin-statistics.md
    └── plugin-installation.md
```

## Instalación en Jellyfin

1. Abrir **Dashboard → Plugins → Repositories**.
2. Añadir un repositorio con el nombre que prefieras (por ejemplo `Jellybris`)
   y esta URL:

```text
https://raw.githubusercontent.com/Amaru221/Jellyfin.Plugin.Jellybris/main/manifest.json
```

3. Guardar y refrescar el catálogo de plugins.
4. Buscar **`Jellybris`** en el buscador/catálogo de complementos. Debe
   aparecer como **Jellybris** versión **`0.2.7.0`**, categoría **General**
   (requiere **Jellyfin 12.x**).
5. Instalar el plugin y reiniciar Jellyfin cuando lo solicite.

Si no aparece al instante, pulsa refrescar catálogo o reinicia Jellyfin.
También puedes instalarlo manualmente desde el ZIP generado con
`scripts/package_plugin.ps1`; detalles en `docs/plugin-installation.md`.

## Requisitos

- **SDK de .NET 10** (`net10.0`), que es el framework usado por Jellyfin 12.x y
  por los paquetes `Jellyfin.Controller` / `Jellyfin.Model` 12.4.0.

## Compilar y probar

Desde la raíz del repositorio:

```powershell
dotnet restore Jellyfin.Plugin.Jellybris.sln
dotnet test Jellyfin.Plugin.Jellybris.sln --nologo
dotnet build Jellyfin.Plugin.Jellybris.sln -c Release --nologo
```

La salida Release queda en `Jellyfin.Plugin.Jellybris/bin/Release/net10.0/` con
`Jellyfin.Plugin.Jellybris.dll`, `plugin.xml`, `meta.json` y las dependencias de
SQLite (sin los ensamblados del servidor Jellyfin).

## Procedencia

El código y la documentación del plugin se desarrollaron inicialmente dentro
del repositorio de la app Jellybris y se extrajeron a este repositorio propio
el 2026-12-16. Commits originales de referencia en
[Amaru221/Jellybris](https://github.com/Amaru221/Jellybris):

- `e295afd` — Tareas E4-T1/E4-T2.
- `e38e876` — Tareas E4-T3/E4-T4.
