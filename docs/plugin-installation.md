# Plugin Jellybris — empaquetado e instalación en Jellyfin (E4-T11)

- **Fecha:** 2026-12-16
- **Tarea:** E4-T11 — Empaquetar y documentar el plugin
- **Versión del plugin:** `0.2.6.0`
- **Compatibilidad:** Jellyfin 12.x como mínimo (`targetAbi` `12.0.0.0`);
  referencia validada pendiente en E4-T12 (objetivo Jellyfin 12.4.0).

## Paquete generado

El script `scripts/package_plugin.ps1` compila/tests el plugin en Release y
genera en `dist/` (ignorado por Git):

- `dist/Jellyfin.Plugin.Jellybris-0.2.6.0.zip`
- `dist/Jellyfin.Plugin.Jellybris-0.2.6.0.zip.sha256`
- `manifest.json` en la raíz del repositorio, actualizado con la versión,
  checksum MD5, URL de descarga del asset y timestamp UTC.

Contenido del ZIP (en la raíz del archivo, sin carpeta contenedora):

- `Jellyfin.Plugin.Jellybris.dll`, `.deps.json` y `.xml` de documentación.
- `plugin.xml` y `meta.json`.
- `Microsoft.Data.Sqlite.dll` y `SQLitePCLRaw.*.dll`.
- `runtimes/` con las librerías nativas de SQLite para las plataformas que
  incluye `Microsoft.Data.Sqlite` (Windows, Linux, macOS).
- `LICENSE`.

Los ensamblados del servidor Jellyfin (`Jellyfin.Controller`, `Jellyfin.Model`,
etc.) no se incluyen: los aporta el servidor.

### Comandos

Desde la raíz del repositorio (con el SDK de .NET 10 en el `PATH`):

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\package_plugin.ps1
```

Opciones:

```powershell
# Reutilizar un build Release ya hecho sin volver a compilar
powershell -ExecutionPolicy Bypass -File .\scripts\package_plugin.ps1 -SkipBuild

# Empaquetar sin lanzar los tests
powershell -ExecutionPolicy Bypass -File .\scripts\package_plugin.ps1 -SkipTests
```

## Instalación desde el repositorio de plugins de Jellyfin

El manifiesto está publicado en:

```text
https://raw.githubusercontent.com/Amaru221/Jellyfin.Plugin.Jellybris/main/manifest.json
```

Pasos en Jellyfin:

1. Abrir **Dashboard → Plugins → Repositories** (o **Catálogo → Configurar
   repositorios** según la versión).
2. Añadir un repositorio con nombre `Jellybris` y la URL anterior.
3. Abrir el catálogo, localizar **Jellybris** e instalarlo.
4. Reiniciar Jellyfin cuando lo solicite.
5. Verificar en **Dashboard → Plugins** que aparece **Jellybris** `0.2.6.0`
   como activo.

## Instalación manual desde el ZIP

1. Descargar `Jellyfin.Plugin.Jellybris-0.2.6.0.zip` del release de GitHub
   (o generarlo con `scripts/package_plugin.ps1`).
2. Crear la carpeta del plugin dentro del directorio de plugins de Jellyfin:
   - **Windows:** `%ProgramData%\Jellyfin\Server\plugins\Jellybris_0.2.6.0\`
   - **Linux:** `/var/lib/jellyfin/plugins/Jellybris_0.2.6.0/`
   - **Docker:** `/config/plugins/Jellybris_0.2.6.0/`
3. Extraer **todo** el contenido del ZIP dentro de esa carpeta (debe quedar
   `Jellyfin.Plugin.Jellybris.dll`, `meta.json`, `runtimes/`, etc. en el mismo
   nivel).
4. Reiniciar Jellyfin y comprobar **Dashboard → Plugins**.

## Verificación rápida tras instalar

- La ruta `GET /Jellybris/Annotations?itemId=<itemId>` autenticada responde
  `200` con la lista (vacía al principio) para un libro accesible por el
  usuario.
- Si el plugin no está instalado, la ruta responde `404` sin el cuerpo JSON
  `{"code":"not_found"}`; el cliente Flutter lo interpreta como plugin no
  disponible.
- La base de datos se crea en `<Jellyfin DataPath>/Jellybris/annotations.db`
  (ver `docs/plugin-storage.md`).

## Actualización y desinstalación

- **Actualizar el plugin:** sustituir la carpeta del plugin por la del nuevo
  ZIP y reiniciar Jellyfin. La base de datos en `<DataPath>/Jellybris/` se
  conserva.
- **Desinstalar:** detener Jellyfin, eliminar la carpeta del plugin en
  `plugins/` y reiniciar. Opcionalmente hacer copia de
  `Jellybris/annotations.db` antes de borrar datos; las copias se pueden crear
  con `SqliteAnnotationStore.CreateBackupAsync` o copiando la BD con Jellyfin
  detenido.
- **Publicar un release:** ejecutar el script de empaquetado, crear el tag
  `v<versión>` y adjuntar el ZIP y su `.sha256` al release de GitHub; el
  `manifest.json` generado apunta a
  `https://github.com/Amaru221/Jellyfin.Plugin.Jellybris/releases/download/v<versión>/Jellyfin.Plugin.Jellybris-<versión>.zip`.

## Notas

- El plugin requiere Jellyfin 12.x (que ya incluye el runtime .NET 10).
- La validación extremo a extremo contra un Jellyfin 12.4 real y dos
  dispositivos/usuarios corresponde a **E4-T12**.
- El cliente Flutter que consume esta API es **E4-T6** (`AnnotationApi` en el
  repositorio de Jellybris).

> **Actualizar el plugin:** los m?dulos activados, el timeout y los l?mites se conservan al reemplazar el ZIP por una versi?n nueva. El plugin guarda adem?s un snapshot en `<Jellyfin DataPath>/Jellybris/configuration-snapshot.json` para restaurar los ajustes si Jellyfin recrea la configuraci?n con valores por defecto.

> **Histórico de versiones:** `manifest.json` declara todas las versiones publicadas (de la más reciente a la más antigua) con su changelog, `targetAbi`, URL de descarga y checksum MD5. `scripts/package_plugin.ps1` conserva las entradas existentes al empaquetar una versión nueva y solo reemplaza la entrada de la versión que se vuelve a empaquetar.
