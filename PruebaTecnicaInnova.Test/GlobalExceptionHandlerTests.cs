using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using PruebaTecnicaInnova.Infrastructure;
using PruebaTecnicaInnova.Test.Infrastructure;
using System.Text;

namespace PruebaTecnicaInnova.Test;

public class GlobalExceptionHandlerTests
{
    // Prueba directa del handler con RequestAborted ya cancelado. Verifica solo
    // que TryHandleAsync no lanza; NO demuestra el comportamiento de Kestrel ni
    // del middleware ante una desconexión real.
    [Theory]
    [InlineData("application/json")]
    [InlineData("text/html")]
    public async Task TryHandleAsync_WithAbortedRequest_DoesNotThrow(string accept)
    {
        using var services = new ServiceCollection()
            .AddLogging()
            .AddProblemDetails()
            .AddSingleton<IExceptionHandler, GlobalExceptionHandler>()
            .BuildServiceProvider();
        using var responseBody = new MemoryStream();
        var aborted = new CancellationToken(canceled: true);
        var context = new DefaultHttpContext
        {
            RequestServices = services,
            RequestAborted = aborted
        };
        context.Request.Headers.Accept = accept;
        context.Response.Body = responseBody;

        var handled = await services
            .GetRequiredService<IExceptionHandler>()
            .TryHandleAsync(context, new InvalidOperationException("fallo"), aborted);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
    }

    // Los datos de la solicitud no deben añadirse a ningún registro
    [Fact]
    public async Task UnhandledException_DoesNotLogRequestData()
    {
        var repository = new ThrowingProductRepository(
            new InvalidOperationException("fallo"),
            failAfterAwait: true);
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(repository, logs);
        using var client = ErrorTestHost.CreateClient(factory);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/Products?token=MARCA-QUERY");
        request.Headers.Add("Authorization", "Bearer MARCA-AUTORIZACION");
        request.Headers.Add("Cookie", "sesion=MARCA-COOKIE");
        request.Headers.Add("X-Api-Key", "MARCA-CABECERA");
        request.Content = new StringContent(
            """{"name":"MARCA-NOMBRE","description":"MARCA-CUERPO","price":10}""",
            Encoding.UTF8,
            "application/json");

        using var response = await client.SendAsync(request);

        await ErrorTestHost.AssertSafeServerErrorAsync(response);

        var entry = ErrorTestHost.SingleHandlerEntry(logs);
        Assert.Contains("POST /api/Products", entry.Message);

        Assert.All(logs.Entries, e =>
        {
            Assert.DoesNotContain("MARCA-", e.Message);
            Assert.DoesNotContain("MARCA-", e.Exception?.ToString() ?? string.Empty);
        });
    }
}
