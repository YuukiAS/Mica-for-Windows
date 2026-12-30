using Velopack;

namespace Mica.Brightness;

internal static class Installer
{
    [STAThread]
    private static int Main()
    {
        // Install and uninstall hooks must exit before WPF and the single-instance check.
        Configure(StartupEntry.Disable).Run();

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    // Updates replace files under current, so the existing Run command stays valid.
    internal static VelopackApp Configure(Action disableStartup) =>
        VelopackApp.Build().OnBeforeUninstallFastCallback(_ => disableStartup());
}
