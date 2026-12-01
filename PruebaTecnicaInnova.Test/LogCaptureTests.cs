using Microsoft.Extensions.Logging;
using PruebaTecnicaInnova.Test.Infrastructure;
using System.Diagnostics;

namespace PruebaTecnicaInnova.Test;

// Garantiza que las pruebas de exclusión realmente ven todos los datos
public class LogCaptureTests
{
    [Fact]
    public void Capture_IncludesStructuredDataExceptionAndScopes()
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder =>
        {
            builder.Configure(options =>
                options.ActivityTrackingOptions = ActivityTrackingOptions.TraceId);
            builder.AddProvider(logs);
        });
        var logger = factory.CreateLogger("Categoria.De.Prueba");
        var exception = new InvalidOperationException("detalle-de-la-excepcion");
        using var activity = new Activity("prueba")
            .SetIdFormat(ActivityIdFormat.W3C)
            .Start();

        using (logger.BeginScope(
            new Dictionary<string, object> { ["ClaveScope"] = "valor-en-scope" }))
        using (logger.BeginScope("scope-de-texto"))
        {
            logger.LogWarning(
                new EventId(42, "EventoDePrueba"),
                exception,
                "Pedido {PedidoId}",
                "valor-en-propiedad");
        }

        var entry = Assert.Single(logs.Entries);
        Assert.Equal("Categoria.De.Prueba", entry.Category);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(42, entry.EventId.Id);
        Assert.Equal("EventoDePrueba", entry.EventId.Name);
        Assert.Equal("Pedido valor-en-propiedad", entry.Message);
        Assert.Same(exception, entry.Exception);
        Assert.Equal("valor-en-propiedad", entry.Property("PedidoId"));
        Assert.Equal("valor-en-scope", entry.ScopeValue("ClaveScope"));
        Assert.Equal(activity.TraceId.ToString(), entry.ScopeValue("TraceId"));
        Assert.Contains("scope-de-texto", entry.AllText());
        Assert.Contains("detalle-de-la-excepcion", entry.AllText());
        Assert.DoesNotContain("scope-de-texto", entry.TextWithoutScopes());
    }
}
