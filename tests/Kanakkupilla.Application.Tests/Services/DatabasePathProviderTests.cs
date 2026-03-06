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
    public void GetDefaultDatabasePath_DirectoryExists()
    {
        var path = DatabasePathProvider.GetDefaultDatabasePath();
        var dir = Path.GetDirectoryName(path)!;
        Assert.True(Directory.Exists(dir));
    }

    [Fact]
    public void GetDefaultDatabasePath_IsConsistentAcrossCalls()
    {
        var path1 = DatabasePathProvider.GetDefaultDatabasePath();
        var path2 = DatabasePathProvider.GetDefaultDatabasePath();
        Assert.Equal(path1, path2);
    }
}

