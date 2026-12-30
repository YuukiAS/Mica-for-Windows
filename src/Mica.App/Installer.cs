using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text.Json;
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
    internal static VelopackApp Configure(Action disableStartup, Action<string>? warn = null) =>
        VelopackApp.Build().OnBeforeUninstallFastCallback(_ =>
        {
            try
            {
                disableStartup();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                SecurityException or ArgumentException or InvalidCastException)
            {
                // The Run value may be inaccessible or malformed. Never retry by deleting
                // the whole key, and never log its command line or the user's path.
                try
                {
                    var message = JsonSerializer.Serialize(new
                    {
                        Event = "StartupCleanupFailed",
                        AppId = AppIdentity.Id,
                        Operation = "Uninstall",
                        Error = error.GetType().Name,
                        error.HResult
                    });
                    if (warn is null) Trace.TraceWarning(message);
                    else warn(message);
                }
                catch (Exception)
                {
                    // A broken trace listener must not abort the fast uninstall hook.
                }
            }
        });
}
