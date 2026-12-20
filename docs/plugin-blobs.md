# Plugin Jellybris - blobs de datos opacos del cliente (E6-T3)

- **Fecha:** 2026-12-16
- **Tarea:** E6-T3 - Client Data Blobs
- **Controlador:** `Jellyfin.Plugin.Jellybris/Controllers/BlobsController.cs`
- **Contrato de almacenamiento:** `Jellyfin.Plugin.Jellybris/Services/IClientDataBlobStore.cs`
- **Implementación:** `Jellyfin.Plugin.Jellybris/Services/SqliteAnnotationStore.cs`
- **DTOs:** `Jellyfin.Plugin.Jellybris/Models/ClientDataBlobDtos.cs`
- **Registro persistente:** `Jellyfin.Plugin.Jellybris/Models/ClientDataBlobRecord.cs`
- **Validación:** `Jellyfin.Plugin.Jellybris/Validation/ClientDataBlobValidator.cs`

## Autenticación y acceso

- Todas las rutas usan `[Authorize]` y `[ApiController]`.
- El usuario propietario se obtiene **siempre** de la identidad autenticada por
  Jellyfin (claim `Jellyfin-UserId`, con `ClaimTypes.NameIdentifier` como
  alternativa). Nunca se acepta `userId` desde la ruta, query ni cuerpo.
- Antes de leer o escribir se comprueba el acceso al elemento mediante
  `ILibraryManager.GetItemById<BaseItem>(itemId, userId)`.
- Excepción controlada para los ajustes globales del cliente: el GUID reservado
  `6a8a7f1e-4b1c-4c3c-9a3a-6a8a7f1e4b1c` (`BlobsController.GlobalSettingsItemId`), `b7c2f1a4-3e5d-4a6b-8c9d-0e1f2a3b4c5d` (`BlobsController.AchievementsGlobalItemId`) y `c8d3e2b5-4f6a-4b7c-9d0e-1f2a3b4c5d6e` (`BlobsController.RatingsGlobalItemId`)
  es accesible para cualquier usuario autenticado sin pertenecer a la
  biblioteca. Se usa para preferencias globales como los ajustes del lector.
- La clave primaria de almacenamiento es `(UserId, ItemId)`: cada usuario tiene
  su propio blob por libro y no puede leer ni modificar el de otro.

## Datos opacos, tamaño y secretos

- `data` es un valor JSON opaco (objeto, array, cadena, número o booleano, pero
  **no** `null` ni ausente) para datos del cliente sin esquema fijo: ajustes del
  lector, marcas propias, citas, etc.
- El servidor guarda el texto JSON **literalmente** en SQLite y no lo
  interpreta, reordena, fusiona ni inspecciona semánticamente. Debe ser JSON
  válido; el límite es de **65 536 bytes UTF-8** (`64 KiB`) del texto JSON
  literal (`ClientDataBlobValidator.MaxBlobBytes`).
- **Prohibición de secretos:** el cliente tiene prohibido guardar contraseñas,
  tokens de sesión, claves de API, cookies, credenciales ni cualquier otro
  secreto en estos blobs. El servidor no escanea el contenido (para respetar la
  naturaleza opaca y literal del blob); la prohibición es parte del contrato del
  cliente. El blob no está cifrado y cualquier usuario con acceso a la base de
  datos del plugin puede leerlo.

## Endpoints

Base: `/Jellybris/Blobs`

| Método | Ruta | Descripción |
| --- | --- | --- |
| `GET` | `/Jellybris/Blobs/{itemId}` | Devuelve el blob del usuario autenticado para el libro. |
| `PUT` | `/Jellybris/Blobs/{itemId}` | Crea o actualiza el blob del usuario autenticado para el libro. |
| `PUT` | `/Jellybris/Blobs/batch` | Crea o actualiza hasta 100 blobs en una sola petición offline-first. |

- `{itemId}` debe ser un GUID no vacío (se normaliza a minúsculas).
- `GET` devuelve `404` con `ApiErrorResponse code="not_found"` si todavía no hay
  blob para ese usuario y libro.
- `PUT` devuelve `200` con el blob guardado, o `409 Conflict` con el estado
  actual del servidor cuando el `updatedAt` recibido es más antiguo.

### Cuerpo de escritura (`ClientDataBlobUpdateRequest`)

```json
{
  "data": {
    "theme": "sepia",
    "customMarks": [{ "cfi": "epubcfi(/6/4!/4/2/1:0)", "label": "inicio" }],
    "quotes": ["cita favorita"]
  },
  "deviceId": "phone-1",
  "updatedAt": "2026-12-16T10:00:00.0000000Z"
}
```

- `updatedAt` (opcional): timestamp UTC de la última modificación local del
  cliente. Es el vector de detección de conflictos. Si se omite o es `null`, el
  servidor usa su propio reloj.
- `deviceId` (opcional): identificador del dispositivo que produjo el cambio.
- `userId`, `itemId` (en la ruta), `serverUpdatedAt` y `revision` no se aceptan
  del cliente: se derivan de la identidad, la ruta y el servidor.

### Respuesta (`ClientDataBlobDto`)

```json
{
  "userId": "11111111-1111-1111-1111-111111111111",
  "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
  "data": {
    "theme": "sepia",
    "customMarks": [],
    "quotes": ["cita favorita"]
  },
  "deviceId": "phone-1",
  "updatedAt": "2026-12-16T10:00:00.0000000Z",
  "serverUpdatedAt": "2026-12-16T10:05:00.0000000Z",
  "revision": 1
}
```

- `data` es exactamente el JSON almacenado (mismo contenido y forma).
- `updatedAt` conserva el timestamp del cliente (o el del servidor si se omitió)
  y se usa para detectar conflictos.
- `serverUpdatedAt` es siempre el reloj del servidor en cada escritura aceptada.
- `revision` es monótona por `(UserId, ItemId)` y empieza en `1`.

## Detección de conflictos (`409 Conflict`)

La escritura es atómica en SQLite (`UpsertBlobAsync` lee y escribe dentro de la
misma transacción):

1. Si existe un blob del usuario para el libro y su `UpdatedAt` almacenado es
   **mayor** que el `updatedAt` entrante, la escritura se rechaza y se devuelve
   `409 Conflict` con el `ClientDataBlobDto` **actual del servidor** como cuerpo
   (sin envoltorio), para que el cliente pueda fusionar sin perder datos.
2. Si el `updatedAt` entrante es igual o más reciente que el almacenado, la
   escritura se acepta, incrementa `revision` y actualiza `serverUpdatedAt`.
3. Si no existe blob previo, se crea con `revision = 1`.

El blob almacenado no se modifica en un conflicto. Un conflicto no es un error
de validación ni de acceso: indica que el cliente debe reconciliar su estado con
el cuerpo devuelto.

## Actualización masiva (`PUT /Jellybris/Blobs/batch`)

Permite reconciliar al reconectar hasta **100 blobs** en una sola petición.

### Cuerpo (`ClientDataBlobBatchRequest`)

```json
{
  "changes": [
    {
      "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
      "data": { "theme": "sepia" },
      "deviceId": "phone-1",
      "updatedAt": "2026-12-16T10:00:00.0000000Z"
    }
  ]
}
```

- `changes` es un array de hasta 100 entradas; `[]` es válido y devuelve
  `applied = 0`, `conflicts = 0`, `results = []`.
- Cada entrada tiene los mismos campos que `PUT /Blobs/{itemId}` más su `itemId`
  (GUID válido y no vacío).
- No se permiten `itemId` duplicados dentro del lote (comparados como GUID, sin
  distinguir mayúsculas/minúsculas). Se rechaza el lote completo con `400`.
- Validación y control de acceso son previos a cualquier escritura: si una
  entrada es inválida o el usuario no tiene acceso a su `itemId`, se rechaza el
  lote completo (`400`/`403`) sin aplicar cambios parciales.
- Las escrituras válidas se aplican en una única transacción SQLite; los
  conflictos por `updatedAt` **no** descartan los demás cambios del lote.

### Respuesta (`ClientDataBlobBatchResponse`)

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
      "blob": {
        "userId": "11111111-1111-1111-1111-111111111111",
        "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
        "data": { "theme": "sepia" },
        "revision": 2
      }
    },
    {
      "itemId": "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
      "conflict": true,
      "blob": {
        "userId": "11111111-1111-1111-1111-111111111111",
        "itemId": "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
        "data": { "theme": "night" },
        "revision": 1
      }
    }
  ]
}
```

- `conflict = false`: la entrada se guardó; `blob` es el `ClientDataBlobDto`
  resultante.
- `conflict = true`: la entrada tenía un `updatedAt` más antiguo que el
  almacenado; no se sobrescribió y `blob` contiene el estado actual del servidor.
- `applied` cuenta las entradas guardadas y `conflicts` las rechazadas por
  conflicto.
- `updatedAt` omitido o `null` usa el reloj del servidor (el mismo instante para
  todo el lote).

## Validación y límites

Centralizada en `ClientDataBlobValidator`:

| Campo | Regla |
| --- | --- |
| `data` | Obligatorio; valor JSON válido no nulo; máximo 65 536 bytes UTF-8 del texto JSON literal. No se inspecciona su semántica. |
| `deviceId` | Opcional; máximo 128 caracteres; sin caracteres de control; se recorta en los extremos. |
| `updatedAt` | Opcional; si se envía debe ser un timestamp válido distinto de `default`. |
| `changes` (batch) | Array de hasta 100 entradas; cada una con `itemId` GUID válido y único, y el resto de reglas anteriores. |

## Códigos de error

| Código | `code` | Situación |
| --- | --- | --- |
| `200` | - | Lectura, escritura o lote correctos (los conflictos del lote van por elemento en `results`). |
| `400` | `validation_error` | `itemId` no es GUID válido, cuerpo ausente o inválido, `data` ausente/nulo/demasiado grande, límites superados, lote con más de 100 entradas, `itemId` inválido/duplicado o entrada inválida. |
| `401` | - | Sin identidad autenticada o claim de usuario válido. |
| `403` | - | El `itemId` no existe o el usuario no tiene acceso a él (en batch, cualquier entrada inaccesible rechaza el lote sin escrituras parciales). |
| `404` | `not_found` | No hay blob guardado para ese usuario y libro (`GET`). |
| `409` | - | `updatedAt` entrante más antiguo que el del servidor en `PUT /Blobs/{itemId}`; el cuerpo es el `ClientDataBlobDto` actual. |

## Pruebas

- `ClientDataBlobStoreTests`: esquema v3/índices, migración v2→v3 conservando
  progreso, almacenamiento literal, metadatos/revisión, `updatedAt` omitido,
  conflicto sin sobrescritura, `updatedAt` igual/nuevo, aislamiento
  usuario/libro, lote transaccional con conflictos por elemento, persistencia
  entre instancias y backups.
- `ClientDataBlobControllerTests`: atributos/rutas, autenticación, validación de
  ruta y cuerpo, acceso al elemento, `userId` derivado del claim, `404`, `409`
  con estado actual, reloj del servidor, contrato JSON camelCase/data literal y
  batch (`PUT /batch`) con rechazo atómico, límite de 100, duplicados,
  aplicación de cambios válidos y conflictos por elemento.
- `ClientDataBlobValidatorTests`: cualquier valor JSON no nulo, `null`/ausente,
  tamaño en bytes UTF-8, `deviceId`, `updatedAt`, validación de lotes y ausencia
  de inspección semántica.
- `PluginServiceRegistratorTests`: `IClientDataBlobStore`, `IReadingProgressStore`
  e `IAnnotationStore` resuelven la misma instancia singleton de
  `SqliteAnnotationStore`.
