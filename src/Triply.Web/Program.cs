using Triply.Web.Api;
using Triply.Web.Components;
using Triply.Web.Components.Legal;
using Yarp.ReverseProxy.Forwarder;

// Triply.Web: a Blazor Web App (Interactive Auto). Serve as páginas e reencaminha /api para o
// Triply.Api, por isso o browser só fala com este endereço (padrão BFF).
var builder = WebApplication.CreateBuilder(args);

var apiBaseUrl = new Uri(builder.Configuration["Api:BaseUrl"]
    ?? throw new InvalidOperationException("Falta 'Api:BaseUrl': o endereço interno do Triply.Api (ex.: http://localhost:5181/)."));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();

// Acesso à API em nome do utilizador (quando os componentes correm no servidor)
builder.Services.AddTriplyApi(apiBaseUrl);

// Quem tem a sessão iniciada: é a API que responde (ver ApiSessionAuthenticationHandler)
builder.Services.AddAuthentication(ApiSessionAuthenticationHandler.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, ApiSessionAuthenticationHandler>(
        ApiSessionAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

// Quem é o responsável por este servidor, para os termos e a política de privacidade
builder.Services.Configure<LegalOptions>(builder.Configuration.GetSection(LegalOptions.Section));

builder.Services.AddHttpForwarder();
builder.Services.AddHealthChecks();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/erro", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();

// /api/... vai para o Triply.Api, com os cookies e o X-Forwarded-For (o IP real do browser)
app.MapForwarder("/api/{**catch-all}", apiBaseUrl.ToString(), ForwarderRequestConfig.Empty);

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapLogout();
app.MapHealthChecks("/health");

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(Triply.Web.Client._Imports).Assembly);

app.Run();
