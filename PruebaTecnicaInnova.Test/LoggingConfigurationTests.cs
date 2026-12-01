using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PruebaTecnicaInnova.Data;
using PruebaTecnicaInnova.Repositories;
using PruebaTecnicaInnova.Test.Infrastructure;

namespace PruebaTecnicaInnova.Test;

// Guardas sobre los niveles de registro que se entregan en appsettings
public class LoggingConfigurationTests
{
    [Theory]
    [InlineData("Production", false)]
    [InlineData("Development", true)]
    public void CategoryLevels_FollowEnvironmentPolicy(
        string environment,
        bool sqlCommandsAtInformation)
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = ErrorTestHost.CreateFactory(
            new InMemoryProductRepository(),
            logs,
            environment);
        var loggers = factory.Services.GetRequiredService<ILoggerFactory>();

        bool IsEnabled(string category, LogLevel level) =>
            loggers.CreateLogger(category).IsEnabled(level);

        const string commands = "Microsoft.EntityFrameworkCore.Database.Command";
        Assert.Equal(sqlCommandsAtInformation, IsEnabled(commands, LogLevel.Information));

        foreach (var category in new[]
        {
            commands,
            "Microsoft.EntityFrameworkCore.Database.Connection",
            "Microsoft.EntityFrameworkCore.Query",
            "Microsoft.EntityFrameworkCore.Update"
        })
        {
            Assert.True(IsEnabled(category, LogLevel.Warning), category);
            Assert.True(IsEnabled(category, LogLevel.Error), category);
        }

        Assert.True(IsEnabled(RequestLog.Category, LogLevel.Information));

        // Sus registros "Request starting" incluyen la query string
        Assert.False(IsEnabled(
            "Microsoft.AspNetCore.Hosting.Diagnostics",
            LogLevel.Information));
    }

    // Solo resuelve las opciones: no crea el DbContext ni abre conexiones
    [Fact]
    public void Production_DoesNotEnableSensitiveDataLoggingNorDetailedErrors()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var scope = factory.Services.CreateScope();

        var options = scope.ServiceProvider
            .GetRequiredService<DbContextOptions<ProductsDbContext>>()
            .FindExtension<CoreOptionsExtension>();

        Assert.NotNull(options);
        Assert.False(options.IsSensitiveDataLoggingEnabled);
        Assert.False(options.DetailedErrorsEnabled);
    }
}
