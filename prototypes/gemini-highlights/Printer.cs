using System.IO;
using Microsoft.Web.WebView2.Core;

namespace Mica.Reader;

internal static class Printer
{
    static readonly string Profile = Path.Combine(Path.GetTempPath(), "Mica.Reader", Guid.NewGuid().ToString("N"));

    // Non-visible controller. Only the self-contained, encoded fixture is loaded.
    internal static async Task<byte[]> PrintAsync(nint parent, PrintPlan plan, double width = 8.27,
        double height = 11.69)
    {
        var options = new CoreWebView2EnvironmentOptions("--disable-background-networking --disable-sync --disable-extensions");
        var environment = await CoreWebView2Environment.CreateAsync(null, Profile, options);
        var settings = environment.CreateCoreWebView2ControllerOptions();
        settings.IsInPrivateModeEnabled = true;
        var controller = await environment.CreateCoreWebView2ControllerAsync(parent, settings);
        try
        {
            controller.IsVisible = false;
            var view = controller.CoreWebView2;
            view.Settings.IsScriptEnabled = false;
            view.Settings.AreDevToolsEnabled = false;
            view.Settings.IsWebMessageEnabled = false;
            view.Settings.AreDefaultScriptDialogsEnabled = false;
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase)
                    && e.Uri != "about:blank") e.Cancel = true;
            };
            view.NavigationCompleted += (_, e) =>
            {
                if (e.IsSuccess) loaded.TrySetResult();
                else loaded.TrySetException(new InvalidOperationException($"Layout failed: {e.WebErrorStatus}."));
            };
            view.NavigateToString(plan.Html);
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(20));
            var paper = environment.CreatePrintSettings();
            paper.ShouldPrintBackgrounds = true;
            paper.ShouldPrintHeaderAndFooter = false;
            paper.PageWidth = width;
            paper.PageHeight = height;
            paper.MarginLeft = paper.MarginRight = .52;
            paper.MarginTop = paper.MarginBottom = .55;
            using var printed = await view.PrintToPdfStreamAsync(paper);
            using var bytes = new MemoryStream();
            await printed.CopyToAsync(bytes);
            return Pdf.Annotate(bytes.ToArray(), plan);
        }
        finally { controller.Close(); }
    }
}
