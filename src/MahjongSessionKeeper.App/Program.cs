using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MahjongSessionKeeper.App;
using MahjongSessionKeeper.App.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

var api = builder.Configuration.GetSection("Api").Get<ApiOptions>() ?? new ApiOptions();
builder.Services.AddSingleton(api);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SessionState>();
builder.Services.AddSingleton<Detector>();
builder.Services.AddSingleton<Account>();
builder.Services.AddSingleton<ApiClient>();
builder.Services.AddSingleton<SessionSync>();
builder.Services.AddSingleton<Lang>();

var host = builder.Build();
host.Services.GetRequiredService<SessionSync>(); // starts saving sessions once signed in
await host.Services.GetRequiredService<Lang>().InitializeAsync();
await host.Services.GetRequiredService<Account>().InitializeAsync();
await host.RunAsync();
