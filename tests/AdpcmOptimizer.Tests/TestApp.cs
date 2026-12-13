using AdpcmOptimizer.App;
using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(AdpcmOptimizer.Tests.TestApp))]

namespace AdpcmOptimizer.Tests;

/// <summary>The real app and its theme on Avalonia's headless platform, drawn with Skia so frames
/// can be captured.</summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App.App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
