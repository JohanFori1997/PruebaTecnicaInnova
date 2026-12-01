# Observabilidad y registros

## Qué registra la aplicación

| Origen | Contenido |
|---|---|
| `HttpLogging` (una entrada por solicitud) | `Method`, `StatusCode`, `Duration`, `Route` y `TraceId` |
| `ProductsController`, EventId 1001, 1002 y 1003 | Producto creado, actualizado o eliminado: `ProductId` y `TraceId` |
| `GlobalExceptionHandler` | Método, plantilla de ruta, `TraceId`, `ActivityId` y la excepción completa |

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

| Dónde | Nombre | Valor | Formato |
|---|---|---|---|
| Respuesta `ProblemDetails` | `traceId` | `Activity.Id` | `00-TraceId-SpanId-flags` |
| Manejador global | `ActivityId` | `Activity.Id` | Igual que la respuesta |
| Manejador global, registro HTTP y operaciones | `TraceId` | `Activity.TraceId` | 32 hexadecimales |

La propiedad `TraceId` significa lo mismo en todos los registros, y es el segundo segmento del `traceId` que recibe el cliente. El contrato de la respuesta conserva el nombre `traceId` con el identificador completo.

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
| Resultados de pruebas | Ver la sección siguiente. |

No se redactan excepciones. En un despliegue, el acceso a los registros debe estar restringido y tener una retención definida.

## Resultados de pruebas en CI

El workflow no genera ni publica archivos de resultados. El job falla si falla alguna prueba, y su log muestra el resumen de `dotnet test` y, por cada prueba fallida, el mensaje y el stack trace.

Limitaciones de ese log:

- No incluye la consola de la aplicación. En una prueba HTTP, un error interno se ve como un estado 500 inesperado, sin la excepción que lo causó; hay que reproducirlo en local.
- Un mensaje de aserción puede incluir contenido de los registros capturados por la prueba.

### Archivos TRX generados en local

Un `.trx` (`--logger trx`) no debe subirse al repositorio ni compartirse. En una medición con 145 pruebas contenía la cuenta de usuario, el nombre del equipo, rutas locales (con el nombre de la carpeta del proyecto), nombres de bases temporales, 65 comandos SQL y los registros de consola con sus stack traces. No se encontraron credenciales reales con los patrones buscados.
