using System.IO;
using System.Text;

namespace Mica.Brightness.Gemini;

internal static class LocalExport
{
    // A logical mark may have several page annotations. Verify each fragment against
    // the exact expected offset, including when the same quotation appears twice.
    internal static void Verify(PrintPlan plan, Pdf.Inspection read)
    {
        if (read.Text != Pdf.Compact(plan.Text)) throw new InvalidDataException();
        if (read.Notes.Any(n => n.Covered.Count == 0)) throw new InvalidDataException();
        var remaining = new Queue<Pdf.Note>(read.Notes.OrderBy(n => n.Covered.Min()));
        foreach (var range in plan.Ranges.OrderBy(r => r.Start))
        {
            string expected = plan.Text[range.Start..range.End];
            int next = Pdf.Compact(plan.Text[..range.Start]).Length;
            int end = next + Pdf.Compact(expected).Length;
            while (next < end)
            {
                if (!remaining.TryDequeue(out var note) || note.Contents != expected ||
                    note.Covered.Min() != next ||
                    note.Covered.Max() != next + note.Covered.Count - 1)
                    throw new InvalidDataException();
                next += note.Covered.Count;
            }
            if (next != end) throw new InvalidDataException();
        }
        if (remaining.Count != 0) throw new InvalidDataException();
    }

    // Finish rendering and verification before touching the chosen file. Never replace an existing file.
    internal static async Task SaveAsync(string path, ExportReview review, bool skip, string? plain,
        nint parent, CancellationToken token)
    {
        string full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal) ||
            new DriveInfo(Path.GetPathRoot(full)!).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new IOException();
        byte[] bytes;
        if (plain != null) bytes = Encoding.UTF8.GetBytes(plain);
        else
        {
            var plan = review.Plan(skip);
            bytes = await Printer.PrintAsync(parent, plan, token: token);
            await Task.Run(() => Verify(plan, Pdf.Inspect(bytes)), token);
        }
        token.ThrowIfCancellationRequested();
        string temp = Path.Combine(Path.GetDirectoryName(full)!, Path.GetRandomFileName());
        var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            await using (output) await output.WriteAsync(bytes, token);
            token.ThrowIfCancellationRequested();
            File.Move(temp, full);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }
}
