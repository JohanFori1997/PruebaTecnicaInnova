using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PruebaTecnicaInnova.Repositories;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace PruebaTecnicaInnova.Test;

// Regresión de los contratos HTTP de error 400 y 404
public class ErrorContractTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ErrorContractTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IProductRepository>();
                services.AddSingleton<IProductRepository, InMemoryProductRepository>();
            });
        })
        .CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
    }

    [Theory]
    [InlineData("POST", "/api/Products", """{"name":"AB","price":100}""", "Name")]
    [InlineData("POST", "/api/Products", """{"name":"Producto","price":-1}""", "Price")]
    [InlineData("PUT", "/api/Products/1", """{"id":0,"name":"Producto","price":1}""", "id")]
    [InlineData("GET", "/api/Products/abc", null, "id")]
    [InlineData("GET", "/api/Products/paged?pageSize=101", null, "pageSize")]
    public async Task InvalidInput_Returns400ValidationProblem(
        string method,
        string url,
        string? body,
        string invalidField)
    {
        using var response = await SendAsync(method, url, body);

        using var document = await AssertProblemAsync(response, HttpStatusCode.BadRequest);

        Assert.True(document.RootElement
            .GetProperty("errors")
            .TryGetProperty(invalidField, out _));
    }

    [Fact]
    public async Task MalformedJson_Returns400ValidationProblem()
    {
        using var response = await SendAsync("POST", "/api/Products", "{ no es json");

        using var document = await AssertProblemAsync(response, HttpStatusCode.BadRequest);

        Assert.True(document.RootElement.TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task GetProduct_NotFound_ReturnsProblemDetails()
    {
        using var response = await SendAsync("GET", "/api/Products/999999", null);

        using var document = await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("PUT", "/api/Products/1", """{"id":2,"name":"Producto","price":1}""",
        HttpStatusCode.BadRequest,
        "El ID del producto no coincide con el ID en la URL.")]
    [InlineData("PUT", "/api/Products/999999", """{"id":999999,"name":"Producto","price":1}""",
        HttpStatusCode.NotFound,
        "No se encontró el producto con ID 999999.")]
    [InlineData("DELETE", "/api/Products/999999", null,
        HttpStatusCode.NotFound,
        "No se encontró el producto con ID 999999.")]
    [InlineData("GET", "/api/Products/minprice/100000", null,
        HttpStatusCode.NotFound,
        "No se encontraron productos con un precio mínimo de 100000.")]
    public async Task ActionsWithMessage_ReturnPlainText(
        string method,
        string url,
        string? body,
        HttpStatusCode expectedStatus,
        string expectedMessage)
    {
        using var response = await SendAsync(method, url, body);

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(expectedMessage, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnknownRoute_Returns404WithEmptyBody()
    {
        using var response = await SendAsync("GET", "/api/no-existe", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    private async Task<HttpResponseMessage> SendAsync(
        string method,
        string url,
        string? body)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), url);

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return await _client.SendAsync(request);
    }

    private static async Task<JsonDocument> AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        Assert.Equal((int)expectedStatus, root.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("type").GetString()));
        Assert.False(string.IsNullOrEmpty(root.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrEmpty(root.GetProperty("traceId").GetString()));

        return document;
    }
}
