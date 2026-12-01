using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PruebaTecnicaInnova.Infrastructure;
using PruebaTecnicaInnova.Test.Infrastructure;
using System.Net;

namespace PruebaTecnicaInnova.Test;

// El registro del manejador global usa la plantilla, no la ruta recibida
public class HandlerLoggingTests
{
    [Theory]
    [InlineData(false, "/api/Products/987654321", "/api/Products/{id}", "987654321")]
    [InlineData(true, "/api/Products/987654321", "/api/Products/{id}", "987654321")]
    [InlineData(false, "/API/products/minprice/123456.75",
        "/api/Products/minprice/{minPrice}", "123456.75")]
    public async Task HandlerLog_UsesRouteTemplate(
        bool payloadTooLarge,
        string path,
        string expectedRoute,
        string segment)
    {
        Exception exception = payloadTooLarge
            ? new BadHttpRequestException("fallo", StatusCodes.Status413PayloadTooLarge)
            : new InvalidOperationException("fallo");
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new ThrowingProductRepository(exception, failAfterAwait: true),
            logs);
        using var client = ErrorTestHost.CreateClient(factory);

        using var response = await client.GetAsync(path);

        var entry = ErrorTestHost.SingleHandlerEntry(logs);
        Assert.Equal(expectedRoute, entry.Property("Route"));
        Assert.Contains($"GET {expectedRoute}", entry.Message);
        Assert.DoesNotContain(segment, entry.TextWithoutScopes());
        Assert.DoesNotContain(path, entry.TextWithoutScopes());
    }

    [Fact]
    public async Task HandlerLog_DoesNotContainFreeTextSegment()
    {
        using var logs = new CapturingLoggerProvider();
        using var baseFactory = ErrorTestHost.CreateFactory(
            new ThrowingProductRepository(new InvalidOperationException("sin uso")),
            logs);
        using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddControllers()
                    .AddApplicationPart(typeof(ArbitrarySegmentController).Assembly)));
        using var client = ErrorTestHost.CreateClient(factory);

        using var response = await client.GetAsync("/pruebas/segmento/MARCA-SEGMENTO");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var entry = ErrorTestHost.SingleHandlerEntry(logs);
        Assert.Equal("/pruebas/segmento/{valor}", entry.Property("Route"));
        Assert.DoesNotContain("MARCA", entry.TextWithoutScopes());
        Assert.All(
            logs.Entries,
            e => Assert.DoesNotContain("MARCA", e.TextWithoutScopes()));
    }

    // Prueba directa: sin plantilla fiable se registra "unmatched"
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutRouteTemplate_LogsUnmatchedAndNormalizedMethod(
        bool featureWithoutEndpoint)
    {
        var exception = new InvalidOperationException("fallo");
        using var logs = new CapturingLoggerProvider();
        using var services = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(logs))
            .AddProblemDetails()
            .AddSingleton<IExceptionHandler, GlobalExceptionHandler>()
            .BuildServiceProvider();
        using var responseBody = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = "MARCAMETODO";
        context.Request.Path = "/MARCA-SEGMENTO";
        context.Response.Body = responseBody;

        if (featureWithoutEndpoint)
        {
            context.Features.Set<IExceptionHandlerFeature>(
                new ExceptionHandlerFeature
                {
                    Error = exception,
                    Path = "/MARCA-SEGMENTO"
                });
        }

        await services
            .GetRequiredService<IExceptionHandler>()
            .TryHandleAsync(context, exception, CancellationToken.None);

        var entry = ErrorTestHost.SingleHandlerEntry(logs);
        Assert.Equal("unmatched", entry.Property("Route"));
        Assert.Equal("OTHER", entry.Property("RequestMethod"));
        Assert.DoesNotContain("MARCA", entry.AllText());
    }
}
