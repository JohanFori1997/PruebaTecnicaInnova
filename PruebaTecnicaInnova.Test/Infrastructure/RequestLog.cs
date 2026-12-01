using Microsoft.Extensions.Logging;
using System.Globalization;

namespace PruebaTecnicaInnova.Test.Infrastructure;

public static class RequestLog
{
    public const string Category =
        "Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware";

    // El registro se escribe al terminar la solicitud, lo que puede ocurrir
    // justo después de que el cliente reciba la respuesta
    public static LogEntry Single(CapturingLoggerProvider logs)
    {
        SpinWait.SpinUntil(
            () => logs.Entries.Any(e => e.Category == Category),
            TimeSpan.FromSeconds(5));

        return Assert.Single(logs.Entries, e => e.Category == Category);
    }

    // Exactamente cinco campos: método, estado, duración, plantilla y TraceId
    public static void AssertSafeFields(
        LogEntry entry,
        string method,
        int status,
        string route)
    {
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal(
            new[] { "Duration", "Method", "Route", "StatusCode", "TraceId" },
            entry.Properties.Select(p => p.Key).Order(StringComparer.Ordinal));
        Assert.Equal(method, entry.Property("Method"));
        Assert.Equal(
            status.ToString(CultureInfo.InvariantCulture),
            entry.Property("StatusCode"));
        Assert.Equal(route, entry.Property("Route"));
        Assert.Matches("^[0-9a-f]{32}$", entry.Property("TraceId"));
        Assert.Equal(entry.ScopeValue("TraceId"), entry.Property("TraceId"));
        Assert.True(
            double.Parse(entry.Property("Duration")!, CultureInfo.InvariantCulture) >= 0);
    }
}
