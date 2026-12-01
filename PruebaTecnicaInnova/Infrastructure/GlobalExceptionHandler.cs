using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using System.Diagnostics;
using System.Text.Json;

namespace PruebaTecnicaInnova.Infrastructure;

/// <summary>
/// Convierte las excepciones no controladas en una respuesta ProblemDetails
/// sin información interna. El detalle solo queda en el log del servidor.
/// </summary>
/// <remarks>
/// Negociación de contenido: la respuesta de error siempre es JSON. Si el
/// escritor de ProblemDetails rechaza el encabezado Accept del cliente, se
/// escribe igualmente application/problem+json en lugar de dejar el cuerpo vacío.
/// </remarks>
public sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    private const string ProblemContentType = "application/problem+json";

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // activityId es el identificador completo que recibe el cliente en
        // ProblemDetails; traceId, el de 32 caracteres común a todos los registros
        var activityId = Activity.Current?.Id ?? httpContext.TraceIdentifier;
        var traceId = SafeLogValues.TraceId(httpContext);

        // Método normalizado y plantilla del endpoint original. El middleware de
        // excepciones borra el endpoint de la solicitud y lo conserva aquí
        var method = SafeLogValues.Method(httpContext.Request.Method);
        var route = SafeLogValues.Route(
            httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint);

        ProblemDetails problem;

        // BadHttpRequestException es un error del cliente (por ejemplo, 413)
        // y conserva el código de estado que ya tenía
        if (exception is BadHttpRequestException badRequest)
        {
            LogBadRequest(
                logger, exception, badRequest.StatusCode, method, route, traceId, activityId);

            // Con about:blank, RFC 9457 recomienda como título la frase
            // estándar del código HTTP (no hay localización implementada)
            problem = new ProblemDetails
            {
                Status = badRequest.StatusCode,
                Title = ReasonPhrases.GetReasonPhrase(badRequest.StatusCode),
                Type = "about:blank"
            };
        }
        else
        {
            LogUnhandledException(logger, exception, method, route, traceId, activityId);

            problem = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Ocurrió un error inesperado.",
                Type = "https://tools.ietf.org/html/rfc9110#section-15.6.1"
            };
        }

        // Contrato de la respuesta: "traceId" sigue siendo el identificador completo
        problem.Extensions["traceId"] = activityId;
        httpContext.Response.StatusCode = problem.Status!.Value;

        var written = await problemDetailsService.TryWriteAsync(
            new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = problem
            });

        if (!written)
        {
            // Sin token explícito: la escritura sigue ligada a RequestAborted,
            // pero una desconexión del cliente no lanza dentro del handler
            await httpContext.Response.WriteAsJsonAsync(
                problem,
                JsonSerializerOptions.Web,
                ProblemContentType);
        }

        return true;
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Excepción no controlada en {RequestMethod} {Route}. TraceId: {TraceId}. ActivityId: {ActivityId}")]
    private static partial void LogUnhandledException(
        ILogger logger,
        Exception exception,
        string requestMethod,
        string route,
        string traceId,
        string activityId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Solicitud rechazada con estado {StatusCode} en {RequestMethod} {Route}. TraceId: {TraceId}. ActivityId: {ActivityId}")]
    private static partial void LogBadRequest(
        ILogger logger,
        Exception exception,
        int statusCode,
        string requestMethod,
        string route,
        string traceId,
        string activityId);
}
