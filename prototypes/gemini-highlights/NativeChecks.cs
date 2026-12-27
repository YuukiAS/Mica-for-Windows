using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Mica.Reader;

public partial class ReaderWindow
{
    internal async Task<string> VerifyAsync(string directory)
    {
        var handle = new WindowInteropHelper(this).EnsureHandle();
        var size = new Size(775, 630);
        int checks = 0;
        void Check(bool value, string detail)
        {
            if (IsVisible || !value) throw new InvalidOperationException($"Step {checks + 1}: {detail}");
            checks++;
        }

        void CheckCoverage(Pdf.Inspection result, PrintPlan plan)
        {
            var expected = plan.Ranges.SelectMany(span =>
                Enumerable.Range(Pdf.Compact(plan.Text[..span.Start]).Length,
                    Pdf.Compact(plan.Text[span.Start..span.End]).Length)).ToHashSet();
            var covered = result.Notes.SelectMany(note => note.Covered).ToHashSet();
            Check(covered.SetEquals(expected),
                $"PDF highlight mismatch, missing {expected.Except(covered).Count()}, extra {covered.Except(expected).Count()}");
        }

        var isolated = new ReadingSession();
        var unicode = new Turn(2, true, "A😀e\u0301 B");
        isolated.Switch(new Conversation("boundary", [unicode]));
        Check(!isolated.Add(unicode, 0, 1), "disabled policy");
        isolated.Enable(true);
        Check(!isolated.Add(unicode, 1, 1) && !isolated.Add(unicode, 3, 1) &&
            !isolated.Add(unicode, 5, 1) && !isolated.Add(unicode, -1, 2), "reject partial graphemes and blanks");
        Check(isolated.Add(unicode, 1, 4), "whole graphemes");
        isolated.Current.Turns[0] = unicode with { Text = unicode.Text + "!" };
        Check(isolated.Unresolved == 1, "changed source version");
        bool refused = false;
        try { isolated.Plan(); }
        catch (InvalidOperationException) { refused = true; }
        Check(refused, "no implicit omissions");
        Check(new ReadingSession().Marks.Count == 0, "nothing restored on relaunch");

        async Task Settle()
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Surface.Measure(size);
            Surface.Arrange(new Rect(size));
            Surface.UpdateLayout();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        async Task Toggle()
        {
            Check(Lock.IsEnabled, "toggle disabled");
            ((IToggleProvider)new ToggleButtonAutomationPeer(Lock).GetPattern(PatternInterface.Toggle)).Toggle();
            await Settle();
        }
        async Task Press(Button button)
        {
            Check(button.IsEnabled, $"disabled {button.Name}");
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
            await Settle();
            while (busy) await Task.Delay(40);
            if (verificationError != null) throw verificationError;
            await Settle();
        }
        void Capture(string name)
        {
            var target = new RenderTargetBitmap((int)size.Width * 2, (int)size.Height * 2, 192, 192, PixelFormats.Pbgra32);
            target.Render(Surface);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using var file = File.Open(Path.Combine(directory, name + ".png"), FileMode.CreateNew);
            encoder.Save(file);
        }
        TextBox Field(int id) => fields.Single(kv => kv.Value.Turn.Id == id).Key;
        int Stripes(int id) => fields[Field(id)].Layer.Children.Count;
        ChooseFile = ext => Path.Combine(directory, "reading" + ext);
        await Settle();
        var answer = Field(2);
        const string quote = "先让眼睛适应黑暗。";
        int second = answer.Text.LastIndexOf(quote, StringComparison.Ordinal);
        answer.Select(second, quote.Length);
        Check(second > 0 && !session.Enabled && !AddMark.IsEnabled, "off by default");
        await Toggle();
        await Press(AddMark);
        Check(session.Marks is [var m] && m.TurnId == 2 && m.Start == second && m.End == second + quote.Length,
            "duplicate selection");
        int nativeCount = nativeRectangles;
        Check(Stripes(2) > 0 && Stripes(4) == 0, "visible stripes");
        await Task.Delay(350);
        Capture("marked");
        size = new Size(689, 630);
        await Settle();
        Capture("wrapped");
        Check(Stripes(2) > 1 && session.Marks.Count == 1, $"reflow wraps one mark onto two lines {Stripes(2)} at {answer.ActualWidth}");
        size = new Size(775, 630);
        await Settle();
        Check(Stripes(2) == 1, "reflow restores one line");
        Viewport.ScrollToEnd();
        await Settle();
        Check(Viewport.VerticalOffset > 0 && Stripes(2) == 0, "hide when scrolled out");
        Viewport.ScrollToTop();
        await Settle();
        Check(Stripes(2) > 0, "restore on scroll");
        answer.Select(second, quote.Length);
        await Press(AddMark);
        Check(session.Marks.Count == 1, "reject overlap");
        Field(1).Select(0, 3);
        Check(!AddMark.IsEnabled, "question unsupported");
        Chats.SelectedIndex = 1;
        await Settle();
        Check(session.Marks.Count == 0 && fields.Count == 120, "conversation isolation");
        Field(2).Select(0, 8);
        await Press(AddMark);
        Check(session.Marks is [var other] && other.Start == 0, "long conversation mark");
        Viewport.ScrollToEnd();
        await Settle();
        Check(Stripes(2) == 0 && session.Marks.Count == 1, "long conversation offscreen");
        var last = Field(120);
        last.Select(0, last.Text.Length);
        await Press(AddMark);
        Check(session.Marks.Count == 2 && session.Marks[1].TurnId == 120, "last turn marked");
        var longPlan = session.Plan();
        Chats.SelectedIndex = 0;
        await Settle();
        Check(Stripes(2) > 0 && session.Marks is [var restored] && restored.Start == second, "restore conversation");
        var mixed = Field(4);
        int formula = mixed.Text.IndexOf("$r", StringComparison.Ordinal);
        int code = mixed.Text.IndexOf("return n / t", StringComparison.Ordinal);
        mixed.Select(formula, code + 12 - formula);
        await Press(AddMark);
        Check(session.Marks.Count == 2 && nativeRectangles > 1, "formula and code");
        int mixedCount = nativeRectangles;
        await Press(SaveMd);
        string md = File.ReadAllText(Path.Combine(directory, "reading.md"));
        Check(md == session.Markdown() && md.Contains("~~~python") && md.Contains("$r = n / t$") &&
            md.Contains("附件缺失") && md.Contains("example.invalid") && !md.Contains("<mark"), "markdown");
        await Press(SaveMd);
        Check(Hint.Text.Contains("新文件"), "overwrite denied");
        await Press(SavePdf);
        var pdf = Pdf.Inspect(File.ReadAllBytes(Path.Combine(directory, "reading.pdf")), directory);
        Check(pdf.Text == Pdf.Compact(session.Plan().Text) && pdf.Notes.Count == 2 &&
            pdf.Notes[1].Lines.Count > 1, "saved PDF text and quads");
        CheckCoverage(pdf, session.Plan());
        await Press(Undo);
        Check(session.Marks.Count == 1 && session.Marks[0].Start == second, "undo");
        await Press(Regenerate);
        Check(session.Unresolved == 1 && Stripes(2) == 0 && Hint.Text.Contains("1 处"), "stale mark");
        Capture("stale");
        int asked = 0;
        ContinueWithoutMissing = n => { asked = n; return false; };
        ChooseFile = ext => Path.Combine(directory, "unmarked" + ext);
        await Press(SavePdf);
        Check(asked == 1 && !File.Exists(Path.Combine(directory, "unmarked.pdf")), "cancel on mismatch");
        ContinueWithoutMissing = n => n == 1;
        await Press(SavePdf);
        Check(Pdf.Inspect(File.ReadAllBytes(Path.Combine(directory, "unmarked.pdf"))).Notes.Count == 0, "explicit omit");
        await Toggle();
        Check(session.Marks.Count == 0 && !Undo.IsEnabled, "clear");
        Chats.SelectedIndex = 1;
        await Settle();
        Check(session.Marks.Count == 0, "clear across chats");
        var longPdf = await Printer.PrintAsync(handle, longPlan, 6, 8);
        string longPath = Path.Combine(directory, "long.pdf");
        File.WriteAllBytes(longPath, longPdf);
        string pages = Directory.CreateDirectory(Path.Combine(directory, "long-pages")).FullName;
        var multi = Pdf.Inspect(File.ReadAllBytes(longPath), pages);
        CheckCoverage(multi, longPlan);
        Check(multi.Pages > 1 && multi.Notes.Count >= 3 &&
            multi.Notes[0].Page == 0 &&
            multi.Notes[^1].Page == multi.Pages - 1 && multi.Text.Contains("FIRST-000") &&
            multi.Text.Contains("END-119") && multi.Text == Pdf.Compact(longPlan.Text), "long PDF");
        return $"{checks} checks | TextPattern rectangles: {nativeCount}/{mixedCount} | PDF: {pdf.Pages} pages, " +
            $"{pdf.Notes.Count} annotations | long: {multi.Pages} pages, {multi.Notes.Count} annotations";
    }
}
