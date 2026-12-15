using MahjongSessionKeeper.Api.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace MahjongSessionKeeper.Api.Tests;

/// <summary>Accepts credentials of the form "google:email:name" instead of real Google tokens.</summary>
public sealed class FakeGoogle : IGoogleTokenValidator
{
    public Task<GoogleUser?> ValidateAsync(string credential, CancellationToken cancellationToken)
    {
        var parts = credential.Split(':');
        return Task.FromResult(parts is ["google", var email, var name] ? new GoogleUser("sub-" + email, email, name) : null);
    }
}

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "msk-api-tests", Guid.NewGuid().ToString("N"));

    public string AllowedEmails { get; set; } = "ann@example.com, Ben@Example.com";

    /// <summary>More configuration, e.g. a Cosmos DB connection.</summary>
    public IReadOnlyDictionary<string, string?> ExtraSettings { get; init; } = new Dictionary<string, string?>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Auth:AllowedEmails", AllowedEmails);
        builder.UseSetting("Auth:GoogleClientId", "test-client");
        builder.UseSetting("Storage:Directory", DataDirectory);
        builder.UseSetting("Cors:AllowedOrigins", "https://alexpung.github.io");
        foreach (var (key, value) in ExtraSettings) builder.UseSetting(key, value);
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IGoogleTokenValidator, FakeGoogle>();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(DataDirectory, recursive: true); } catch (IOException) { }
    }
}
