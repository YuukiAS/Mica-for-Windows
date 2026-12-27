using System.IO;
using System.Windows;

namespace Mica.Reader;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 0) { new ReaderWindow().Show(); return; }
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (e.Args is not ["--verify", var directory] || !Directory.Exists(directory))
        {
            Shutdown(2);
            return;
        }
        using var report = new StreamWriter(File.Open(Path.Combine(directory, "result.txt"), FileMode.CreateNew));
        try
        {
            var window = new ReaderWindow();
            string outcome = await window.VerifyAsync(directory);
            window.Close();
            report.WriteLine("PASS " + outcome);
            Shutdown(0);
        }
        catch (Exception error)
        {
            report.WriteLine($"FAIL {error.GetType().Name} {error.Message}\n{error.StackTrace}");
            Shutdown(1);
        }
    }
}
