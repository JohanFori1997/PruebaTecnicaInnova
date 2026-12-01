# Observabilidad y registros

## Qué registra la aplicación

| Origen | Contenido |
|---|---|
| `HttpLogging` (una entrada por solicitud) | `Method`, `StatusCode`, `Duration`, `Route` y `TraceId` |
| `ProductsController`, EventId 1001, 1002 y 1003 | Producto creado, actualizado o eliminado: `ProductId` y `TraceId` |
| `GlobalExceptionHandler` | Método, plantilla de ruta, `TraceId` y la excepción completa |

- `Method` sale de una lista fija de métodos conocidos; cualquier otro se registra como `OTHER`.
- `Route` es la plantilla del endpoint (`/api/Products/{id}`) o `unmatched`.

## Garantías de la instrumentación propia

Comprobadas con pruebas automatizadas:

- El registro HTTP usa una lista cerrada de campos. No incluye la ruta recibida, el método original, query string, cabeceras, cookies ni cuerpos.
- El manejador global registra la plantilla, no los segmentos recibidos.
- El único dato de negocio de los eventos de operaciones es `ProductId`, y se emiten cuando la operación ya terminó bien.
- En las respuestas probadas (201, 400, 404, 413 y 500), los datos puestos en query, cabeceras, cookies y cuerpo no aparecen en ningún registro capturado.
- En Production no están activos `EnableSensitiveDataLogging` ni `EnableDetailedErrors`.

## Correlación

| Dónde | Valor | Formato |
|---|---|---|
| `traceId` de `ProblemDetails` | `Activity.Id` | `00-TraceId-SpanId-flags` |
| `TraceId` del manejador global | `Activity.Id` | Igual que la respuesta |
| `TraceId` del registro HTTP y de las operaciones | `Activity.TraceId` | 32 hexadecimales |

El `TraceId` de 32 caracteres es el segundo segmento de `Activity.Id`. Para buscar una traza en todos los registros hay que usar ese valor como subcadena: una coincidencia exacta sobre la propiedad `TraceId` no encuentra la entrada del manejador.

Un cliente que envía un `traceparent` válido elige el `TraceId` (solo 32 hexadecimales). Sirve para correlacionar, no como dato de auditoría.

## Lo que depende de ASP.NET Core y de los proveedores

- **Ruta recibida en scopes.** El scope de hosting añade `RequestPath` (sin query string) a cada entrada de la solicitud. La reciben los proveedores que incluyen scopes. La consola no los imprime porque `IncludeScopes` está desactivado.
- **No bajar `Microsoft.AspNetCore` a `Information`** sin revisar: los registros "Request starting" incluyen la query string.

## Niveles de EF Core

`Microsoft.EntityFrameworkCore.Database.Command` está en `Warning` fuera de Development y en `Information` en Development. Las advertencias y errores de EF Core se conservan.

## Riesgos pendientes

| Riesgo | Detalle |
|---|---|
| Identificadores internos en errores de EF Core y del manejador global | Ante un fallo de SQL Server aparecen el nombre de la base y la cuenta de Windows; el registro de conexión de EF Core incluye además el servidor. No llegan al cliente. |
| Mensajes de excepción | Algunos mensajes de SQL Server incluyen valores de datos, y se registrarían aunque el registro de datos sensibles esté desactivado. |
| Artefacto de resultados de pruebas | Ver la sección siguiente. |

No se redactan excepciones. En un despliegue, el acceso a los registros debe estar restringido y tener una retención definida.

## Artefacto TRX de las pruebas

CI publica `TestResults/*.trx` como artefacto `test-results`. Se analizó un archivo generado en local con los mismos comandos (145 pruebas).

| Contenido | Consola activa | Consola silenciada |
|---|---|---|
| Cuenta del usuario que ejecuta | 7 | 1 |
| Nombre del equipo | 154 | 148 |
| Rutas locales | 526 | 286 |
| Nombres de bases temporales y de fallo | 6 | 0 |
| Menciones del servidor LocalDB | 4 | 0 |
| Comandos SQL | 65 | 0 |
| Líneas de stack trace | 908 | 0 |
| Contraseñas (todas ficticias, de las pruebas) | 11 | 0 |

No se encontraron credenciales reales, tokens, claves, correos ni la base de desarrollo con los patrones buscados. Los datos son de prueba. En CI, la cuenta, el equipo y las rutas serían los del runner.

En local, las rutas incluyen el nombre de la carpeta del proyecto: no conviene compartir un `.trx` generado en un equipo personal.

### Opciones antes de ejecutar CI (ninguna aplicada)

| Opción | Efecto | Coste |
|---|---|---|
| Variable `Logging__Console__LogLevel__Default: None` en el paso de pruebas | La columna "Consola silenciada" de arriba | Menos contexto para diagnosticar un fallo en CI |
| `retention-days` bajo en el artefacto | Reduce el tiempo de exposición | El historial dura menos |
| Subir el artefacto solo si fallan las pruebas (`if: failure()`) | No se publica en ejecuciones correctas | Sin resultados descargables cuando todo pasa |
| No publicar el artefacto | Elimina esta exposición | Se pierden los resultados descargables |
| Limpiar el `.trx` antes de subirlo | Permite quitar también los metadatos | Un script más que mantener |

Recomendación: combinar la variable de entorno con una retención corta.
