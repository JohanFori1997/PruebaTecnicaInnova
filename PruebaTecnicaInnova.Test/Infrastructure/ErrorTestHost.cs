using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PruebaTecnicaInnova.Infrastructure;
using PruebaTecnicaInnova.Repositories;
using System.Net;
using System.Text.Json;

namespace PruebaTecnicaInnova.Test.Infrastructure;

// Utilidades compartidas por las pruebas de error
public static class ErrorTestHost
{
    // Aloja la API (Production por defecto) con el repositorio indicado
    public static WebApplicationFactory<Program> CreateFactory(
        IProductRepository repository,
        ILoggerProvider? loggerProvider = null,
        string environment = "Production")
    {
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environment);

                if (loggerProvider is not null)
                {
                    builder.ConfigureLogging(logging =>
                        logging.AddProvider(loggerProvider));
                }

                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IProductRepository>();
                    services.AddSingleton(repository);
                });
            });
    }

    public static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

    // Verifica el contrato 500 y devuelve el cuerpo para comprobaciones extra
    public static async Task<string> AssertSafeServerErrorAsync(
        HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;

        Assert.Equal(
            new[] { "status", "title", "traceId", "type" },
            root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(500, root.GetProperty("status").GetInt32());
        Assert.Equal("Ocurrió un error inesperado.", root.GetProperty("title").GetString());
        Assert.Equal(
            "https://tools.ietf.org/html/rfc9110#section-15.6.1",
            root.GetProperty("type").GetString());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("traceId").GetString()));

        return body;
    }

    // El único registro del manejador global; otras categorías pueden registrar más
    public static LogEntry SingleHandlerEntry(CapturingLoggerProvider logs) =>
        Assert.Single(
            logs.Entries,
            e => e.Category == typeof(GlobalExceptionHandler).FullName);
}
