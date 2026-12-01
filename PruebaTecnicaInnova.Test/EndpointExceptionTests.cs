using Microsoft.EntityFrameworkCore;
using PruebaTecnicaInnova.Repositories;
using PruebaTecnicaInnova.Test.Infrastructure;
using System.Text;

namespace PruebaTecnicaInnova.Test;

// El manejador global en todos los endpoints del controlador
public class EndpointExceptionTests
{
    private const string Secret = "SECRETO-CENTINELA-7f3a";

    private const string NewProduct = """{"name":"Producto","price":10}""";
    private const string ExistingProduct = """{"id":1,"name":"Producto","price":10}""";

    private static readonly (string Method, string Url, string? Body, string Operation)[] Endpoints =
    [
        ("GET", "/api/Products", null,
            nameof(IProductRepository.GetAllProductsAsync)),
        ("GET", "/api/Products/1", null,
            nameof(IProductRepository.GetProductByIdAsync)),
        ("GET", "/api/Products/minprice/100", null,
            nameof(IProductRepository.GetProductsByMinPriceAsync)),
        ("GET", "/api/Products/paged", null,
            nameof(IProductRepository.GetPagedProductsAsync)),
        ("POST", "/api/Products", NewProduct,
            nameof(IProductRepository.AddProductAsync)),
        ("PUT", "/api/Products/1", ExistingProduct,
            nameof(IProductRepository.UpdateProductAsync)),
        ("DELETE", "/api/Products/1", null,
            nameof(IProductRepository.DeleteProductAsync))
    ];

    // Cada endpoint, con fallo síncrono y asíncrono
    public static TheoryData<string, string, string?, string, bool> EndpointCases()
    {
        var data = new TheoryData<string, string, string?, string, bool>();

        foreach (var (method, url, body, operation) in Endpoints)
        {
            data.Add(method, url, body, operation, false);
            data.Add(method, url, body, operation, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EndpointCases))]
    public async Task Endpoint_WhenRepositoryFails_ReturnsSafe500(
        string method,
        string url,
        string? body,
        string operation,
        bool failAfterAwait)
    {
        var repository = new ThrowingProductRepository(
            new InvalidOperationException(Secret),
            failAfterAwait);
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(repository, logs);
        using var client = ErrorTestHost.CreateClient(factory);

        using var response = await SendAsync(client, method, url, body);

        var responseBody = await ErrorTestHost.AssertSafeServerErrorAsync(response);
        AssertNothingLeaked(responseBody);
        Assert.Equal(operation, Assert.Single(repository.Operations));
        ErrorTestHost.SingleHandlerEntry(logs);
    }

    public static TheoryData<string, Exception> DataAccessExceptions() => new()
    {
        {
            "PUT",
            new DbUpdateException(Secret, new InvalidOperationException($"{Secret}-interno"))
        },
        // Sigue siendo 500: el tratamiento como 409 queda para otro sprint
        { "PUT", new DbUpdateConcurrencyException(Secret) },
        { "DELETE", new TimeoutException(Secret) }
    };

    [Theory]
    [MemberData(nameof(DataAccessExceptions), DisableDiscoveryEnumeration = true)]
    public async Task DataAccessException_ReturnsSafe500(
        string method,
        Exception exception)
    {
        var repository = new ThrowingProductRepository(exception, failAfterAwait: true);
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(repository, logs);
        using var client = ErrorTestHost.CreateClient(factory);

        using var response = await SendAsync(
            client,
            method,
            "/api/Products/1",
            method == "PUT" ? ExistingProduct : null);

        var responseBody = await ErrorTestHost.AssertSafeServerErrorAsync(response);
        AssertNothingLeaked(responseBody);
        Assert.DoesNotContain(exception.GetType().Name, responseBody);
        Assert.Same(exception, ErrorTestHost.SingleHandlerEntry(logs).Exception);
    }

    private static void AssertNothingLeaked(string responseBody)
    {
        Assert.DoesNotContain(Secret, responseBody);
        Assert.DoesNotContain("Exception", responseBody);
        Assert.DoesNotContain(nameof(ThrowingProductRepository), responseBody);
    }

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
