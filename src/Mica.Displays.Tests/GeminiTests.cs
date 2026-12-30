using System.IO;
using Mica.Brightness.Gemini;
using Xunit;

namespace Mica.Displays.Tests;

public class GeminiTests
{
    const string Phrase = "林下的光照差异会影响幼苗生长。";
    const string More = " 土壤含水量也会影响生长速度。";
    internal static Conversation Chat() => new("forest/1", "林下光照与幼苗生长",
        Enumerable.Range(1, 16).Select(i => new Turn(i, i % 2 == 0, i switch
        {
            2 => "FIRST 中文样本与代码 $x^2$",
            4 => "温度不同。",
            5 => "为什么同一片林地的幼苗高度不同？",
            6 => Phrase + More,
            16 => "混合文字 END-16",
            _ => $"样本 {i}"
        })).ToArray());

    [Fact]
    public void PrefixIdentifiesSecondOccurrenceWithinOneAnswer()
    {
        var chat = Chat();
        chat.Turns[5] = new(6, true, Phrase + Phrase);
        var session = new ReadingSession(chat);
        Assert.Equal(Phrase.Length, session.Add(new(6, Phrase, Phrase, true))!.Start);
        Assert.Null(session.Add(new(6, Phrase, "错误", true)));
        Assert.Null(session.Add(new(5, Phrase, "", true)));
        Assert.Null(session.Add(new(6, Phrase, Phrase, true)));
        var plan = session.Review(true).Plan();
        Assert.Equal(plan.Text.LastIndexOf(Phrase, StringComparison.Ordinal), Assert.Single(plan.Ranges).Start);
    }

    [Fact]
    public void NoRectangleStillAllowsIndependentPdfMatch()
    {
        var session = new ReadingSession(Chat());
        var mark = session.Add(new(6, Phrase, "", false))!;
        Assert.False(mark.OnScreen);
        Assert.Equal(Phrase, mark.Text);
        Assert.Single(session.Review(true).Matched);
        Assert.Empty(session.Review(false).Plan().Ranges);
        Assert.Contains("END-16", session.Chat.Markdown());
    }

    [Fact]
    public void RejectsPartialGraphemeInvalidRolesAndMissingTurns()
    {
        var chat = Chat();
        chat.Turns[1] = new(2, true, "e\u0301");
        var session = new ReadingSession(chat);
        Assert.Null(session.Add(new(2, "e", "", true)));
        Assert.Null(session.Add(new(2, "\u0301", "e", true)));
        Assert.Null(session.Add(new(1, "样本", "", true)));
        Assert.Throws<InvalidDataException>(() => new ReadingSession(chat with { Turns = chat.Turns[2..] }));
        Assert.Throws<InvalidDataException>(() => new ReadingSession(chat with { Turns = chat.Turns[..^1] }));
    }

    [Fact]
    public void CancelAndSwitchClearOnlyTheIntendedMarks()
    {
        var session = new ReadingSession(Chat());
        var first = session.Add(new(6, Phrase, "", true))!;
        var second = session.Add(new(4, "温度", "", true))!;
        Assert.Equal(3, first.Original.Number);
        Assert.True(first.OnScreen);
        session.Remove(first);
        Assert.Same(second, Assert.Single(session.Marks));
        session.Update(Chat() with { Identity = "forest/2" });
        Assert.Empty(session.Marks);
    }

    [Fact]
    public void AmbiguousTextRequiresExplicitSkipAndPreservesTheWholeAnswer()
    {
        var chat = Chat();
        chat.Turns[5] = new(6, true, Phrase + Phrase);
        var session = new ReadingSession(chat);
        var mark = session.Add(new(6, Phrase, null, false))!;
        Assert.Equal(-1, mark.Start);
        Assert.False(mark.OnScreen);
        var review = session.Review(true);
        Assert.Single(review.Missing);
        Assert.Throws<InvalidOperationException>(() => review.Plan());
        Assert.Empty(review.Plan(true).Ranges);
        Assert.Contains(Phrase + Phrase, review.Plan(true).Text);
    }

    [Fact]
    public void RegeneratedAnswerCannotReuseAnOldOffset()
    {
        var session = new ReadingSession(Chat());
        session.Add(new(6, Phrase, "", true));
        var changed = Chat();
        changed.Turns[5] = new(6, true, More + Phrase);
        session.Update(changed);
        Assert.Single(session.Review(true).Missing);
        Assert.Throws<InvalidOperationException>(() => session.Review(true).Plan());
    }

    [Fact]
    public void SourceIsEscapedAndHighlightsDoNotLeakIntoMarkdown()
    {
        var chat = Chat();
        chat.Turns[1] = new(2, true, "<script> & $x$\uFFFC");
        var session = new ReadingSession(chat);
        session.Add(new(2, "script", "<", true));
        Assert.Contains("&lt;script&gt;", session.Review(true).Plan().Html);
        Assert.Contains("<script> & $x$", chat.Markdown());
        Assert.DoesNotContain("<mark>", chat.Markdown());
        Assert.Contains("附件缺失", chat.Markdown());
        Assert.Contains("附件缺失", session.Review(true).Plan().Text);
    }

    [Fact]
    public void RefuseInvalidPdfWithoutGuessingPositions() =>
        Assert.Throws<InvalidDataException>(() => Pdf.Annotate([1, 2, 3], new("", "", [])));

    [Fact]
    public async Task SearchablePdfTargetsOnlyTheSecondCopyAndSpansPages()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    using var host = new System.Windows.Interop.HwndSource(
                        new System.Windows.Interop.HwndSourceParameters("Print") { WindowStyle = 0, Width = 20, Height = 20 });
                    var chat = Chat();
                    var repeat = string.Concat(Enumerable.Repeat("长文混排 Test 1234 跨页\n", 60));
                    chat.Turns[5] = new(6, true, Phrase + Phrase);
                    chat.Turns[7] = new(8, true, repeat + "END");
                    var session = new ReadingSession(chat);
                    session.Add(new(6, Phrase, Phrase, true));
                    session.Add(new(8, repeat.TrimEnd(), "", true));
                    var plan = session.Review(true).Plan();
                    byte[] bytes = await Printer.PrintAsync(host.Handle, plan, 6, 8);
                    var read = Pdf.Inspect(bytes);
                    LocalExport.Verify(plan, read);
                    Assert.True(read.Pages > 1);
                    Assert.Equal(Pdf.Compact(plan.Text), read.Text);
                    var target = Assert.Single(read.Notes, n => n.Contents == Phrase);
                    Assert.Equal(read.Text.LastIndexOf(Phrase, StringComparison.Ordinal), target.Covered.Min());
                    Assert.Equal(Phrase.Length, target.Covered.Count);
                    Assert.True(read.Notes.Where(n => n.Contents == repeat.TrimEnd())
                        .Select(n => n.Page).Distinct().Count() >= 2);
                    done.SetResult();
                }
                catch (Exception error) { done.SetException(error); }
                finally { dispatcher.InvokeShutdown(); }
            });
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(45));
    }

    [Fact]
    public void RejectsValidTextWithMisplacedOrMislabeledAnnotation()
    {
        var plan = new PrintPlan("", "abcabc", [new(3, 6)]);
        var badPosition = new Pdf.Note(0, [], [0, 1, 2], "abc");
        var badLabel = new Pdf.Note(0, [], [3, 4, 5], "xyz");
        Assert.Throws<InvalidDataException>(() => LocalExport.Verify(plan, new(1, plan.Text, [badPosition])));
        Assert.Throws<InvalidDataException>(() => LocalExport.Verify(plan, new(1, plan.Text, [badLabel])));
    }

    internal static async Task Desktop()
    {
        var directory = Environment.GetEnvironmentVariable("MICA_GEMINI_SHOTS");
        string folder = Directory.CreateTempSubdirectory("gemini-").FullName;
        try { await GeminiWorkflow.Exercise(Chat(), Phrase, folder, directory); }
        finally
        {
            foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
