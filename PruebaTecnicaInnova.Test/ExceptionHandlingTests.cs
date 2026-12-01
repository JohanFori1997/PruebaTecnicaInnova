using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PruebaTecnicaInnova.Repositories;
using PruebaTecnicaInnova.Test.Infrastructure;
using System.Net;
using System.Text.Json;

namespace PruebaTecnicaInnova.Test;

public class ExceptionHandlingTests
{
    // Datos ficticios que nunca deben llegar al cliente
    private const string SensitiveMessage =
        "Server=servidor-interno;Database=Secreta;User Id=sa;Password=Centinela123";

    [Theory]
    [InlineData("Development", null)]
    [InlineData("Development", "text/html")]
    [InlineData("Production", null)]
    [InlineData("Production", "application/json")]
    [InlineData("Production", "application/problem+json")]
    [InlineData("Production", "*/*")]
    [InlineData("Production", "text/html")]
    [InlineData("Production", "application/xml")]
    public async Task UnexpectedException_ReturnsSafeProblemDetails(
        string environment,
        string? accept)
    {
        using var factory = CreateFactory(
            environment,
            new InvalidOperationException(SensitiveMessage));
        using var client = CreateClient(factory);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/Products/1");

        if (accept is not null)
        {
            request.Headers.Add("Accept", accept);
        }

        using var response = await client.SendAsync(request);

        Assert.Equal(
            environment,
            factory.Services.GetRequiredService<IHostEnvironment>().EnvironmentName);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;

        // Exactamente estos campos: sin detail, instance ni datos de la excepción
        Assert.Equal(
            new[] { "status", "title", "traceId", "type" },
            root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(500, root.GetProperty("status").GetInt32());
        Assert.Equal("Ocurrió un error inesperado.", root.GetProperty("title").GetString());
        Assert.Equal(
            "https://tools.ietf.org/html/rfc9110#section-15.6.1",
            root.GetProperty("type").GetString());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("traceId").GetString()));

        Assert.DoesNotContain("Centinela123", body);
        Assert.DoesNotContain("servidor-interno", body);
        Assert.DoesNotContain(nameof(InvalidOperationException), body);
        Assert.DoesNotContain(nameof(ThrowingProductRepository), body);
    }

    [Fact]
    public async Task UnexpectedException_IsLoggedOnceWithResponseTraceId()
    {
        var exception = new InvalidOperationException(SensitiveMessage);
        using var logs = new CapturingLoggerProvider();
        using var factory = CreateFactory("Production", exception, logs);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/api/Products/1");

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        var traceId = document.RootElement.GetProperty("traceId").GetString();

        // Una sola entrada: el middleware no duplica el registro del handler
        var entry = Assert.Single(
            logs.Entries,
            e => ReferenceEquals(e.Exception, exception));

        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.EndsWith("GlobalExceptionHandler", entry.Category);
        Assert.Contains("GET /api/Products/{id}", entry.Message);
        Assert.DoesNotContain("/api/Products/1", entry.Message);
        Assert.Equal("/api/Products/{id}", entry.Property("Route"));
        Assert.Contains(traceId!, entry.Message);
        Assert.Single(logs.Entries, e => e.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task BadHttpRequestException_KeepsClientStatusCode()
    {
        using var factory = CreateFactory(
            "Production",
            new BadHttpRequestException(
                SensitiveMessage,
                StatusCodes.Status413PayloadTooLarge));
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/api/Products/1");

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);

        Assert.Equal(413, document.RootElement.GetProperty("status").GetInt32());
        Assert.DoesNotContain("Centinela123", body);
    }

    // Regresión: contrato completo del 413, también por la ruta de fallback
    [Fact]
    public async Task PayloadTooLarge_WithNonJsonAccept_ReturnsSafeProblemDetails()
    {
        using var factory = CreateFactory(
            "Production",
            new BadHttpRequestException(
                SensitiveMessage,
                StatusCodes.Status413PayloadTooLarge));
        using var client = CreateClient(factory);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/Products/1");
        request.Headers.Add("Accept", "text/html");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;

        Assert.Equal(
            new[] { "status", "title", "traceId", "type" },
            root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(413, root.GetProperty("status").GetInt32());
        Assert.Equal("Payload Too Large", root.GetProperty("title").GetString());
        Assert.Equal("about:blank", root.GetProperty("type").GetString());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("traceId").GetString()));

        Assert.DoesNotContain("Centinela123", body);
        Assert.DoesNotContain("servidor-interno", body);
        Assert.DoesNotContain(nameof(BadHttpRequestException), body);
        Assert.DoesNotContain(nameof(ThrowingProductRepository), body);
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string environment,
        Exception exception,
        ILoggerProvider? loggerProvider = null)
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
                    services.AddSingleton<IProductRepository>(
                        new ThrowingProductRepository(exception));
                });
            });
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
}
