using System.Reflection;

namespace Kanakkupilla.Infrastructure.Services;

internal static class AppVersionReader
{
    public static string Get()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(AppVersionReader).Assembly;
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informationalVersion))
            return informationalVersion.Split('+', 2)[0];

        return assembly.GetName().Version?.ToString(3) ?? "unknown";
    }
}
