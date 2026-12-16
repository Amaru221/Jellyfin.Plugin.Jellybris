# Plugin Jellybris — alcance congelado del MVP (E4-T1)

- **Estado:** Aprobado / congelado
- **Fecha:** 2026-12-16
- **Decisión de alcance:** D-04 (2026-12-15)
- **Compatibilidad de servidor:** Jellyfin 12.x como mínimo; versión de referencia validada 12.4.0 (D-05)
- **Implementación:** plugin propio de Jellybris en C#/.NET, sin usar `jellyfin-plugin-bookreader`

## 1. Objetivo

Sincronizar por usuario las anotaciones de lectura de Jellybris entre dispositivos
mediante un plugin propio instalado en Jellyfin. La app Flutter sigue siendo
local-first (Isar) y el plugin actúa como servicio de sincronización.

## 2. Incluido en el MVP

Tipos de anotación:

- **Subrayados** (`highlight`): EPUB (CFI + texto/color), PDF (página + rectángulos
  normalizados + texto/color) y CBZ/CBR (página + rectángulos o zona + color).
- **Notas** (`note`): nota libre asociada a un libro, página, zona o selección.
- **Marcadores** (`bookmark`): marca de posición o página.

Operaciones por usuario autenticado:

- crear;
- editar;
- borrar lógicamente (*tombstone*, conservado para sincronización);
- listar las anotaciones de un libro;
- sincronizar cambios incrementales desde una revisión/fecha (`since`) y subir
  lotes de altas, ediciones y borrados.

Contrato funcional mínimo:

- `UserId` se obtiene siempre de la identidad autenticada por Jellyfin; nunca del
  cuerpo o de la query enviados por el cliente.
- Validación de acceso del usuario al `itemId` antes de leer o escribir.
- Aislamiento estricto entre usuarios.
- Borrados lógicos para evitar que anotaciones eliminadas «resuciten» al
  sincronizar otro dispositivo.
- Modo degradado en la app Flutter: si el plugin no está instalado o no está
  disponible, la lectura y las anotaciones locales siguen funcionando y se avisa
  de que la sincronización no está disponible.

## 3. Fuera del MVP (backlog futuro)

- Exportar/importar anotaciones.
- Compartir anotaciones entre usuarios.
- Etiquetas avanzadas, carpetas de notas y estadísticas de lectura.
- Sincronización en tiempo real (WebSocket); el MVP sincroniza al abrir el libro,
  al guardar cambios y al recuperar conectividad.
- Comentarios o reacciones sociales sobre anotaciones.

## 4. Relación con las tareas de la Etapa 4

| Tarea | Relación con este alcance |
| --- | --- |
| E4-T1 | Este documento: congelar alcance del MVP. |
| E4-T2 | Proyecto de plugin Jellyfin 12.x (.NET 10), manifiesto, `BasePlugin` y DI. |
| E4-T3 | Endpoints REST autenticados para listar, crear/upsert, editar, borrar y sincronizar. |
| E4-T4 | Almacenamiento persistente con índices y migraciones. |
| E4-T5 | Validación, seguridad y pruebas del plugin. |
| E4-T6..E4-T10 | Cliente Flutter local-first, cola de sincronización, motor, modo degradado e indicadores de UI. |
| E4-T11 | Empaquetado y documentación de instalación del plugin. |
| E4-T12 | Validación extremo a extremo contra Jellyfin 12.4 y dos dispositivos/usuarios. |

## 5. Criterios de aceptación del MVP

- Subrayados, notas y marcadores creados en Windows aparecen en Android y Linux
  (y macOS/iOS cuando estén disponibles) con el mismo usuario.
- Los cambios hechos sin conexión se sincronizan al reconectar.
- Un usuario no puede ver ni modificar anotaciones de otro.
- La app sigue funcionando en modo local si el plugin no está instalado.
- El plugin es propio de Jellybris, está empaquetado, documentado y probado contra
  Jellyfin 12.x (referencia 12.4.0).
