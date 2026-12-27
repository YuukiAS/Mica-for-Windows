using System.IO;
using System.Windows;

namespace Mica.Transfer;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 0) { new TransferWindow().Show(); return; }
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (e.Args is not ["--verify", var directory] || !Directory.Exists(directory))
        {
            Shutdown(2);
            return;
        }
        using var report = new StreamWriter(File.Open(Path.Combine(directory, "result.txt"), FileMode.CreateNew));
        try
        {
            var window = new TransferWindow();
            string outcome = await window.VerifyAsync(directory);
            window.Close();
            report.WriteLine("PASS " + outcome);
            Shutdown(0);
        }
        catch (Exception error)
        {
            // No request details, file names or session keys in the report.
            report.WriteLine($"FAIL {error.GetType().Name} {(error is CheckFailed ? error.Message : "")}\n{error.StackTrace}");
            Shutdown(1);
        }
    }
}
