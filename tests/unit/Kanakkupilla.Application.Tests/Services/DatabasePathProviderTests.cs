using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Tests.Services;

public class DatabasePathProviderTests
{
    [Fact]
    public void GetDefaultDatabasePath_ReturnsNonEmptyString()
    {
        var path = DatabasePathProvider.GetDefaultDatabasePath();
        Assert.False(string.IsNullOrWhiteSpace(path));
    }

    [Fact]
    public void GetDefaultDatabasePath_EndsWithDbExtension()
    {
        var path = DatabasePathProvider.GetDefaultDatabasePath();
        Assert.EndsWith(".db", path);
    }

    [Fact]
    public void GetDefaultDatabasePath_ContainsAppFolderName()
    {
        var path = DatabasePathProvider.GetDefaultDatabasePath();
        Assert.Contains("Kanakkupilla", path);
    }

    [Fact]
    public void CapturedParent_SelectsOriginalSuffixWithoutCreatingDirectories()
    {
        var parent = Path.Combine(Path.GetTempPath(), "Kanakkupilla-captured-parent-" + Guid.NewGuid().ToString("N"));
        Assert.False(Directory.Exists(parent));

        var path = DatabasePathProvider.GetDatabasePathFromCapturedParent(parent);

        Assert.Equal(Path.Combine(parent, "Kanakkupilla", "kanakkupilla.db"), path);
        Assert.False(Directory.Exists(parent));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("files")]
    [InlineData("Kanakkupilla/files")]
    public void CapturedParent_RejectsMissingOrRelativeRoot(string? parent)
    {
        Assert.Throws<ArgumentException>(() => DatabasePathProvider.GetDatabasePathFromCapturedParent(parent));
    }

    [Theory]
    [InlineData("files")]
    [InlineData("Documents")]
    public void CapturedParent_PreservesOriginalMobileLocation(string child)
    {
        var parent = Path.Combine(Path.GetTempPath(), "original-mobile-container", child);

        Assert.Equal(Path.Combine(parent, "Kanakkupilla", "kanakkupilla.db"),
            DatabasePathProvider.GetDatabasePathFromCapturedParent(parent));
    }

    [Fact]
    public void GetDefaultDatabasePath_IsConsistentAcrossCalls()
    {
        var path1 = DatabasePathProvider.GetDefaultDatabasePath();
        var path2 = DatabasePathProvider.GetDefaultDatabasePath();
        Assert.Equal(path1, path2);
    }
}

