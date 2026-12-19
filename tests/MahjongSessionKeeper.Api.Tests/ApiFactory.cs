using MahjongSessionKeeper.Api.Sessions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace MahjongSessionKeeper.Api.Tests;

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "msk-api-tests", Guid.NewGuid().ToString("N"));

    /// <summary>More configuration, e.g. a Cosmos DB connection or tighter limits.</summary>
    public IReadOnlyDictionary<string, string?> ExtraSettings { get; init; } = new Dictionary<string, string?>();

    /// <summary>Services to swap in, e.g. a stand-in for Cloudflare Turnstile.</summary>
    public Action<IServiceCollection>? TestServices { get; init; }

    /// <summary>A client that sends a keeper key (a new one unless given), as the scorekeeper's phone does.</summary>
    public HttpClient Keeper(string? key = null)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(KeeperKeys.Header, key ?? KeeperKeys.New());
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Storage:Directory", DataDirectory);
        builder.UseSetting("Cors:AllowedOrigins", "https://alexpung.github.io");
        foreach (var (key, value) in ExtraSettings) builder.UseSetting(key, value);
        if (TestServices is not null) builder.ConfigureTestServices(TestServices);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(DataDirectory, recursive: true); } catch (IOException) { }
    }
}
