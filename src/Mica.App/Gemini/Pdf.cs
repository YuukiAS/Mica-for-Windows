using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PDFiumCore;
using static PDFiumCore.fpdfview;
using static PDFiumCore.fpdf_text;
using static PDFiumCore.fpdf_annot;

namespace Mica.Brightness.Gemini;

// Compare the entire printed text stream, not a search for the first occurrence.
// Ignore layout whitespace only. Count UTF-16 code units exactly as the WPF source does.
internal static class Pdf
{
    const int Highlight = 9;
    internal record Glyph(int Page, int Index);
    internal record Box(float Left, float Top, float Right, float Bottom);
    internal record Note(int Page, List<Box> Lines, HashSet<int> Covered, string Contents);
    internal record Inspection(int Pages, string Text, List<Note> Notes);
    static void Require(bool ok)
    {
        if (!ok) throw new InvalidDataException("PDF structure or coordinates could not be verified.");
    }

    // PDFium is process-global and not thread-safe. Initialization and teardown
    // happen exactly once. Shutdown waits for any in-flight document to close.
    static readonly object Gate = new();
    static bool stopped;
    static Pdf()
    {
        FPDF_InitLibrary();
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            lock (Gate)
            {
                stopped = true;
                FPDF_DestroyLibrary();
            }
        };
    }

    static T Open<T>(byte[] bytes, Func<FpdfDocumentT, T> use)
    {
        lock (Gate)
        {
            ObjectDisposedException.ThrowIf(stopped, typeof(Pdf));
            return WithDocument(bytes, use);
        }
    }

    static T WithDocument<T>(byte[] bytes, Func<FpdfDocumentT, T> use)
    {
        var memory = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var doc = FPDF_LoadMemDocument(memory.AddrOfPinnedObject(), bytes.Length, null)
                ?? throw new InvalidDataException("Unreadable PDF.");
            try { return use(doc); }
            finally { FPDF_CloseDocument(doc); }
        }
        finally { memory.Free(); }
    }

    static void Visit(FpdfDocumentT doc, Action<int, FpdfPageT, FpdfTextpageT> action)
    {
        int count = FPDF_GetPageCount(doc);
        Require(count > 0);
        for (int i = 0; i < count; ++i)
        {
            var page = FPDF_LoadPage(doc, i) ?? throw new InvalidDataException("Missing page.");
            try
            {
                var text = FPDFTextLoadPage(page) ?? throw new InvalidDataException("Missing text.");
                try { action(i, page, text); }
                finally { FPDFTextClosePage(text); }
            }
            finally { FPDF_ClosePage(page); }
        }
    }

    internal static Rune Decode(uint code)
    {
        if (code == 0 || !Rune.TryCreate(code, out var rune))
            throw new InvalidDataException($"Invalid PDF text mapping (U+{code:X}).");
        return rune;
    }

    // Some PDFium text pages expose a supplementary scalar as two UTF-16
    // entries. Join a valid pair and reject an unpaired half like any bad mapping.
    static Rune ReadRune(FpdfTextpageT text, ref int index, int count)
    {
        uint first = FPDFTextGetUnicode(text, index);
        if (first is >= 0xd800 and <= 0xdbff && index + 1 < count)
        {
            uint second = FPDFTextGetUnicode(text, index + 1);
            if (second is >= 0xdc00 and <= 0xdfff &&
                Rune.TryCreate((char)first, (char)second, out var pair))
            {
                index++;
                return pair;
            }
        }
        return Decode(first);
    }

    static void ReadText(FpdfTextpageT text, int page, StringBuilder output, List<Glyph>? glyphs)
    {
        int count = FPDFTextCountChars(text);
        for (int i = 0; i < count; i++)
        {
            int first = i;
            var rune = ReadRune(text, ref i, count);
            if (Rune.IsWhiteSpace(rune)) continue;
            output.Append(rune.ToString());
            for (int j = 0; j < rune.Utf16SequenceLength; j++)
                glyphs?.Add(new(page, Math.Min(first + j, i)));
        }
    }

    internal static string Compact(string text) => new(text.Where(c => !char.IsWhiteSpace(c)).ToArray());

    internal static byte[] Annotate(byte[] original, PrintPlan plan) => Open(original, doc =>
    {
        var text = new StringBuilder();
        var glyphs = new List<Glyph>();
        Visit(doc, (p, _, t) => ReadText(t, p, text, glyphs));
        if (text.ToString() != Compact(plan.Text))
            throw new InvalidDataException("Printed text differs from source.");
        if (plan.Ranges.Count == 0) return original;

        var chunks = new List<(int Page, int First, int Last, string Contents)>();
        foreach (var span in plan.Ranges)
        {
            int start = Compact(plan.Text[..span.Start]).Length;
            int count = Compact(plan.Text[span.Start..span.End]).Length;
            Require(count > 0);
            foreach (var part in glyphs.GetRange(start, count).GroupBy(g => g.Page))
                chunks.Add((part.Key, part.First().Index, part.Last().Index, plan.Text[span.Start..span.End]));
        }

        Visit(doc, (p, page, t) =>
        {
            foreach (var (_, first, last, contents) in chunks.Where(chunk => chunk.Page == p))
            {
                int count = FPDFTextCountRects(t, first, last - first + 1);
                Require(count > 0);
                var boxes = new List<Box>();
                for (int i = 0; i < count; i++)
                {
                    double l = 0, r = 0, top = 0, b = 0;
                    Require(FPDFTextGetRect(t, i, ref l, ref top, ref r, ref b) != 0);
                    if (l < r && top > b) boxes.Add(new((float)l, (float)top, (float)r, (float)b));
                }
                Require(boxes.Count > 0);
                Attach(page, boxes, contents);
            }
        });
        using var result = new MemoryStream();
        PDFiumCore.Delegates.Func_int___IntPtr___IntPtr_ulong write = (_, ptr, len) =>
        {
            try
            {
                byte[] chunk = new byte[checked((int)len)];
                Marshal.Copy(ptr, chunk, 0, chunk.Length);
                result.Write(chunk);
                return 1;
            }
            catch { return 0; }
        };
        using var writer = new FPDF_FILEWRITE_ { Version = 1, WriteBlock = write };
        Require(fpdf_save.FPDF_SaveAsCopy(doc, writer, 2) != 0);
        GC.KeepAlive(write);
        return result.ToArray();
    });

    static void Attach(FpdfPageT page, List<Box> boxes, string contents)
    {
        var mark = FPDFPageCreateAnnot(page, Highlight) ?? throw new InvalidDataException("Annotation unavailable.");
        try
        {
            using var bounds = new FS_RECTF_
            {
                Left = boxes.Min(b => b.Left), Top = boxes.Max(b => b.Top),
                Right = boxes.Max(b => b.Right), Bottom = boxes.Min(b => b.Bottom)
            };
            var value = (contents + "\0").Select(c => (ushort)c).ToArray();
            Require(FPDFAnnotSetStringValue(mark, "Contents", ref value[0]) != 0);
            Require(FPDFAnnotSetRect(mark, bounds) != 0);
            Require(FPDFAnnotSetColor(mark, FPDFANNOT_COLORTYPE.FPDFANNOT_COLORTYPE_Color, 255, 220, 68, 150) != 0);
            Require(FPDFAnnotSetFlags(mark, 4) != 0); // Printable.
            foreach (var b in boxes)
            {
                using var quad = new FS_QUADPOINTSF
                {
                    X1 = b.Left, Y1 = b.Top, X2 = b.Right, Y2 = b.Top,
                    X3 = b.Left, Y3 = b.Bottom, X4 = b.Right, Y4 = b.Bottom
                };
                Require(FPDFAnnotAppendAttachmentPoints(mark, quad) != 0);
            }
        }
        finally { FPDFPageCloseAnnot(mark); }
    }

    // Verify the reopened annotation geometry independently with per-glyph centers.
    static HashSet<int> Covered(FpdfTextpageT text, int offset, List<Box> lines)
    {
        var covered = new HashSet<int>();
        int count = FPDFTextCountChars(text);
        for (int i = 0; i < count; i++)
        {
            int first = i;
            var rune = ReadRune(text, ref i, count);
            if (Rune.IsWhiteSpace(rune)) continue;
            bool inside = false;
            for (int k = first; k <= i; k++)
            {
                double l = 0, r = 0, b = 0, t = 0;
                Require(FPDFTextGetCharBox(text, k, ref l, ref r, ref b, ref t) != 0);
                double x = (l + r) / 2, y = (b + t) / 2;
                inside |= lines.Any(box => box.Left <= x && x <= box.Right && box.Bottom <= y && y <= box.Top);
            }
            if (inside)
                for (int j = 0; j < rune.Utf16SequenceLength; j++) covered.Add(offset + j);
            offset += rune.Utf16SequenceLength;
        }
        return covered;
    }

    internal static Inspection Inspect(byte[] saved, string? renderDirectory = null) => Open(saved, doc =>
    {
        var text = new StringBuilder();
        var notes = new List<Note>();
        Visit(doc, (p, page, t) =>
        {
            int offset = text.Length;
            ReadText(t, p, text, null);
            int count = FPDFPageGetAnnotCount(page);
            for (int i = 0; i < count; i++)
            {
                var mark = FPDFPageGetAnnot(page, i);
                try
                {
                    if (FPDFAnnotGetSubtype(mark) != Highlight) continue;
                    var boxes = new List<Box>();
                    for (ulong j = 0; j < FPDFAnnotCountAttachmentPoints(mark); j++)
                    {
                        using var q = new FS_QUADPOINTSF();
                        Require(FPDFAnnotGetAttachmentPoints(mark, j, q) != 0);
                        Require(q.X1 < q.X2 && q.Y1 > q.Y3 && q.X1 >= 0 && q.Y3 >= 0 &&
                            q.X2 <= FPDF_GetPageWidthF(page) && q.Y1 <= FPDF_GetPageHeightF(page));
                        boxes.Add(new(q.X1, q.Y1, q.X2, q.Y3));
                    }
                    Require(boxes.Count != 0);
                    ushort unused = 0;
                    var size = FPDFAnnotGetStringValue(mark, "Contents", ref unused, 0);
                    Require(size >= 2 && size % 2 == 0);
                    var value = new ushort[size / 2];
                    Require(FPDFAnnotGetStringValue(mark, "Contents", ref value[0], size) == size);
                    string contents = new(value.Take(value.Length - 1).Select(c => (char)c).ToArray());
                    notes.Add(new(p, boxes, Covered(t, offset, boxes), contents));
                }
                finally { FPDFPageCloseAnnot(mark); }
            }
            if (renderDirectory != null && notes.Any(n => n.Page == p))
                Render(page, Path.Combine(renderDirectory, $"page-{p + 1}.png"));
        });
        return new Inspection(FPDF_GetPageCount(doc), text.ToString(), notes);
    });

    static void Render(FpdfPageT page, string path)
    {
        int width = (int)Math.Ceiling(FPDF_GetPageWidthF(page) * 1.5);
        int height = (int)Math.Ceiling(FPDF_GetPageHeightF(page) * 1.5);
        var bitmap = FPDFBitmapCreate(width, height, 1);
        try
        {
            FPDFBitmapFillRect(bitmap, 0, 0, width, height, 0xffffffff);
            FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, 1); // FPDF_ANNOT
            int stride = FPDFBitmapGetStride(bitmap);
            var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null,
                FPDFBitmapGetBuffer(bitmap), stride * height, stride);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Open(path, FileMode.CreateNew);
            encoder.Save(file);
        }
        finally { FPDFBitmapDestroy(bitmap); }
    }
}
