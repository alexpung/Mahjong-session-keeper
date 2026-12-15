using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MahjongSessionKeeper.App;
using MahjongSessionKeeper.App.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SessionState>();
builder.Services.AddSingleton<Detector>();

await builder.Build().RunAsync();
