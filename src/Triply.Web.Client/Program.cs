using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Triply.Web.Client.Services;

// Arranque no browser (WebAssembly). Os pedidos a /api vão para o Triply.Web, que os reencaminha
// para a API; o cookie de sessão (HttpOnly) vai automaticamente, sem tokens em JavaScript.
var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<ICalendarApi, CalendarApi>();

await builder.Build().RunAsync();
