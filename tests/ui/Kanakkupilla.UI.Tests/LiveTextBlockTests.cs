using Avalonia;
using Avalonia.Headless;

namespace Kanakkupilla.UI.Tests;

[CollectionDefinition("Live region visual tree", DisableParallelization = true)]
public sealed class LiveRegionVisualTreeCollection
{
}

// Compatibility factory for the existing product visual-tree tests.
// The reusable control regression belongs to Innvt.Framework.Avalonia.Tests.
public sealed class LiveTextBlockTests
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<Avalonia.Application>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
