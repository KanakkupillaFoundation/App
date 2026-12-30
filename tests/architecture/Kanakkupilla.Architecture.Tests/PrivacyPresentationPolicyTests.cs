namespace Kanakkupilla.Architecture.Tests;

public sealed class PrivacyPresentationPolicyTests
{
    [Fact]
    public void Amount_hiding_is_shared_accessible_and_financially_non_mutating()
    {
        var control = RepositoryFiles.Read("src/Kanakkupilla.UI/Controls/SensitiveTextBlock.cs");
        var mainView = RepositoryFiles.Read("src/Kanakkupilla.UI/Views/MainView.axaml");
        var preference = RepositoryFiles.Read(
            "src/Kanakkupilla.Application/Services/PrivacyPresentationPreferenceService.cs");
        var decision = RepositoryFiles.Read(
            "docs/architecture/decisions/0023-local-privacy-presentation.md");

        Assert.Contains("AutomationProperties.NameProperty", control, StringComparison.Ordinal);
        Assert.Contains("PrivacyPresentation.GetAreAmountsHidden", control, StringComparison.Ordinal);
        Assert.Contains(
            "PrivacyPresentation.AreAmountsHidden=\"{Binding PrivacyPresentation.AreAmountsHidden}\"",
            mainView,
            StringComparison.Ordinal);
        Assert.DoesNotContain("ITransactionRepository", preference, StringComparison.Ordinal);
        Assert.DoesNotContain("IAccountRepository", preference, StringComparison.Ordinal);
        Assert.Contains("Screen readers", decision, StringComparison.Ordinal);
        Assert.Contains("never changes ledger data", decision, StringComparison.Ordinal);
        Assert.Contains("amount fields stay visible", decision, StringComparison.Ordinal);
    }

    [Fact]
    public void Financial_charts_suppress_shape_and_accessibility_value_in_hide_amount_mode()
    {
        var chart = RepositoryFiles.Read("src/Kanakkupilla.UI/Controls/BalanceTrendChart.cs");

        Assert.Contains(
            "PrivacyPresentation.GetAreAmountsHidden(this)",
            chart,
            StringComparison.Ordinal);
        Assert.Contains("return;", chart, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.NameProperty", chart, StringComparison.Ordinal);
        Assert.Contains("Amount hidden", chart, StringComparison.Ordinal);
    }

    [Fact]
    public void Privacy_presentation_does_not_fork_into_platform_hosts()
    {
        foreach (var platformDirectory in new[]
                 {
                     "src/Kanakkupilla.Platform.Android",
                     "src/Kanakkupilla.Platform.Apple",
                     "src/Kanakkupilla.Platform.Desktop",
                     "src/Kanakkupilla.Platform.iOS",
                 })
        {
            var source = Directory
                .EnumerateFiles(RepositoryFiles.FullPath(platformDirectory), "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                .Select(File.ReadAllText);

            Assert.DoesNotContain(
                source,
                text => text.Contains("AreAmountsHidden", StringComparison.Ordinal));
        }
    }
}
