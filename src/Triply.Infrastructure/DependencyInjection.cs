using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Triply.Application.Services;
using Triply.Application.Validation;
using Triply.Domain.Holidays;
using Triply.Infrastructure.Email;
using Triply.Infrastructure.ExchangeRates;
using Triply.Infrastructure.Identity;
using Triply.Infrastructure.Persistence;
using Triply.Infrastructure.Services;
using Triply.Infrastructure.Storage;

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

                // Sem confirmar o email dá para entrar e planear, mas não para publicar nem comentar
                // (ver TripAccess.CanPublishAsync)
                options.SignIn.RequireConfirmedEmail = false;

                options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.ProviderName;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<TriplyDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders()
            .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.ProviderName)
            .AddErrorDescriber<PortugueseIdentityErrorDescriber>();

        // Chaves dos cookies na base de dados (sobrevivem a reinícios e servem várias instâncias)
        services.AddDataProtection()
            .SetApplicationName("Triply")
            .PersistKeysToDbContext<TriplyDbContext>();

        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.Section))
            .Validate(o => o.IsValid, "Com 'Email:Host' definido, são precisos também 'Email:FromAddress' e 'Email:PublicUrl' (ver README).")
            .ValidateOnStart();
        services.AddMemoryCache();
        services.AddSingleton<EmailQueue>();
        services.AddHostedService<EmailWorker>();
        services.AddTransient<IEmailSender, SmtpEmailSender>();
        services.AddScoped<AccountEmailService>();
        services.AddScoped<IAccountEmailService>(sp => sp.GetRequiredService<AccountEmailService>());

        // Ficheiros enviados: por agora, numa pasta do servidor. Um provider externo (R2, S3, Azure)
        // só precisa de implementar IFileStorageService e ser registado aqui.
        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.Section))
            .Validate(o => !string.IsNullOrWhiteSpace(o.LocalPath), "Falta 'Storage:LocalPath': a pasta dos ficheiros enviados.")
            .ValidateOnStart();
        services.AddSingleton<LocalFileStorage>();
        services.AddSingleton<IFileStorageService>(sp => sp.GetRequiredService<LocalFileStorage>());

        // Taxas de câmbio (Frankfurter). Se falhar, a taxa escreve-se à mão.
        services.AddOptions<ExchangeRateOptions>()
            .Bind(configuration.GetSection(ExchangeRateOptions.Section))
            .Validate(o => o.IsValid, "'ExchangeRates:BaseUrl' tem de ser um endereço http(s), ou vazio para desligar as taxas automáticas.")
            .ValidateOnStart();
        services.AddHttpClient(FrankfurterRates.ClientName, (sp, client) =>
        {
            client.BaseAddress = new Uri(sp.GetRequiredService<IOptions<ExchangeRateOptions>>().Value.BaseUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddSingleton<IExchangeRates, FrankfurterRates>();

        services.AddHealthChecks().AddDbContextCheck<TriplyDbContext>("postgresql");

        services.AddSingleton<IHolidayProvider, PortugueseHolidayProvider>();
        services.AddScoped<ICalendarService, CalendarService>();
        services.AddScoped<ITripService, TripService>();
        services.AddScoped<ITripExpenseService, TripExpenseService>();
        services.AddScoped<IVacationPlanService, VacationPlanService>();
        services.AddScoped<IVisitedPlaceService, VisitedPlaceService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<TripAccess>();
        services.AddScoped<ITripSharingService, TripSharingService>();
        services.AddScoped<PostService>();
        services.AddScoped<IPostService>(sp => sp.GetRequiredService<PostService>());
        services.AddHostedService<DraftPhotoCleaner>();
        services.AddScoped<IFeedService, FeedService>();
        services.AddScoped<IFollowService, FollowService>();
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
