using Triply.Api.Endpoints;
using Triply.Api.Identity;
using Triply.Infrastructure;

// Triply.Api: a API REST. Corre como servidor próprio, numa rede privada. O browser chega cá
// através do Triply.Web, que reencaminha /api para aqui.
var builder = WebApplication.CreateBuilder(args);

// Base de dados (PostgreSQL), ASP.NET Core Identity e serviços da aplicação
builder.Services.AddInfrastructure(builder.Configuration);

// Sessão (cookie do Identity), limite de tentativas e autorização
builder.Services.AddTriplyAuthentication(builder.Configuration, builder.Environment);

// Erros: todas as exceções viram ProblemDetails (RFC 9457), sem detalhes internos em produção
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();

// Migrations: automáticas em desenvolvimento. Em produção só com Database:MigrateOnStartup=true;
// o normal é aplicá-las no deployment, depois de um backup (ver README).
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
    await app.Services.MigrateDatabaseAsync();

app.UseForwardedHeaders();
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    // Em desenvolvimento, um pedido mal formado (JSON inválido) é uma exceção: responde 400, como em produção
    StatusCodeSelector = ex => ex is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError,
});
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
    app.MapOpenApi(); // documento OpenAPI em /openapi/v1.json (só em desenvolvimento)

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

// Estado da API e da base de dados (para o Docker e a monitorização)
app.MapHealthChecks("/health").AllowAnonymous();

// API REST em /api/...: só com sessão, exceto /api/auth
var api = app.MapGroup("/api").RequireAuthorization();
api.MapAuthEndpoints();
api.MapAccountEndpoints();
api.MapEventEndpoints();
api.MapTripEndpoints();
api.MapPlanEndpoints();
api.MapExpenseEndpoints();
api.MapExchangeRateEndpoints();
api.MapCalendarEndpoints();
api.MapSettingsEndpoints();
api.MapVisitedPlaceEndpoints();
api.MapSharingEndpoints();
api.MapFeedEndpoints();
api.MapPostEndpoints();
api.MapProfileEndpoints();
api.MapFollowEndpoints();
api.MapFileEndpoints();

app.Run();

/// <summary>Visível para os testes de integração (WebApplicationFactory).</summary>
public partial class Program;
