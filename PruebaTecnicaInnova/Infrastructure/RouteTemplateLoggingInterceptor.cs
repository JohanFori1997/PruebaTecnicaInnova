using Microsoft.AspNetCore.HttpLogging;

namespace PruebaTecnicaInnova.Infrastructure;

/// <summary>
/// Completa el registro HTTP con el método normalizado, la plantilla de ruta
/// (por ejemplo, /api/Products/{id}) y el TraceId.
/// </summary>
public sealed class RouteTemplateLoggingInterceptor : IHttpLoggingInterceptor
{
    // Se lee al recibir la solicitud: ante una excepción, el middleware de
    // errores borra el endpoint antes de que se escriba la respuesta
    public ValueTask OnRequestAsync(HttpLoggingInterceptorContext logContext)
    {
        var httpContext = logContext.HttpContext;

        logContext.AddParameter(
            "Method",
            SafeLogValues.Method(httpContext.Request.Method));
        logContext.AddParameter(
            "Route",
            SafeLogValues.Route(httpContext.GetEndpoint()));
        logContext.AddParameter("TraceId", SafeLogValues.TraceId(httpContext));

        return ValueTask.CompletedTask;
    }

    public ValueTask OnResponseAsync(HttpLoggingInterceptorContext logContext) =>
        ValueTask.CompletedTask;
}
