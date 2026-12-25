using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Triply.Application.Services;
using Triply.Application.Validation;
using Triply.Domain.Holidays;
using Triply.Infrastructure.Identity;
using Triply.Infrastructure.Persistence;
using Triply.Infrastructure.Services;

namespace Triply.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Nome da connection string do PostgreSQL ("ConnectionStrings:Triply").</summary>
    public const string ConnectionStringName = "Triply";

    /// <summary>
    /// Regista a base de dados (PostgreSQL), o ASP.NET Core Identity e os serviços da aplicação.
    /// A connection string vem da configuração. Nunca fica no código: em produção, use a
    /// variável de ambiente <c>ConnectionStrings__Triply</c> ou um cofre de segredos.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Falta a connection string '{ConnectionStringName}'. Em desenvolvimento, arranque o PostgreSQL com " +
                "'docker compose up -d' (ver README); em produção, defina ConnectionStrings__Triply.");

        services.AddDbContext<TriplyDbContext>(options => options.UseNpgsql(connectionString));

        services.AddIdentityCore<AppUser>(options =>
            {
                // Passwords: comprimento em vez de regras de composição (recomendação do NIST)
                options.Password.RequiredLength = AccountValidator.PasswordMinLength;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                options.User.RequireUniqueEmail = true;
                options.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyz0123456789._";

                // Contra adivinhar passwords: 5 tentativas erradas bloqueiam a conta 15 minutos
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

                // A confirmação de email fica ativa na entrega da autenticação (precisa de enviar emails)
                options.SignIn.RequireConfirmedEmail = false;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<TriplyDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders()
            .AddErrorDescriber<PortugueseIdentityErrorDescriber>();

        // Chaves dos cookies na base de dados (sobrevivem a reinícios e servem várias instâncias)
        services.AddDataProtection()
            .SetApplicationName("Triply")
            .PersistKeysToDbContext<TriplyDbContext>();

        services.AddHealthChecks().AddDbContextCheck<TriplyDbContext>("postgresql");

        services.AddSingleton<IHolidayProvider, PortugueseHolidayProvider>();
        services.AddScoped<ICalendarService, CalendarService>();
        services.AddScoped<IVacationPlanService, VacationPlanService>();
        services.AddScoped<IVisitedPlaceService, VisitedPlaceService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<TripAccess>();
        services.AddScoped<ITripSharingService, TripSharingService>();
        services.AddScoped<IFeedService, FeedService>();
        services.AddSingleton(TimeProvider.System);

        return services;
    }

    /// <summary>
    /// Aplica as migrations que faltam. A API só chama isto em desenvolvimento, ou quando
    /// <c>Database:MigrateOnStartup</c> é true. Em produção, o normal é aplicar as migrations no
    /// pipeline de deployment, com um backup feito antes (ver README).
    /// </summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TriplyDbContext>();
        await db.Database.MigrateAsync(ct);
    }
}
