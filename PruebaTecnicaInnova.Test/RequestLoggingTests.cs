using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PruebaTecnicaInnova.Infrastructure;
using PruebaTecnicaInnova.Repositories;
using PruebaTecnicaInnova.Test.Infrastructure;
using System.Text;

namespace PruebaTecnicaInnova.Test;

public class RequestLoggingTests
{
    [Theory]
    [InlineData("GET", "/api/Products", null, 200, "/api/Products")]
    [InlineData("GET", "/api/Products/1", null, 200, "/api/Products/{id}")]
    [InlineData("GET", "/api/Products/minprice/100", null, 200,
        "/api/Products/minprice/{minPrice}")]
    [InlineData("GET", "/api/Products/paged", null, 200, "/api/Products/paged")]
    [InlineData("POST", "/api/Products", """{"name":"Producto","price":10}""", 201,
        "/api/Products")]
    [InlineData("PUT", "/api/Products/1", """{"id":1,"name":"Producto","price":10}""", 204,
        "/api/Products/{id}")]
    [InlineData("DELETE", "/api/Products/1", null, 204, "/api/Products/{id}")]
    [InlineData("GET", "/api/Products/999999", null, 404, "/api/Products/{id}")]
    [InlineData("GET", "/api/Products/abc", null, 400, "/api/Products/{id}")]
    [InlineData("GET", "/api/no-existe", null, 404, "unmatched")]
    [InlineData("DELETE", "/api/Products", null, 405, "unmatched")]
    public async Task Request_IsLoggedOnceWithSafeFields(
        string method,
        string url,
        string? body,
        int expectedStatus,
        string expectedRoute)
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new InMemoryProductRepository(),
            logs);
        using var client = ErrorTestHost.CreateClient(factory);
        using var request = new HttpRequestMessage(new HttpMethod(method), url);

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request);

        Assert.Equal(expectedStatus, (int)response.StatusCode);
        RequestLog.AssertSafeFields(
            RequestLog.Single(logs),
            method,
            expectedStatus,
            expectedRoute);
    }

    // El estado es el final y la ruta se conserva aunque haya una excepción
    [Theory]
    [InlineData(false, 500)]
    [InlineData(true, 413)]
    public async Task FailedRequest_LogsFinalStatusAndRouteTemplate(
        bool payloadTooLarge,
        int expectedStatus)
    {
        Exception exception = payloadTooLarge
            ? new BadHttpRequestException("fallo", StatusCodes.Status413PayloadTooLarge)
            : new InvalidOperationException("fallo");
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new ThrowingProductRepository(exception, failAfterAwait: true),
            logs);
        using var client = ErrorTestHost.CreateClient(factory);

        using var response = await client.GetAsync("/api/Products/1");

        Assert.Equal(expectedStatus, (int)response.StatusCode);
        RequestLog.AssertSafeFields(
            RequestLog.Single(logs),
            "GET",
            expectedStatus,
            "/api/Products/{id}");
    }

    // Un método inventado no llega a ningún registro
    [Theory]
    [InlineData("/api/Products", 405)]
    [InlineData("/api/no-existe", 404)]
    public async Task UnknownMethod_IsLoggedAsOther(string url, int expectedStatus)
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new InMemoryProductRepository(),
            logs);
        using var client = ErrorTestHost.CreateClient(factory);
        using var request = new HttpRequestMessage(new HttpMethod("MARCAMETODO"), url);

        using var response = await client.SendAsync(request);

        Assert.Equal(expectedStatus, (int)response.StatusCode);
        RequestLog.AssertSafeFields(
            RequestLog.Single(logs),
            "OTHER",
            expectedStatus,
            "unmatched");
        Assert.All(
            logs.Entries,
            e => Assert.DoesNotContain(
                "MARCAMETODO",
                e.AllText(),
                StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("GET", "GET")]
    [InlineData("get", "GET")]
    [InlineData("HEAD", "HEAD")]
    [InlineData("POST", "POST")]
    [InlineData("PUT", "PUT")]
    [InlineData("PATCH", "PATCH")]
    [InlineData("DELETE", "DELETE")]
    [InlineData("OPTIONS", "OPTIONS")]
    [InlineData("TRACE", "TRACE")]
    [InlineData("CONNECT", "CONNECT")]
    [InlineData("GETX", "OTHER")]
    [InlineData("MARCAMETODO", "OTHER")]
    [InlineData("", "OTHER")]
    public void Method_IsNormalizedWithExplicitList(string received, string expected) =>
        Assert.Equal(expected, SafeLogValues.Method(received));

    // Guarda: falla si alguien añade cabeceras, ruta, query o cuerpos
    [Fact]
    public void HttpLogging_UsesClosedFieldList()
    {
        using var factory = ErrorTestHost.CreateFactory(new InMemoryProductRepository());

        var options = factory.Services
            .GetRequiredService<IOptions<HttpLoggingOptions>>()
            .Value;

        // Sin RequestMethod: el método original no debe registrarse
        Assert.Equal(
            HttpLoggingFields.ResponseStatusCode |
            HttpLoggingFields.Duration,
            options.LoggingFields);
        Assert.True(options.CombineLogs);
    }
}
