# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Layout

ASP.NET Core Web API (.NET 10, EF Core 10, SQL Server LocalDB) for a single `Product` resource. The repository root holds `global.json`, the CI workflow, `PruebaTecnicaInnova/` (API), `PruebaTecnicaInnova.Test/` (xUnit) and `docs/`. The solution file lives inside the API folder, not at the root, so commands run from the root need an explicit path.

## Commands

Run from the repository root.

```
dotnet build PruebaTecnicaInnova/PruebaTecnicaInnova.sln
dotnet format PruebaTecnicaInnova/PruebaTecnicaInnova.sln --verify-no-changes

dotnet test PruebaTecnicaInnova.Test                                   # full suite, needs LocalDB
dotnet test PruebaTecnicaInnova.Test --configuration Release           # full suite as CI builds it
dotnet test PruebaTecnicaInnova.Test --filter "FullyQualifiedName!~ProductsSql"   # without LocalDB
dotnet test PruebaTecnicaInnova.Test --filter "FullyQualifiedName~ProductsControllerTests.PutProduct_WhenProductExists_Returns204"

dotnet run --project PruebaTecnicaInnova --launch-profile https        # Swagger UI at /swagger
```

At the end of Sprint 04 the full suite has 147 tests and the filtered run 141. The filter excludes both classes that need LocalDB: `ProductsSqlIntegrationTests` and `ProductsSqlFailureTests`. Name any new LocalDB-dependent class `ProductsSql...` so it stays correct.

The app does not migrate on startup. With the `dotnet-ef` global tool (see the database rules before running anything that writes):

```
dotnet ef migrations add <Name> --project PruebaTecnicaInnova --output-dir Data/Migrations
dotnet ef database update --project PruebaTecnicaInnova
```

CI (`.github/workflows/dotnet-ci.yml`) runs on Windows, starts LocalDB, then builds and tests the test project in Release. It deliberately produces no TRX file and uploads no artifact; do not reintroduce them.

## Architecture

`ProductsController` → `IProductRepository` → `EfProductRepository` → `ProductsDbContext`. There is deliberately no service layer; the controller does the DTO ↔ entity mapping and repositories deal only in the `Product` entity (and `PagedResult<T>`). Cross-cutting pieces live in `PruebaTecnicaInnova/Infrastructure/`.

- **Two repository implementations.** `EfProductRepository` is the one registered in `Program.cs`. `InMemoryProductRepository` lives in the API project but is used only by tests, which also depend on its six seeded products. A change to `IProductRepository` must be made in both, and in the test double `ThrowingProductRepository`.
- **Validation is declared in several places** that must be kept in step: the request DTOs (what HTTP input is validated against), `Product` data annotations (exercised by unit tests), and `ProductsDbContext.OnModelCreating` (the schema). Paging limits are attributes on the controller action parameters.
- **Decimal ranges on DTOs are culture-invariant** (`ParseLimitsInInvariantCulture`, `ConvertValueInInvariantCulture`). Keep those flags; tests run validation under `es-CO` and `en-US`.
- **HTTP contracts are pinned by tests.** Responses use `ProductResponse` with exactly `id`, `name`, `description`, `price`. Error bodies for 400/404 are not uniform (some actions return a plain string, others the framework's `ProblemDetails`); `ErrorContractTests` fixes them as they are, so do not add `UseStatusCodePages`. `minprice` returns 404 when nothing matches.
- **The only connection string is in `appsettings.Development.json`** (`ConnectionStrings:ProductsDb`). Other environments must supply it.

## Error handling

`GlobalExceptionHandler` (`IExceptionHandler` + `AddProblemDetails`) is the single place for unhandled exceptions, in every environment.

- Unexpected errors return 500 `application/problem+json` with exactly `type`, `title`, `status`, `traceId`. Never add exception messages or other details.
- `BadHttpRequestException` keeps its status code, with `type: about:blank` and the standard reason phrase as `title`.
- The response is JSON even if `Accept` rejects it. The fallback write intentionally passes no cancellation token: passing it throws when the client has disconnected.
- .NET 10 suppresses the middleware's own diagnostics for handled exceptions, so the handler's log is the application's record (EF Core also logs its own database errors).
- Started responses and client aborts are left to the framework. `DbUpdateConcurrencyException` is still a 500 on purpose.

## Logging and observability

Details, guarantees and accepted risks are in `docs/observabilidad.md`.

- `UseHttpLogging` must stay before `UseExceptionHandler`, so the final status is logged.
- HTTP log: one entry per request. The middleware contributes only `StatusCode` and `Duration`; `SafeHttpLoggingInterceptor` adds `Method`, `Route` and `TraceId`. Do not enable the middleware's method, path, query, header or body fields.
- Request-derived values go through `SafeLogValues`: method from a fixed list or `OTHER`; route as the endpoint template or `unmatched`; `TraceId`. The exception middleware clears the endpoint, so the handler reads it from `IExceptionHandlerFeature`.
- Operation events are `[LoggerMessage]` methods in `ProductsController`: EventId 1001 created, 1002 updated, 1003 deleted. They carry only `ProductId` and `TraceId`, and are emitted after the repository reports success.
- Correlation: the response's `traceId` is `Activity.Id` (logged by the handler as `ActivityId`). The `TraceId` log property always means `Activity.TraceId`, 32 hex characters, the second segment of that value. Do not change the response field or add correlation headers.
- Levels in `appsettings*.json`: the HttpLogging category is at `Information`; EF Core `Database.Command` is `Warning` outside Development; keep `Microsoft.AspNetCore` at `Warning`, because its "Request starting" entries include query strings. Leave `IncludeScopes` off: the hosting scope carries the raw path.

## Sensitive information

- Logs written by the application must not contain query strings, headers, cookies, request or response bodies, the raw path, the raw method, or product names and descriptions.
- Do not enable `EnableSensitiveDataLogging` or `EnableDetailedErrors` in production.
- Exceptions are logged in full server-side and can include database names and the OS account; this is a known, accepted risk, not something to redact ad hoc.
- Never commit credentials, `.trx` files or machine-specific paths. Secrets used in tests are obviously fake sentinel values.

## Database rules

- Tests may create, migrate and drop **only** their own temporary databases, `PruebaTecnicaInnova_Test_<GUID>`, through `Infrastructure/SqlServerTestEnvironment`.
- `ProductsSqlFailureTests` points at a nonexistent `PruebaTecnicaInnova_Fallo_<GUID>`. It must not create, migrate or drop anything, and it checks the effective connection before sending a request.
- Never run destructive operations against `PruebaTecnicaInnovaDb` or any other development database. Do not run `dotnet ef database update` or `drop`, or add new destructive operations, without the owner's authorization.

## Tests

- HTTP tests use `WebApplicationFactory<Program>` (enabled by `public partial class Program` in `Program.cs`), with an `https://localhost` base address because of HTTPS redirection. The default environment is Development, so a test that does not replace the repository or `DbContext` reaches the developer database.
- `Infrastructure/ErrorTestHost` hosts the API in Production by default with a given repository and log provider.
- `CapturingLoggerProvider` captures structured properties and scopes. Exclusion tests should assert on `AllText()`, or `TextWithoutScopes()` when the framework's hosting scope is expected to contain the value, and include a positive check that the log exists.
- The HTTP log is written after the response; use `RequestLog.Single`, which waits for it.
- `ArbitrarySegmentController` is loaded only by tests that add the test assembly as an application part.
- `SqlServerTestEnvironment` overrides the app's `DbContext` registration by adding a later one; removing `DbContextOptions<T>` alone does not remove the original configuration (`IDbContextOptionsConfiguration<T>`).

## Conventions

- Code comments, validation messages, log messages and API error strings are in Spanish.
- Work on a feature branch, not `master`. Do not commit, push or merge without the owner's authorization.
- Prefer what .NET 10 provides natively over new packages.
- `README.md` is outdated (it describes in-memory storage and a wrong test project name); trust the code. The root file `d` is a stray `git diff` dump, not part of the project.
