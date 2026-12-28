using Velopack;

namespace Mica.Brightness;

internal static class Installer
{
    [STAThread]
    private static int Main()
    {
        // Install and uninstall hooks must exit before WPF and the single-instance check.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => StartupEntry.Disable())
            .Run();

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
