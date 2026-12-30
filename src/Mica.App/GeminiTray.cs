using System.Windows;
using Mica.Brightness.Gemini;

namespace Mica.Brightness;

internal sealed class GeminiTray
{
    GeminiWindow? window;
    ReadingSession? session;
    bool reading;

#if MICA_SMOKE
    static Task<Capture?> Read() => Task.FromResult<Capture?>(new(
        new("smoke", "Sample", [new(1, false, "Question"), new(2, true, "Answer")]), null));
#else
    static Task<Capture?> Read()
    {
#if MICA_RC
        if (App.Verifying) return Task.FromResult<Capture?>(new(
            new("fixture", "示例会话", [new(1, false, "示例问题"), new(2, true, "示例回答")]), null));
#endif
        return Task.Run(NativeSelection.Current).WaitAsync(TimeSpan.FromSeconds(8));
    }
#endif

    internal async void Open()
    {
        if (reading || window?.Busy == true) return;
        reading = true;
        try
        {
            var capture = await Read();
            if (capture == null)
            {
                window?.Close();
                MessageBox.Show("无法核对原文", "导出当前会话", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            session ??= new(capture.Chat);
            session.Update(capture.Chat);
            if (capture.Selected != null) session.Add(capture.Selected);
            if (window == null)
            {
                window = new GeminiWindow(session, Read);
                window.Closed += (_, _) => { window = null; session = null; };
                App.ShowTrayWindow(window);
            }
            else
            {
                window.Home();
#if !MICA_SMOKE
                window.Activate();
#endif
            }
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("Gemini read: {0} ({1})", error.GetType().Name, error.HResult);
            window?.Close();
            MessageBox.Show("无法核对原文", "导出当前会话", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { reading = false; }
    }
}
