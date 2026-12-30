using Avalonia;
using Avalonia.Logging;

namespace Kanakkupilla.SyntheticUiPreview;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
        => AppBuilder.Configure<SyntheticPreviewApplication>()
            .UsePlatformDetect().WithInterFont().LogToTrace()
            .StartWithClassicDesktopLifetime(args);
}
