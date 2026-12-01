using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PruebaTecnicaInnova.Data;
using PruebaTecnicaInnova.Repositories;
using PruebaTecnicaInnova.Test.Infrastructure;
using System.Text;
using Xunit.Abstractions;

namespace PruebaTecnicaInnova.Test;

// Fallos reales de SQL Server: la API apunta a una base que NO existe.
// Estas pruebas no migran, no crean y no eliminan bases de datos.
public class ProductsSqlFailureTests(ITestOutputHelper output)
{
    private const string Server = @"(localdb)\MSSQLLocalDB";
    private const string DatabasePrefix = "PruebaTecnicaInnova_Fallo_";

    [Theory]
    [InlineData("GET", "/api/Products/1", null)]
    [InlineData("POST", "/api/Products", """{"name":"Producto","price":10}""")]
    public async Task UnavailableDatabase_ReturnsSafe500(
        string method,
        string url,
        string? body)
    {
        var databaseName = $"{DatabasePrefix}{Guid.NewGuid():N}";
        using var logs = new CapturingLoggerProvider();
        using var factory = CreateFactory(databaseName, logs);

        // Antes de cualquier solicitud: si falla, la prueba termina aquí
        AssertIsolatedConnection(factory, databaseName);

        using var client = ErrorTestHost.CreateClient(factory);
        using var request = new HttpRequestMessage(new HttpMethod(method), url);

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request);

        var responseBody = await ErrorTestHost.AssertSafeServerErrorAsync(response);

        // La excepción procede realmente del proveedor SQL Server. No se exige
        // número ni texto: el mismo login fallido puede llegar como 4060 o como
        // 233, cuyo mensaje no menciona la base
        var entry = ErrorTestHost.SingleHandlerEntry(logs);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Single(Chain(entry.Exception).OfType<SqlException>());

        // EF Core confirma que lo que falló fue abrir la conexión aislada
        var connectionError = Assert.Single(
            logs.Entries,
            e => e.EventId.Name == RelationalEventId.ConnectionError.Name);
        Assert.Equal(databaseName, connectionError.Property("database"));
        Assert.Equal(Server, connectionError.Property("server"));

        var account = $@"{Environment.UserDomainName}\{Environment.UserName}";

        foreach (var forbidden in new[]
        {
            databaseName, DatabasePrefix, "PruebaTecnicaInnovaDb", "localdb",
            "Server=", "Database=", account, "Login", "Cannot open",
            "SqlException", "Exception"
        })
        {
            Assert.DoesNotContain(forbidden, responseBody, StringComparison.OrdinalIgnoreCase);
        }

        WriteErrorEntries(logs, databaseName, account);
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string databaseName,
        ILoggerProvider loggerProvider)
    {
        var connectionString = new SqlConnectionStringBuilder
        {
            DataSource = Server,
            InitialCatalog = databaseName,
            IntegratedSecurity = true,
            ConnectTimeout = 10,
            ConnectRetryCount = 0,
            Pooling = false
        }.ConnectionString;

        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                // En Production no se carga appsettings.Development.json
                builder.UseEnvironment("Production");
                builder.UseSetting("ConnectionStrings:ProductsDb", connectionString);
                builder.ConfigureLogging(logging => logging.AddProvider(loggerProvider));

                builder.ConfigureTestServices(services =>
                {
                    // Se elimina toda la configuración original del DbContext
                    services.RemoveAll<ProductsDbContext>();
                    services.RemoveAll<DbContextOptions>();
                    services.RemoveAll<DbContextOptions<ProductsDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<ProductsDbContext>>();

                    // Sin EnableRetryOnFailure: no hay reintentos de EF Core
                    services.AddDbContext<ProductsDbContext>(
                        options => options.UseSqlServer(connectionString));
                });
            });
    }

    private static void AssertIsolatedConnection(
        WebApplicationFactory<Program> factory,
        string databaseName)
    {
        Assert.Equal(
            "Production",
            factory.Services.GetRequiredService<IHostEnvironment>().EnvironmentName);

        using var scope = factory.Services.CreateScope();

        Assert.IsType<EfProductRepository>(
            scope.ServiceProvider.GetRequiredService<IProductRepository>());

        var db = scope.ServiceProvider.GetRequiredService<ProductsDbContext>();

        Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", db.Database.ProviderName);

        // Conexión efectiva del DbContext; inspeccionarla no la abre
        var effective = new SqlConnectionStringBuilder(
            db.Database.GetDbConnection().ConnectionString);

        Assert.Equal(Server, effective.DataSource);
        Assert.Equal(databaseName, effective.InitialCatalog);
        Assert.StartsWith(DatabasePrefix, effective.InitialCatalog);
        Assert.True(effective.IntegratedSecurity);
        Assert.Empty(effective.UserID);
        Assert.Empty(effective.Password);
        Assert.Empty(effective.AttachDBFilename);
        Assert.Empty(effective.FailoverPartner);
        Assert.Equal(10, effective.ConnectTimeout);
        Assert.Equal(0, effective.ConnectRetryCount);
        Assert.False(db.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    private static IEnumerable<Exception> Chain(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            yield return exception;
        }
    }

    // Resume los errores registrados sin reproducir sus mensajes
    private void WriteErrorEntries(
        CapturingLoggerProvider logs,
        string databaseName,
        string account)
    {
        foreach (var entry in logs.Entries.Where(e => e.Level >= LogLevel.Warning))
        {
            var text = $"{entry.Message} {entry.Exception}";

            output.WriteLine(
                $"{entry.Level} | {entry.Category} | " +
                $"EventId {entry.EventId.Id} {entry.EventId.Name} | " +
                $"{string.Join(" > ", Chain(entry.Exception).Select(e => e.GetType().Name))} | " +
                $"contiene base={text.Contains(databaseName)} " +
                $"cuenta={text.Contains(account, StringComparison.OrdinalIgnoreCase)} " +
                $"servidor={text.Contains("localdb", StringComparison.OrdinalIgnoreCase)}");
        }
    }
}
