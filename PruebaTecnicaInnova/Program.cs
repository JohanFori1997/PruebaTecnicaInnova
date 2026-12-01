using PruebaTecnicaInnova.Repositories;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.EntityFrameworkCore;
using PruebaTecnicaInnova.Data;
using PruebaTecnicaInnova.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();

// Manejo global de excepciones con respuestas ProblemDetails
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// Registro de solicitudes con una lista cerrada de campos: sin ruta real,
// query string, cabeceras, cookies ni cuerpos. El interceptor añade el método
// normalizado, la plantilla de ruta y el TraceId
builder.Services.AddHttpLogging(options =>
{
    options.LoggingFields =
        HttpLoggingFields.ResponseStatusCode |
        HttpLoggingFields.Duration;
    options.CombineLogs = true;
});
builder.Services.AddHttpLoggingInterceptor<RouteTemplateLoggingInterceptor>();

// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Inyeccion de dependencias para el repositorio en memoria
builder.Services.AddScoped<IProductRepository, EfProductRepository>();



builder.Services.AddDbContext<ProductsDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("ProductsDb")
    )
);

var app = builder.Build();

// Configure the HTTP request pipeline.
// Antes del manejador de excepciones, para observar el estado final
app.UseHttpLogging();

// Captura las excepciones del resto del pipeline
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.Run();
public partial class Program { }