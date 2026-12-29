using System.IO;
using System.Text;
using Microsoft.Web.WebView2.Core;

namespace Mica.Brightness.Gemini;

internal static class Printer
{
    static readonly string Profile = Path.Combine(Path.GetTempPath(), AppIdentity.Id + ".Export", "WebView2");

    // Non-visible controller. Only the self-contained, encoded conversation is loaded.
    internal static async Task<byte[]> PrintAsync(nint parent, PrintPlan plan, double width = 8.27,
        double height = 11.69, CancellationToken token = default)
    {
        var options = new CoreWebView2EnvironmentOptions("--disable-background-networking --disable-sync --disable-extensions");
        var environment = await CoreWebView2Environment.CreateAsync(null, Profile, options);
        var settings = environment.CreateCoreWebView2ControllerOptions();
        settings.IsInPrivateModeEnabled = true;
        token.ThrowIfCancellationRequested();
        var controller = await environment.CreateCoreWebView2ControllerAsync(parent, settings);
        try
        {
            token.ThrowIfCancellationRequested();
            controller.IsVisible = false;
            var view = controller.CoreWebView2;
            view.Settings.IsScriptEnabled = false;
            view.Settings.AreDevToolsEnabled = false;
            view.Settings.IsWebMessageEnabled = false;
            view.Settings.AreDefaultScriptDialogsEnabled = false;
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // A synthetic origin, served entirely from memory. Reject every other
            // request, including incidental resources such as favicons.
            const string origin = "https://mica-reader.invalid/";
            using var html = new MemoryStream(Encoding.UTF8.GetBytes(plan.Html), writable: false);
            view.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            view.WebResourceRequested += (_, e) =>
            {
                e.Response = e.Request.Uri == origin && e.ResourceContext == CoreWebView2WebResourceContext.Document
                    ? environment.CreateWebResourceResponse(html, 200, "OK",
                        "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store")
                    : environment.CreateWebResourceResponse(null, 403, "Forbidden", "Cache-Control: no-store");
            };
            view.NavigationStarting += (_, e) => e.Cancel = e.Uri != origin;
            view.NavigationCompleted += (_, e) =>
            {
                if (e.IsSuccess) loaded.TrySetResult();
                else loaded.TrySetException(new InvalidOperationException($"Layout failed: {e.WebErrorStatus}."));
            };
            view.Navigate(origin);
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
            var paper = environment.CreatePrintSettings();
            paper.ShouldPrintBackgrounds = true;
            paper.ShouldPrintHeaderAndFooter = false;
            paper.PageWidth = width;
            paper.PageHeight = height;
            paper.MarginLeft = paper.MarginRight = .52;
            paper.MarginTop = paper.MarginBottom = .55;
            using var printed = await view.PrintToPdfStreamAsync(paper);
            using var bytes = new MemoryStream();
            await printed.CopyToAsync(bytes, token);
            token.ThrowIfCancellationRequested();
            return await Task.Run(() => Pdf.Annotate(bytes.ToArray(), plan), token);
        }
        finally { controller.Close(); }
    }
}
