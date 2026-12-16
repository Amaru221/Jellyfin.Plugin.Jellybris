# Plugin Jellybris — API REST de anotaciones (E4-T3)

- **Fecha:** 2026-12-16
- **Tarea:** E4-T3 — Controlador REST autenticado
- **Controlador:** `Jellyfin.Plugin.Jellybris/Controllers/AnnotationsController.cs`
- **Base:** `Jellyfin.Plugin.Jellybris/Models/AnnotationDtos.cs`

## Autenticación y autorización

- Todas las rutas están bajo `[Authorize]` y `[ApiController]`.
- El `UserId` se obtiene **siempre** de la identidad autenticada por Jellyfin
  (claim `Jellyfin-UserId`, con `ClaimTypes.NameIdentifier` como alternativa).
  Nunca se acepta `userId` desde query, ruta ni cuerpo.
- Antes de listar, crear, editar, borrar o sincronizar un `itemId`, se comprueba
  que el usuario autenticado tiene acceso al elemento mediante
  `ILibraryManager.GetItemById<BaseItem>(itemId, userId)`.
- Cada usuario solo puede leer o modificar sus propias anotaciones. La clave
  primaria de almacenamiento es `(UserId, Id)`, por lo que dos usuarios pueden
  usar el mismo UUID de cliente sin interferirse.

## Endpoints

Base: `/Jellybris/Annotations`

| Método | Ruta | Descripción |
| --- | --- | --- |
| `GET` | `/Jellybris/Annotations?itemId=...&includeDeleted=false` | Lista las anotaciones del usuario para un libro. Por defecto excluye tombstones. |
| `POST` | `/Jellybris/Annotations` | Crea o actualiza (*upsert*) una anotación del usuario autenticado. |
| `PUT` | `/Jellybris/Annotations/{id}` | Edita una anotación existente del usuario. No permite cambiar `itemId`. |
| `DELETE` | `/Jellybris/Annotations/{id}` | Borrado lógico: devuelve el tombstone con `deletedAt` y nueva `revision`. |
| `POST` | `/Jellybris/Annotations/Sync` | Aplica un lote de cambios y devuelve las anotaciones modificadas desde `since`, incluidos tombstones. |

### Cuerpo de creación/edición (`AnnotationUpsertRequest`)

```json
{
  "id": "7b0c8f4e-2a1d-4d8e-9e4f-3b2a1c0d9e8f",
  "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
  "kind": "highlight",
  "format": "epub",
  "cfiStart": "epubcfi(/6/4!/4/2/1:0)",
  "cfiEnd": "epubcfi(/6/4!/4/2/1:12)",
  "page": 0,
  "rects": [],
  "selectedText": "texto seleccionado",
  "note": "mi nota",
  "color": 4294966075,
  "createdAt": "2026-12-16T10:00:00.0000000Z",
  "deletedAt": null
}
```

- `kind` usa los valores en minúscula del cliente Flutter:
  `highlight`, `note` o `bookmark`.
- `color` es un entero de 64 bits con el valor ARGB (por ejemplo
  `0xFFFFEB3B` = `4294966075`).
- `createdAt` es opcional en altas; en ediciones se conserva el original.
- `deletedAt` solo se usa para propagar tombstones desde `Sync`; el borrado
  normal se hace con `DELETE`.
- El servidor ignora cualquier `userId` y asigna `userId`, `updatedAt` y
  `revision` (monótona por anotación) en cada escritura.

### Respuesta (`AnnotationDto`)

```json
{
  "id": "7b0c8f4e-2a1d-4d8e-9e4f-3b2a1c0d9e8f",
  "userId": "11111111-1111-1111-1111-111111111111",
  "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
  "kind": "highlight",
  "format": "epub",
  "cfiStart": "epubcfi(/6/4!/4/2/1:0)",
  "cfiEnd": "epubcfi(/6/4!/4/2/1:12)",
  "page": 0,
  "rects": [],
  "selectedText": "texto seleccionado",
  "note": "mi nota",
  "color": 4294966075,
  "createdAt": "2026-12-16T10:00:00.0000000Z",
  "updatedAt": "2026-12-16T10:05:00.0000000Z",
  "deletedAt": null,
  "revision": 1
}
```

### Sincronización incremental

`POST /Jellybris/Annotations/Sync`

```json
{
  "changes": [
    {
      "id": "7b0c8f4e-2a1d-4d8e-9e4f-3b2a1c0d9e8f",
      "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
      "kind": "highlight",
      "format": "epub",
      "note": "actualizada"
    }
  ],
  "since": "2026-12-16T10:00:00.0000000Z",
  "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"
}
```

- `changes` es opcional (puede ser `[]` para solo descargar cambios).
- `since` es opcional; si se omite se devuelven todas las anotaciones del
  usuario (incluidos tombstones).
- `itemId` en la raíz es opcional y restringe los cambios devueltos a ese libro.
- Todos los cambios se validan antes de escribir: si alguno es inválido o el
  usuario no tiene acceso a su `itemId`, no se aplica ninguno.
- La escritura del lote es atómica en SQLite.
- La respuesta incluye `serverTime` (cursor para el siguiente `since`),
  `applied` (número de cambios aplicados) y `annotations` (cambios con
  `updatedAt > since`, incluidos tombstones).

```json
{
  "serverTime": "2026-12-16T10:06:00.0000000Z",
  "applied": 1,
  "annotations": [
    {
      "id": "7b0c8f4e-2a1d-4d8e-9e4f-3b2a1c0d9e8f",
      "revision": 2,
      "updatedAt": "2026-12-16T10:06:00.0000000Z"
    }
  ]
}
```

## Códigos de error

| Código | Situación |
| --- | --- |
| `400` | Falta `itemId`, no es un GUID válido, falta `id`/`format`, `page` negativo, `kind` no soportado, cuerpo inválido o `PUT` con `id`/`itemId` incoherente. |
| `401` | Sin identidad autenticada o claim de usuario válido. |
| `403` | El `itemId` no existe o el usuario autenticado no tiene acceso a él. |
| `404` | La anotación no existe para el usuario autenticado (aislamiento entre usuarios incluido). |
| `200` | Operación correcta. |

Las políticas de límites de tamaño de notas/texto, validación exhaustiva de
DTOs y pruebas de integración/seguridad adicionales se completan en **E4-T5**.
