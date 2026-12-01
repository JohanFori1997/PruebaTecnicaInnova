using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using PruebaTecnicaInnova.Controllers;
using PruebaTecnicaInnova.Repositories;
using PruebaTecnicaInnova.Test.Infrastructure;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PruebaTecnicaInnova.Test;

// ProblemDetails devuelve Activity.Id (00-TraceId-SpanId-flags), que el
// manejador registra como ActivityId. La propiedad TraceId de todos los
// registros lleva Activity.TraceId, su segundo segmento
public class TraceCorrelationTests
{
    private const string W3CPattern = "^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$";
    private const string ClientTraceId = "4bf92f3577b34da6a3ce929d0e0e4736";
    private const string ClientSpanId = "00f067aa0ba902b7";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ServerError_CorrelatesResponseAndLogs(bool sendTraceParent)
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = CreateFailingFactory(logs);
        using var client = ErrorTestHost.CreateClient(factory);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/Products/1");

        if (sendTraceParent)
        {
            request.Headers.Add("traceparent", $"00-{ClientTraceId}-{ClientSpanId}-01");
        }

        using var response = await client.SendAsync(request);

        var traceId = await ReadTraceIdAsync(response);
        var traceSegment = traceId.Split('-')[1];
        var requestLog = RequestLog.Single(logs);
        var handlerLog = ErrorTestHost.SingleHandlerEntry(logs);

        Assert.Matches(W3CPattern, traceId);
        Assert.Equal(traceSegment, requestLog.Property("TraceId"));
        Assert.Equal(traceSegment, requestLog.ScopeValue("TraceId"));
        Assert.Equal(traceSegment, handlerLog.ScopeValue("TraceId"));
        Assert.Equal(traceId, handlerLog.Property("ActivityId"));
        Assert.Equal(traceSegment, handlerLog.Property("TraceId"));

        if (sendTraceParent)
        {
            Assert.Equal(ClientTraceId, traceSegment);
            Assert.Equal(ClientSpanId, requestLog.ScopeValue("ParentId"));
        }
        else
        {
            Assert.NotEqual(ClientTraceId, traceSegment);
        }
    }

    // Una búsqueda exacta por TraceId encuentra el manejador y el registro HTTP
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandlerLog_SeparatesActivityIdFromTraceId(bool payloadTooLarge)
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

        var activityId = await ReadTraceIdAsync(response);
        var traceId = activityId.Split('-')[1];
        var requestLog = RequestLog.Single(logs);
        var handlerLog = ErrorTestHost.SingleHandlerEntry(logs);

        Assert.Matches(W3CPattern, handlerLog.Property("ActivityId"));
        Assert.Equal(activityId, handlerLog.Property("ActivityId"));
        Assert.Matches("^[0-9a-f]{32}$", handlerLog.Property("TraceId"));
        Assert.Contains($"TraceId: {traceId}. ActivityId: {activityId}", handlerLog.Message);

        var sameTrace = logs.Entries
            .Where(e => e.Property("TraceId") == traceId)
            .ToList();
        Assert.Equal(2, sameTrace.Count);
        Assert.Contains(handlerLog, sameTrace);
        Assert.Contains(requestLog, sameTrace);
    }

    [Fact]
    public async Task NotFoundProblemDetails_CorrelatesWithRequestLog()
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new InMemoryProductRepository(),
            logs);
        using var client = ErrorTestHost.CreateClient(factory);

        using var response = await client.GetAsync("/api/Products/999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var traceId = await ReadTraceIdAsync(response);
        Assert.Equal(
            traceId.Split('-')[1],
            RequestLog.Single(logs).Property("TraceId"));
    }

    // Una misma traza: evento de operación, registros HTTP y ProblemDetails
    [Fact]
    public async Task SameTrace_IsSharedByOperationRequestLogsAndProblemDetails()
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new InMemoryProductRepository(),
            logs);
        using var client = ErrorTestHost.CreateClient(factory);
        client.DefaultRequestHeaders.Add(
            "traceparent",
            $"00-{ClientTraceId}-{ClientSpanId}-01");

        using var created = await client.PostAsJsonAsync(
            "/api/Products",
            new { name = "Producto", price = 10 });
        using var notFound = await client.GetAsync("/api/Products/999999");

        var problemTraceId = await ReadTraceIdAsync(notFound);
        Assert.NotEqual(ClientTraceId, problemTraceId);
        Assert.Equal(ClientTraceId, problemTraceId.Split('-')[1]);

        SpinWait.SpinUntil(
            () => logs.Entries.Count(e => e.Category == RequestLog.Category) == 2,
            TimeSpan.FromSeconds(5));
        var related = logs.Entries
            .Where(e => e.Category == RequestLog.Category ||
                e.Category == typeof(ProductsController).FullName)
            .ToList();

        Assert.Equal(3, related.Count);
        Assert.All(related, e => Assert.Equal(ClientTraceId, e.Property("TraceId")));
    }

    // Sin ProblemDetails no hay traceId en la respuesta: los registros se
    // correlacionan entre sí y no se añade ninguna cabecera
    [Fact]
    public async Task SuccessfulOperation_SharesTraceIdAndAddsNoHeaders()
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new InMemoryProductRepository(),
            logs);
        using var client = ErrorTestHost.CreateClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/Products",
            new { name = "Producto", price = 10 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var requestTraceId = RequestLog.Single(logs).Property("TraceId");
        var operationLog = Assert.Single(
            logs.Entries,
            e => e.Category == typeof(ProductsController).FullName);

        Assert.False(string.IsNullOrEmpty(requestTraceId));
        Assert.Equal(requestTraceId, operationLog.Property("TraceId"));
        Assert.Equal(requestTraceId, operationLog.ScopeValue("TraceId"));

        foreach (var header in new[]
        {
            "traceparent", "traceresponse", "Request-Id", "X-Correlation-ID"
        })
        {
            Assert.False(response.Headers.Contains(header), header);
        }
    }

    // Cabeceras de traza mal formadas o no estándar: se ignoran
    [Theory]
    [InlineData("traceparent", "MARCA-MALFORMADO")]
    [InlineData("traceparent", "00-zzzz-MARCA-01")]
    [InlineData("Request-Id", "|MARCA-REQUESTID.1.")]
    [InlineData("tracestate", "k=MARCA-STATE")]
    [InlineData("baggage", "k=MARCA-BAGGAGE")]
    [InlineData("Correlation-Context", "k=MARCA-CONTEXT")]
    public async Task UntrustedTraceHeader_IsNotReflected(string header, string value)
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = CreateFailingFactory(logs);
        using var client = ErrorTestHost.CreateClient(factory);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/Products/1");
        Assert.True(request.Headers.TryAddWithoutValidation(header, value));

        using var response = await client.SendAsync(request);

        var traceId = await ReadTraceIdAsync(response);
        Assert.Matches(W3CPattern, traceId);
        Assert.DoesNotContain("MARCA", await response.Content.ReadAsStringAsync());
        Assert.Equal(traceId.Split('-')[1], RequestLog.Single(logs).Property("TraceId"));
        Assert.All(logs.Entries, e => Assert.DoesNotContain("MARCA", e.AllText()));
    }

    private static WebApplicationFactory<Program> CreateFailingFactory(
        CapturingLoggerProvider logs) =>
        ErrorTestHost.CreateFactory(
            new ThrowingProductRepository(
                new InvalidOperationException("fallo"),
                failAfterAwait: true),
            logs);

    private static async Task<string> ReadTraceIdAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        return document.RootElement.GetProperty("traceId").GetString()!;
    }
}
