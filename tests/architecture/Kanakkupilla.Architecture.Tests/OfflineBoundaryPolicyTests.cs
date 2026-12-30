using System.Xml.Linq;

namespace Kanakkupilla.Architecture.Tests;

public sealed class OfflineBoundaryPolicyTests
{
    private const string OptionalProviderClient =
        "src/Kanakkupilla.Infrastructure/Services/ExchangeRates/ExchangeRateApiClient.cs";
    private const string OptionalGatewayClient =
        "src/Kanakkupilla.Infrastructure/Services/Gateway/GatewayCapabilitiesClient.cs";
    private static readonly string[] OptionalClientTokens =
        ["using System.Net;", "using System.Net.Http;", "HttpClient", "HttpMessageHandler"];

    private static readonly string[] ProhibitedSourceTokens =
    [
        "using System.Net;",
        "using System.Net.Http;",
        "using System.Net.Sockets;",
        "HttpClient",
        "HttpMessageHandler",
        "WebRequest",
        "TcpClient",
        "UdpClient",
        "NetworkStream",
        "Dns.GetHost",
    ];

    private static readonly string[] ProhibitedPackageFragments =
    [
        "AppCenter",
        "Firebase.Analytics",
        "Google.Analytics",
        "Grpc.Net.Client",
        "Microsoft.AspNetCore.SignalR.Client",
        "Refit",
        "RestSharp",
        "Sentry",
    ];

    [Fact]
    public void Android_host_has_only_the_network_permission_needed_by_optional_connections()
    {
        var manifest = RepositoryFiles.LoadXml(
            "src/Kanakkupilla.Platform.Android/Properties/AndroidManifest.xml");
        XNamespace android = "http://schemas.android.com/apk/res/android";

        var permissions = manifest
            .Descendants("uses-permission")
            .Select(element => (string?)element.Attribute(android + "name"))
            .Where(name => name is not null)
            .ToArray();

        Assert.Single(permissions, name => name == "android.permission.INTERNET");
        Assert.DoesNotContain("android.permission.ACCESS_NETWORK_STATE", permissions);
        Assert.DoesNotContain("android.permission.CHANGE_NETWORK_STATE", permissions);
    }

    [Fact]
    public void Production_network_client_api_is_confined_to_the_two_optional_adapters()
    {
        var violations = EnumerateProductionFiles("*.cs")
            .Select(path => new
            {
                Path = Path.GetRelativePath(RepositoryFiles.Root, path),
                Source = File.ReadAllText(path),
            })
            .SelectMany(file => ProhibitedSourceTokens
                .Where(token => file.Source.Contains(token, StringComparison.Ordinal))
                .Where(token => !IsPermittedClient(file.Path.Replace('\\', '/'), token))
                .Select(token => $"{file.Path}: {token}"))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void Production_projects_reference_no_remote_client_or_private_repository()
    {
        var projectFiles = EnumerateProductionFiles("*.csproj").ToArray();
        var packageViolations = projectFiles
            .SelectMany(path => XDocument.Load(path)
                .Descendants("PackageReference")
                .Select(reference => (string?)reference.Attribute("Include"))
                .Where(package => package is not null)
                .Select(package => new
                {
                    Path = Path.GetRelativePath(RepositoryFiles.Root, path),
                    Package = package!,
                }))
            .Where(item => ProhibitedPackageFragments.Any(fragment =>
                item.Package.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
            .Select(item => $"{item.Path}: {item.Package}")
            .ToArray();

        var projectReferenceViolations = projectFiles
            .SelectMany(path => XDocument.Load(path)
                .Descendants("ProjectReference")
                .Select(reference => (string?)reference.Attribute("Include"))
                .Where(reference => reference is not null)
                .Select(reference => new
                {
                    Path = Path.GetRelativePath(RepositoryFiles.Root, path),
                    Reference = reference!,
                }))
            .Where(item => item.Reference.Contains("Server", StringComparison.OrdinalIgnoreCase)
                || item.Reference.Contains("Website", StringComparison.OrdinalIgnoreCase))
            .Select(item => $"{item.Path}: {item.Reference}")
            .ToArray();

        Assert.Empty(packageViolations);
        Assert.Empty(projectReferenceViolations);
    }

    [Fact]
    public void Public_policy_documents_optional_connections_and_preserves_the_local_boundary()
    {
        var decision = RepositoryFiles.Read(
            "docs/architecture/decisions/0003-offline-product-boundary.md");
        var privacy = RepositoryFiles.Read("PRIVACY.md");
        var providerDecision = RepositoryFiles.Read(
            "docs/architecture/decisions/0038-optional-cached-exchange-rates.md");
        var gatewayDecision = RepositoryFiles.Read(
            "docs/architecture/decisions/0039-optional-gateway-capability-connections.md");

        Assert.Contains("0038", decision, StringComparison.Ordinal);
        Assert.Contains("0039", decision, StringComparison.Ordinal);
        Assert.Contains("disabled by default", providerDecision, StringComparison.Ordinal);
        Assert.Contains("no Kanakkupilla server", providerDecision, StringComparison.Ordinal);
        Assert.Contains("ExchangeRate-API", privacy, StringComparison.Ordinal);
        Assert.Contains("API key", privacy, StringComparison.Ordinal);
        Assert.Contains("analytics, advertising, remote crash reporting", privacy, StringComparison.Ordinal);
        Assert.Contains("Financial data is not transmitted", privacy, StringComparison.Ordinal);
        Assert.Contains("api/v1/capabilities", gatewayDecision, StringComparison.Ordinal);
        Assert.Contains("no reference to private", gatewayDecision, StringComparison.Ordinal);
        Assert.Contains("access token", privacy, StringComparison.Ordinal);
    }

    [Fact]
    public void Optional_gateway_has_fixed_discovery_route_and_normal_transport_protection()
    {
        var client = RepositoryFiles.Read(OptionalGatewayClient);
        Assert.Contains("api/v1/capabilities", client, StringComparison.Ordinal);
        Assert.Contains("AllowAutoRedirect = false", client, StringComparison.Ordinal);
        Assert.Contains("UseCookies = false", client, StringComparison.Ordinal);
        Assert.DoesNotContain("ILogger", client, StringComparison.Ordinal);
        Assert.DoesNotContain("ServerCertificateCustomValidationCallback", client, StringComparison.Ordinal);
        Assert.DoesNotContain("DangerousAcceptAnyServerCertificateValidator", client, StringComparison.Ordinal);
        Assert.DoesNotContain("ITransactionRepository", client, StringComparison.Ordinal);
        Assert.DoesNotContain("IAccountRepository", client, StringComparison.Ordinal);
    }

    private static bool IsPermittedClient(string path, string token)
        => (path == OptionalProviderClient || path == OptionalGatewayClient)
            && OptionalClientTokens.Contains(token, StringComparer.Ordinal);

    [Fact]
    public void Optional_provider_has_one_fixed_tls_endpoint_without_uri_logging_or_redirects()
    {
        var client = RepositoryFiles.Read(OptionalProviderClient);
        Assert.Contains("https://v6.exchangerate-api.com/v6/", client, StringComparison.Ordinal);
        Assert.Contains("/latest/INR", client, StringComparison.Ordinal);
        Assert.Contains("AllowAutoRedirect = false", client, StringComparison.Ordinal);
        Assert.Contains("UseCookies = false", client, StringComparison.Ordinal);
        Assert.DoesNotContain("http://", client, StringComparison.Ordinal);
        Assert.DoesNotContain("ILogger", client, StringComparison.Ordinal);
        Assert.DoesNotContain("ServerCertificateCustomValidationCallback", client, StringComparison.Ordinal);
        Assert.DoesNotContain("DangerousAcceptAnyServerCertificateValidator", client, StringComparison.Ordinal);
        Assert.DoesNotContain("ITransactionRepository", client, StringComparison.Ordinal);
        Assert.DoesNotContain("IAccountRepository", client, StringComparison.Ordinal);
    }

    private static IEnumerable<string> EnumerateProductionFiles(string pattern)
        => Directory.EnumerateFiles(
            RepositoryFiles.FullPath("src"),
            pattern,
            SearchOption.AllDirectories)
            .Where(path => !path
                .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(segment => segment is "bin" or "obj"));
}
