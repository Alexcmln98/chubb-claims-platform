using Claims.Api.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text.Json.Serialization;
using Claims.Api.Data;
using Claims.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Claims.Api.Messaging;

var builder = WebApplication.CreateBuilder(args);

// ---------- Register services (Dependency Injection)
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<ClaimsDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Claims")));

// ---------- Messaging: outbox -> bus -> consumers
var messaging = builder.Configuration.GetSection("Messaging").Get<MessagingOptions>() ?? new MessagingOptions();
builder.Services.AddSingleton(messaging);
if (messaging.UseKafka)
    builder.Services.AddSingleton<IEventPublisher, KafkaEventPublisher>();
else
    builder.Services.AddSingleton<IEventPublisher, InMemoryEventBus>();
builder.Services.AddScoped<NotificationProjector>();
builder.Services.AddHostedService<OutboxPublisher>();
builder.Services.AddHostedService<NotificationConsumer>();

builder.Services.AddControllers().AddJsonOptions(o =>
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));   // "Approved", not 3
// The OpenAPI generator reads THESE options - keep the contract in sync with real responses
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();

// ---------- Auth (JWT, role-based)
var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>()
          ?? throw new InvalidOperationException("Missing Jwt config");
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<TokenService>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;   // keep "sub", "role", "name" exactly as we wrote them
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer,
        ValidAudience = jwt.Audience,
        IssuerSigningKey = jwt.Key,
        RoleClaimType = "role",
        NameClaimType = "name",
        ClockSkew = TimeSpan.FromMinutes(1),
    };
});
builder.Services.AddAuthorization();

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
app.UseAuthentication();   // who are you?  (reads the token)
app.UseAuthorization();    // are you allowed? (checks [Authorize])
app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Run();

public partial class Program { }