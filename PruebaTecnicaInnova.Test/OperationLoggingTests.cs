using Microsoft.Extensions.Logging;
using PruebaTecnicaInnova.Controllers;
using PruebaTecnicaInnova.Dtos;
using PruebaTecnicaInnova.Repositories;
using PruebaTecnicaInnova.Test.Infrastructure;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;

namespace PruebaTecnicaInnova.Test;

// Eventos de negocio del controlador
public class OperationLoggingTests
{
    [Fact]
    public async Task SuccessfulOperations_LogStableEventsWithOnlyProductId()
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new InMemoryProductRepository(),
            logs);
        using var client = ErrorTestHost.CreateClient(factory);

        using var created = await client.PostAsJsonAsync(
            "/api/Products",
            new { name = "NOMBRE-PRIVADO", description = "DETALLE-PRIVADO", price = 10 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<ProductResponse>())!.Id;

        using var updated = await client.PutAsJsonAsync(
            $"/api/Products/{id}",
            new { id, name = "NOMBRE-PRIVADO", description = "DETALLE-PRIVADO", price = 20 });
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);

        using var deleted = await client.DeleteAsync($"/api/Products/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var events = OperationEvents(logs);
        Assert.Equal(new[] { 1001, 1002, 1003 }, events.Select(e => e.EventId.Id));
        // Cada evento comparte TraceId con el registro HTTP de su solicitud
        SpinWait.SpinUntil(
            () => logs.Entries.Count(e => e.Category == RequestLog.Category) == 3,
            TimeSpan.FromSeconds(5));
        var requests = logs.Entries
            .Where(e => e.Category == RequestLog.Category)
            .ToList();
        Assert.Equal(
            new[] { "POST", "PUT", "DELETE" },
            events.Select(e => Assert.Single(
                requests,
                r => r.Property("TraceId") == e.Property("TraceId")).Property("Method")));

        Assert.All(events, e =>
        {
            Assert.Equal(LogLevel.Information, e.Level);
            Assert.Equal(
                new[] { "ProductId", "TraceId", "{OriginalFormat}" },
                e.Properties.Select(p => p.Key).Order(StringComparer.Ordinal));
            Assert.Equal(id.ToString(CultureInfo.InvariantCulture), e.Property("ProductId"));
            Assert.Matches("^[0-9a-f]{32}$", e.Property("TraceId"));
            Assert.Equal(e.ScopeValue("TraceId"), e.Property("TraceId"));
            Assert.DoesNotContain("PRIVADO", e.AllText());
        });
    }

    // Operaciones rechazadas o sin resultado: no hay evento
    [Theory]
    [InlineData("PUT", "/api/Products/999999", """{"id":999999,"name":"Producto","price":1}""", 404)]
    [InlineData("DELETE", "/api/Products/999999", null, 404)]
    [InlineData("PUT", "/api/Products/1", """{"id":2,"name":"Producto","price":1}""", 400)]
    [InlineData("POST", "/api/Products", """{"name":"AB","price":1}""", 400)]
    public async Task UnsuccessfulOperation_LogsNoEvent(
        string method,
        string url,
        string? body,
        int expectedStatus)
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new InMemoryProductRepository(),
            logs);
        using var client = ErrorTestHost.CreateClient(factory);

        using var response = await SendAsync(client, method, url, body);

        Assert.Equal(expectedStatus, (int)response.StatusCode);
        RequestLog.Single(logs);
        Assert.Empty(OperationEvents(logs));
    }

    // Si la persistencia falla, no se anuncia una operación que no ocurrió
    [Theory]
    [InlineData("POST", "/api/Products", """{"name":"Producto","price":1}""")]
    [InlineData("PUT", "/api/Products/1", """{"id":1,"name":"Producto","price":1}""")]
    [InlineData("DELETE", "/api/Products/1", null)]
    public async Task FailedPersistence_LogsNoEvent(
        string method,
        string url,
        string? body)
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new ThrowingProductRepository(
                new InvalidOperationException("fallo"),
                failAfterAwait: true),
            logs);
        using var client = ErrorTestHost.CreateClient(factory);

        using var response = await SendAsync(client, method, url, body);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        RequestLog.Single(logs);
        Assert.Empty(OperationEvents(logs));
    }

    private static List<LogEntry> OperationEvents(CapturingLoggerProvider logs) =>
        logs.Entries
            .Where(e => e.Category == typeof(ProductsController).FullName)
            .ToList();

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        string method,
        string url,
        string? body)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), url);

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return await client.SendAsync(request);
    }
}
