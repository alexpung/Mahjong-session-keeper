using Microsoft.AspNetCore.Components;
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
builder.Services.AddSingleton<GameStore>();
builder.Services.AddSingleton<PhotoStore>();
builder.Services.AddSingleton<Detector>();
builder.Services.AddSingleton<Account>();
builder.Services.AddSingleton<ApiClient>();
builder.Services.AddSingleton<Live>();
builder.Services.AddSingleton<SessionSync>();
builder.Services.AddSingleton<VoiceCalls>();
builder.Services.AddSingleton<TableCalls>();
builder.Services.AddSingleton<Lang>();
builder.Services.AddSingleton<PointView>();
builder.Services.AddSingleton<KeeperSeat>();
builder.Services.AddSingleton<TournamentCodes>();

var host = builder.Build();
host.Services.GetRequiredService<SessionSync>(); // saves every change to the cloud under this phone's key
host.Services.GetRequiredService<TableCalls>(); // riichi declared from players' phones
var nav = host.Services.GetRequiredService<NavigationManager>();
await host.Services.GetRequiredService<Lang>().InitializeAsync(nav.ToBaseRelativePath(nav.Uri));
await host.Services.GetRequiredService<GameStore>().InitializeAsync();
await host.Services.GetRequiredService<Account>().InitializeAsync();
_ = host.Services.GetRequiredService<PhotoStore>().PruneAsync();
await host.RunAsync();
