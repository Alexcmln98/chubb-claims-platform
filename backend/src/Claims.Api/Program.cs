using System.Text.Json.Serialization;
using Claims.Api.Data;
using Claims.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ---------- Register services (Dependency Injection)
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<ClaimsDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Claims")));

builder.Services.AddControllers().AddJsonOptions(o =>
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));   // "Approved", not 3
// The OpenAPI generator reads THESE options - keep the contract in sync with real responses
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();

var app = builder.Build();

// ---------- Create + seed the database on startup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
    await db.Database.EnsureCreatedAsync();
    await SeedData.EnsureSeededAsync(db, app.Services.GetRequiredService<TimeProvider>());
}

// ---------- HTTP pipeline (order matters!)
app.UseExceptionHandler();                       // 1st: wraps everything after it
app.MapOpenApi();                                // /openapi/v1.json  = the API contract
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "Claims API v1"));   // /swagger = clickable UI
app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Run();

public partial class Program { }