using System.Globalization;
using System.Reflection;

namespace MahjongSessionKeeper.App.Services;

/// <summary>The version and build time written into the app by its project file.</summary>
public static class AppVersion
{
    private static readonly Assembly App = typeof(AppVersion).Assembly;

    /// <summary>Such as 1.2.0, without the commit the SDK adds after a plus sign.</summary>
    public static string Number { get; } =
        App.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    public static DateTimeOffset BuiltAt { get; } = DateTimeOffset.Parse(
        App.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "BuildDate").Value!,
        CultureInfo.InvariantCulture);
}
