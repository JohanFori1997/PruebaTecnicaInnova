using System.Diagnostics;

namespace PruebaTecnicaInnova.Infrastructure;

/// <summary>
/// Valores de la solicitud que pueden escribirse en los registros: nunca
/// reproducen la ruta ni el método tal como los envió el cliente.
/// </summary>
public static class SafeLogValues
{
    private const string Unmatched = "unmatched";
    private const string OtherMethod = "OTHER";

    private static readonly string[] KnownMethods =
        ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS", "TRACE", "CONNECT"];

    // Devuelve siempre un texto de la lista, nunca el recibido
    public static string Method(string method) =>
        Array.Find(
            KnownMethods,
            known => string.Equals(known, method, StringComparison.OrdinalIgnoreCase))
        ?? OtherMethod;

    // Plantilla declarada por la aplicación, por ejemplo /api/Products/{id}
    public static string Route(Endpoint? endpoint) =>
        (endpoint as RouteEndpoint)?.RoutePattern.RawText is { } template
            ? $"/{template.TrimStart('/')}"
            : Unmatched;

    // TraceId W3C de la actividad (32 hexadecimales). Activity.Id, que es lo
    // que devuelve ProblemDetails, lo contiene como segundo segmento
    public static string TraceId(HttpContext? httpContext) =>
        Activity.Current?.TraceId.ToHexString()
        ?? httpContext?.TraceIdentifier
        ?? "unavailable";
}
