using System.IO;
using System.Windows;

namespace Mica.Displays;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 0)
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = new PreviewWindow { MaxHeight = SystemParameters.WorkArea.Height };
            MainWindow.Show();
            return;
        }
        if (e.Args is not ["--verify", var output] || !Directory.Exists(output))
        {
            Shutdown(2);
            return;
        }

        int result = 0;
        using (var outcome = new StreamWriter(File.Open(Path.Combine(output, "result.txt"), FileMode.CreateNew)))
        {
            try
            {
                var window = new PreviewWindow();
                int checks = await window.VerifyAsync(output);
                window.Close();
                outcome.WriteLine($"PASS | {checks} native WPF states | in-memory sample displays only");
            }
            catch (Exception error)
            {
                outcome.WriteLine(error);
                result = 1;
            }
        }
        Shutdown(result);
    }
}
