namespace Kanakkupilla.Architecture.Tests;

public sealed class CommunityHealthPolicyTests
{
    [Fact]
    public void Governance_maintainers_and_code_ownership_are_explicit()
    {
        var governance = RepositoryFiles.Read("GOVERNANCE.md");
        var maintainers = RepositoryFiles.Read("MAINTAINERS.md");
        var codeOwners = RepositoryFiles.Read(".github/CODEOWNERS");

        Assert.Contains("## Decision Making", governance, StringComparison.Ordinal);
        Assert.Contains("## Inactivity And Succession", governance, StringComparison.Ordinal);
        Assert.Contains("## Active Maintainers", maintainers, StringComparison.Ordinal);
        Assert.Contains("@jirankurian", maintainers, StringComparison.Ordinal);
        Assert.Contains("* @jirankurian", codeOwners, StringComparison.Ordinal);
        Assert.DoesNotContain("@jirankurian-A0018-CYB", maintainers, StringComparison.Ordinal);
        Assert.DoesNotContain("@jirankurian-A0018-CYB", codeOwners, StringComparison.Ordinal);
        Assert.Contains("/docs/security/", codeOwners, StringComparison.Ordinal);
        Assert.Contains("/scripts/release/", codeOwners, StringComparison.Ordinal);

        var gitIgnore = RepositoryFiles.Read(".gitignore");
        Assert.Contains("*.keystore", gitIgnore, StringComparison.Ordinal);
        Assert.Contains("*.jks", gitIgnore, StringComparison.Ordinal);
        Assert.Contains("*.p12", gitIgnore, StringComparison.Ordinal);
    }

    [Fact]
    public void Required_architecture_decisions_and_release_evidence_template_are_published()
    {
        string[] decisions =
        [
            "docs/architecture/decisions/0001-native-secure-storage.md",
            "docs/architecture/decisions/0002-shared-navigation-and-system-back.md",
            "docs/architecture/decisions/0003-offline-product-boundary.md",
            "docs/architecture/decisions/0004-portable-encrypted-backup.md",
            "docs/architecture/decisions/0005-supported-platform-baselines.md",
            "docs/architecture/decisions/0006-date-time-semantics.md",
            "docs/architecture/decisions/0007-financial-decision-support-boundary.md",
            "docs/architecture/decisions/0008-cash-flow-suggestion-mode.md",
            "docs/architecture/decisions/0009-recorded-data-snapshot-index.md",
            "docs/architecture/decisions/0029-deterministic-local-statement-review.md",
        ];

        Assert.All(decisions, decision => Assert.True(File.Exists(RepositoryFiles.FullPath(decision))));

        var scope = RepositoryFiles.Read("docs/product/offline-v1-scope.md");
        var evidence = RepositoryFiles.Read("docs/releases/evidence-template.md");
        var auditPolicy = RepositoryFiles.Read("docs/audits/README.md");

        Assert.Contains("Status: Candidate scope, not release approval", scope, StringComparison.Ordinal);
        Assert.Contains("## Sign-Off", evidence, StringComparison.Ordinal);
        Assert.Contains("immutable snapshot", auditPolicy, StringComparison.Ordinal);
    }

    [Fact]
    public void Public_working_tree_contains_no_signing_key_material()
    {
        string[] prohibitedExtensions =
        [
            ".jks",
            ".keystore",
            ".p12",
            ".pfx",
            ".mobileprovision",
            ".key",
        ];

        var prohibitedFiles = Directory
            .EnumerateFiles(RepositoryFiles.Root, "*", SearchOption.AllDirectories)
            .Where(path => !IsGeneratedOrPrivateGitPath(path))
            .Where(path => prohibitedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Select(path => Path.GetRelativePath(RepositoryFiles.Root, path))
            .ToArray();

        Assert.Empty(prohibitedFiles);
    }

    [Fact]
    public void Issue_forms_cover_product_platform_accessibility_docs_and_private_security_routing()
    {
        string[] forms =
        [
            "bug_report.yml",
            "feature_request.yml",
            "platform_issue.yml",
            "accessibility.yml",
            "documentation.yml",
            "config.yml",
        ];

        Assert.All(
            forms,
            form => Assert.True(
                File.Exists(RepositoryFiles.FullPath(Path.Combine(".github", "ISSUE_TEMPLATE", form))),
                $"Missing issue form: {form}"));

        var issueConfig = RepositoryFiles.Read(".github/ISSUE_TEMPLATE/config.yml");
        Assert.Contains("security/advisories/new", issueConfig, StringComparison.Ordinal);
        Assert.Contains("blank_issues_enabled: false", issueConfig, StringComparison.Ordinal);
    }

    [Fact]
    public void Pull_request_template_covers_release_and_public_repository_risks()
    {
        var template = RepositoryFiles.Read(".github/pull_request_template.md");
        var contributing = RepositoryFiles.Read("CONTRIBUTING.md");

        string[] requiredChecks =
        [
            "scripts/quality/check.sh",
            "Accessibility",
            "Localization",
            "Privacy",
            "Database/schema",
            "compact and expanded UI",
            "No signing keys",
        ];

        Assert.All(
            requiredChecks,
            check => Assert.Contains(check, template, StringComparison.Ordinal));
        Assert.Contains("Developer Certificate of Origin 1.1", contributing, StringComparison.Ordinal);
        Assert.Contains("git commit --signoff", contributing, StringComparison.Ordinal);
    }

    private static bool IsGeneratedOrPrivateGitPath(string path)
    {
        var relative = Path.GetRelativePath(RepositoryFiles.Root, path);
        var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return segments[0] is ".git" or ".dotnet" or "artifacts"
            || segments.Any(segment => segment is "bin" or "obj");
    }
}
