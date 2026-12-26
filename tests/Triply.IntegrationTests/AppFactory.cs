using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Triply.Application;
using Triply.Application.Services;
using Triply.Infrastructure.ExchangeRates;
using Triply.Infrastructure.Persistence;

namespace Triply.IntegrationTests;

/// <summary>
/// Arranca a API real contra um PostgreSQL real. O contentor (Testcontainers) é partilhado por
/// todos os testes, e cada <see cref="AppFactory"/> tem a sua própria base de dados, criada pelas
/// migrations. Os testes ficam isolados uns dos outros.
/// Use <see cref="SignedInAsync"/> para ter um "browser" com sessão iniciada.
/// </summary>
/// <remarks>Precisa do Docker a correr.</remarks>
public sealed class AppFactory : WebApplicationFactory<Program>
{
    private static readonly SemaphoreSlim StartLock = new(1, 1);
    private static PostgreSqlContainer? _container;

    private readonly string _environment;
    private readonly Dictionary<string, string?> _settings;
    private string? _connection;
    private readonly string _database = $"triply_test_{Guid.NewGuid():N}";

    /// <summary>Os emails que a API enviou.</summary>
    public FakeMailbox Mailbox { get; } = new();

    /// <summary>O serviço de taxas de câmbio.</summary>
    public FakeRates Rates { get; } = new();

    /// <summary>A pasta dos ficheiros enviados: uma por <see cref="AppFactory"/>, apagada no fim.</summary>
    public string StoragePath { get; } = Path.Combine(Path.GetTempPath(), $"triply-test-{Guid.NewGuid():N}");

    public const string Password = "password-one-1";

    public AppFactory(string environment = "Development", Dictionary<string, string?>? settings = null)
    {
        _environment = environment;
        _settings = new()
        {
            // Nos testes, mudar a password termina as outras sessões logo no pedido seguinte
            ["Auth:SessionCheckInterval"] = "00:00:00",
            ["Database:MigrateOnStartup"] = "true",
            ["Storage:LocalPath"] = StoragePath,
        };
        foreach (var (key, value) in settings ?? [])
            _settings[key] = value;
    }

    /// <summary>Um "browser": guarda o cookie de sessão e não segue redirecionamentos.</summary>
    public HttpClient Browser() =>
        CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    /// <summary>
    /// Cria uma conta e devolve um "browser" com sessão iniciada nela. Por omissão o email fica
    /// confirmado, para o teste poder publicar e comentar.
    /// </summary>
    public async Task<HttpClient> SignedInAsync(string email = "ana@example.com", string name = "Ana", string? username = null, bool confirmed = true)
    {
        var client = Browser();
        var response = await client.PostAsJsonAsync("api/auth/register",
            new RegisterRequest(name, email, Password, username, _settings.GetValueOrDefault("Auth:InviteCode")));
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Não foi possível criar a conta {email}: {await response.Content.ReadAsStringAsync()}");
        if (confirmed)
            await WithDbAsync(db => db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true)));
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var server = EnsureContainerAsync().GetAwaiter().GetResult();
        _connection = new NpgsqlConnectionStringBuilder(server) { Database = _database }.ConnectionString;

        builder.UseEnvironment(_environment);
        builder.UseSetting("ConnectionStrings:Triply", _connection);
        foreach (var (key, value) in _settings)
            builder.UseSetting(key, value);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEmailSender>(Mailbox);
            services.AddHttpClient(FrankfurterRates.ClientName).ConfigurePrimaryHttpMessageHandler(() => Rates);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();

        // Cada base de dados tem o seu conjunto de ligações, que ficava aberto até ao fim da
        // execução e esgotava as do PostgreSQL
        if (_connection is not null)
        {
            await using var connection = new NpgsqlConnection(_connection);
            NpgsqlConnection.ClearPool(connection);
        }

        if (Directory.Exists(StoragePath))
            Directory.Delete(StoragePath, recursive: true);
    }

    /// <summary>Acesso direto à base de dados, para verificar o que ficou guardado.</summary>
    public async Task<T> WithDbAsync<T>(Func<TriplyDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TriplyDbContext>());
    }

    private static async Task<string> EnsureContainerAsync()
    {
        await StartLock.WaitAsync();
        try
        {
            if (_container is null)
            {
                var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
                await container.StartAsync();
                _container = container; // o Testcontainers apaga-o quando os testes terminam
            }

            return _container.GetConnectionString();
        }
        finally
        {
            StartLock.Release();
        }
    }
}
