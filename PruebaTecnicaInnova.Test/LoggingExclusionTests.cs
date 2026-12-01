using Microsoft.AspNetCore.Http;
using PruebaTecnicaInnova.Repositories;
using PruebaTecnicaInnova.Test.Infrastructure;
using System.Text;

namespace PruebaTecnicaInnova.Test;

// Los datos de la solicitud no llegan a ningún registro, incluidos
// propiedades estructuradas y scopes
public class LoggingExclusionTests
{
    private const string Marker = "MARCA-";
    private const string Product =
        """{"name":"MARCA-NOMBRE","description":"MARCA-CUERPO","price":10}""";

    private static readonly (string Name, string Method, string Path, string Body,
        int Status, string Route)[] Scenarios =
    [
        ("creado", "POST", "/api/Products", Product, 201, "/api/Products"),
        ("validacion", "POST", "/api/Products",
            """{"name":"MARCA-NOMBRE","description":"MARCA-CUERPO","price":-1}""",
            400, "/api/Products"),
        ("json-invalido", "POST", "/api/Products", "{ MARCA-JSON",
            400, "/api/Products"),
        ("no-encontrado", "PUT", "/api/Products/999999",
            """{"id":999999,"name":"MARCA-NOMBRE","description":"MARCA-CUERPO","price":10}""",
            404, "/api/Products/{id}"),
        ("demasiado-grande", "POST", "/api/Products", Product, 413, "/api/Products"),
        ("error", "POST", "/api/Products", Product, 500, "/api/Products")
    ];

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();

        foreach (var environment in new[] { "Production", "Development" })
        {
            foreach (var scenario in Scenarios)
            {
                data.Add(environment, scenario.Name);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RequestData_IsNeverLogged(string environment, string name)
    {
        var scenario = Scenarios.Single(s => s.Name == name);
        IProductRepository repository = scenario.Status switch
        {
            413 => new ThrowingProductRepository(
                new BadHttpRequestException("fallo", StatusCodes.Status413PayloadTooLarge)),
            500 => new ThrowingProductRepository(new InvalidOperationException("fallo")),
            _ => new InMemoryProductRepository()
        };
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(repository, logs, environment);
        using var client = ErrorTestHost.CreateClient(factory);

        using var request = new HttpRequestMessage(
            new HttpMethod(scenario.Method),
            $"{scenario.Path}?token=MARCA-QUERY&correo=MARCA-CORREO");
        request.Headers.Add("Authorization", "Bearer MARCA-AUTORIZACION");
        request.Headers.Add("Cookie", "sesion=MARCA-COOKIE");
        request.Headers.Add("X-Api-Key", "MARCA-CLAVE");
        request.Headers.Add("User-Agent", "MARCA-AGENTE");
        request.Headers.Add("Referer", "https://example.test/MARCA-REFERER");
        request.Content = new StringContent(scenario.Body, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);

        Assert.Equal(scenario.Status, (int)response.StatusCode);

        // Controles positivos: el registro existe y los scopes se capturan
        var requestLog = RequestLog.Single(logs);
        RequestLog.AssertSafeFields(
            requestLog,
            scenario.Method,
            scenario.Status,
            scenario.Route);
        Assert.Equal(scenario.Path, requestLog.ScopeValue("RequestPath"));

        Assert.All(logs.Entries, e => Assert.DoesNotContain(Marker, e.AllText()));
    }

    // Separa lo que garantiza nuestra instrumentación de lo que añade ASP.NET
    // Core: su scope de hosting incluye la ruta recibida del cliente
    [Theory]
    [InlineData("/api/MARCA-RUTA", 404, "unmatched")]
    [InlineData("/api/Products/MARCA-ID", 400, "/api/Products/{id}")]
    public async Task ClientPath_IsAbsentFromEntriesButPresentInHostingScope(
        string path,
        int expectedStatus,
        string expectedRoute)
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new InMemoryProductRepository(),
            logs);
        using var client = ErrorTestHost.CreateClient(factory);

        using var response = await client.GetAsync(path);

        Assert.Equal(expectedStatus, (int)response.StatusCode);
        var requestLog = RequestLog.Single(logs);
        RequestLog.AssertSafeFields(requestLog, "GET", expectedStatus, expectedRoute);

        Assert.All(
            logs.Entries,
            e => Assert.DoesNotContain(Marker, e.TextWithoutScopes()));
        Assert.Equal(path, requestLog.ScopeValue("RequestPath"));
    }
}
