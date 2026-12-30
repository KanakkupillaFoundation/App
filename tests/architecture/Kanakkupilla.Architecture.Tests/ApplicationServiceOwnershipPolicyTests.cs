using System.Text.RegularExpressions;

namespace Kanakkupilla.Architecture.Tests;

public sealed class ApplicationServiceOwnershipPolicyTests
{
    private static readonly Regex PublicServiceDeclaration = new(
        @"^public\s+(?:(?:sealed|static|partial)\s+)*class\s+(?<name>[A-Za-z0-9_]+Service)\b",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    [Fact]
    public void Application_service_files_own_at_most_one_matching_public_service()
    {
        var serviceDirectory = RepositoryFiles.FullPath(
            "src/Kanakkupilla.Application/Services");
        var files = Directory.GetFiles(serviceDirectory, "*.cs", SearchOption.TopDirectoryOnly);

        foreach (var file in files)
        {
            var declarations = PublicServiceDeclaration
                .Matches(File.ReadAllText(file))
                .Select(match => match.Groups["name"].Value)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            Assert.True(
                declarations.Length <= 1,
                $"{Path.GetFileName(file)} declares multiple public services: {string.Join(", ", declarations)}.");

            if (declarations.Length == 1)
            {
                Assert.Equal(
                    declarations[0] + ".cs",
                    Path.GetFileName(file));
            }
        }

        Assert.True(
            File.Exists(RepositoryFiles.FullPath(
                "docs/architecture/application-service-ownership.md")));
    }
}
