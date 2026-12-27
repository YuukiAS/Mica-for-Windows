using System.IO;
using System.Windows;

namespace Mica.Headset;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 0)
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = new SimulatorWindow();
            MainWindow.Show();
            return;
        }

        if (e.Args is not ["--verify", var output] || !Directory.Exists(output))
        {
            Shutdown(2);
            return;
        }

        int result = 0;
        using (var report = new StreamWriter(File.Open(Path.Combine(output, "result.txt"), FileMode.CreateNew)))
        {
            try
            {
                var window = new SimulatorWindow();
                int checks = await window.VerifyAsync(output);
                window.Close();
                report.WriteLine($"PASS | {checks} WPF states | simulated devices and time");
            }
            catch (Exception error)
            {
                report.WriteLine(error);
                result = 1;
            }
        }
        Shutdown(result);
    }
}
