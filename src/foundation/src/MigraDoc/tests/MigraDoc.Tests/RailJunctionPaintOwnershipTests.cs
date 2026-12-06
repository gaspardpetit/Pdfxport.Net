// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using System.Globalization;
using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Fonts;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Quality;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class RailJunctionPaintOwnershipTests : IDisposable
{
    public RailJunctionPaintOwnershipTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(BorderStyle.Double, false)]
    [InlineData(BorderStyle.Double, true)]
    [InlineData(BorderStyle.Triple, false)]
    [InlineData(BorderStyle.Triple, true)]
    [InlineData(BorderStyle.ThinThickSmallGap, false)]
    [InlineData(BorderStyle.ThinThickSmallGap, true)]
    [InlineData(BorderStyle.ThinThickThinMediumGap, false)]
    [InlineData(BorderStyle.ThinThickThinMediumGap, true)]
    public void JunctionDoesNotRepaintTheSurroundingCellRails(BorderStyle style, bool reverse)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        var table = document.AddSection().AddTable();
        table.AddColumn("100pt");
        table.AddColumn("100pt");
        for (int row = 0; row < 2; row++)
        {
            var cells = table.AddRow();
            cells.Height = "60pt";
            for (int col = 0; col < 2; col++)
            {
                var closed = (row != col) != reverse;
                cells[col].Borders.Style = closed ? style : BorderStyle.Single;
                cells[col].Borders.Width = closed ? 2 : 1;
                cells[col].Borders.Color = Color.FromArgb(128, 255, 0, 0);
                cells[col].AddParagraph("Cell");
            }
        }
        document.LastSection.AddParagraph("After the table");
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        var (strokes, holes) = Read(ContentReader.ReadContent(pdf.Pages[0]).OfType<COperator>());
        var tile = holes.Distinct().Single(b => b.Right - b.Left < 30 && b.Top - b.Bottom < 30);
        var count = BorderStyleDescriptor.For(style).Rails.Count == 3 ? 10 : 8;
        var junction = strokes.TakeLast(count).ToArray();
        junction.Should().HaveCount(count);
        var probes = new List<(double X, double Y)>();
        foreach (var stroke in junction)
        {
            if (stroke.X1 == stroke.X2)
            {
                if (Math.Min(stroke.Y1, stroke.Y2) < tile.Bottom)
                    {
                    probes.Add((stroke.X1, tile.Bottom - stroke.Width / 2));
                    probes.Add((stroke.X1, tile.Bottom + stroke.Width / 4));
                }
                if (Math.Max(stroke.Y1, stroke.Y2) > tile.Top)
                    {
                    probes.Add((stroke.X1, tile.Top + stroke.Width / 2));
                    probes.Add((stroke.X1, tile.Top - stroke.Width / 4));
                }
            }
            else
            {
                if (Math.Min(stroke.X1, stroke.X2) < tile.Left)
                    {
                    probes.Add((tile.Left - stroke.Width / 2, stroke.Y1));
                    probes.Add((tile.Left + stroke.Width / 4, stroke.Y1));
                }
                if (Math.Max(stroke.X1, stroke.X2) > tile.Right)
                    {
                    probes.Add((tile.Right + stroke.Width / 2, stroke.Y1));
                    probes.Add((tile.Right - stroke.Width / 4, stroke.Y1));
                }
            }
        }
        probes.Should().NotBeEmpty();
        foreach (var probe in probes)
            strokes.Count(s => s.Covers(probe.X, probe.Y)).Should().Be(1,
                "a translucent rail must be painted exactly once on either side of the tile boundary at {0}", probe);
    }

    // Evaluate the axis-aligned strokes and rectangular clipping paths emitted
    // by this fixture. Count actual paint coverage, including saved clip states.
    static (List<Stroke>, List<Box>) Read(IEnumerable<COperator> operators)
    {
        var strokes = new List<Stroke>();
        var holes = new List<Box>();
        var clips = new List<Box[]>();
        var stack = new Stack<(double Width, List<Box[]> Clips)>();
        var rectangles = new List<Box>();
        var segments = new List<(double X1, double Y1, double X2, double Y2)>();
        double width = 1, x = 0, y = 0, startX = 0, startY = 0;
        var clipping = false;
        foreach (var op in operators)
        {
            double N(int i) => double.Parse(op.Operands[i].ToString()!, CultureInfo.InvariantCulture);
            switch (op.OpCode.Name)
            {
                case "q": stack.Push((width, new List<Box[]>(clips))); break;
                case "Q": (width, clips) = stack.Pop(); break;
                case "w": width = N(0); break;
                case "Tj": case "TJ":
                    clips.Should().BeEmpty("border clips must not affect cell or following paragraph text");
                    break;
                case "re":
                    var a = N(0); var b = N(1); var c = a + N(2); var d = b + N(3);
                    rectangles.Add(new Box(Math.Min(a, c), Math.Min(b, d), Math.Max(a, c), Math.Max(b, d)));
                    segments.Add((a, b, c, b)); segments.Add((c, b, c, d));
                    segments.Add((c, d, a, d)); segments.Add((a, d, a, b));
                    break;
                case "m": startX = x = N(0); startY = y = N(1); break;
                case "l": segments.Add((x, y, N(0), N(1))); x = N(0); y = N(1); break;
                case "h":
                    segments.Add((x, y, startX, startY));
                    var rectangle = segments.TakeLast(4).ToArray();
                    rectangle.Should().HaveCount(4);
                    rectangle.Should().OnlyContain(s => s.X1 == s.X2 || s.Y1 == s.Y2);
                    rectangles.Add(new Box(rectangle.Min(s => Math.Min(s.X1, s.X2)),
                        rectangle.Min(s => Math.Min(s.Y1, s.Y2)),
                        rectangle.Max(s => Math.Max(s.X1, s.X2)),
                        rectangle.Max(s => Math.Max(s.Y1, s.Y2))));
                    x = startX; y = startY;
                    break;
                case "W": case "W*": clipping = true; break;
                case "S":
                    foreach (var s in segments)
                        strokes.Add(new Stroke(s.X1, s.Y1, s.X2, s.Y2, width, clips.ToArray()));
                    goto case "n";
                case "n": case "f": case "f*":
                    if (clipping)
                    {
                        rectangles.Should().NotBeEmpty("this fixture emits rectangular clips");
                        clips.Add(rectangles.ToArray());
                        if (rectangles.Count == 2) holes.Add(rectangles[1]);
                    }
                    clipping = false; rectangles.Clear(); segments.Clear(); break;
            }
        }
        return (strokes, holes);
    }

    sealed record Box(double Left, double Bottom, double Right, double Top)
    {
        public bool Contains(double x, double y) => x > Left && x < Right && y > Bottom && y < Top;
    }
    sealed record Stroke(double X1, double Y1, double X2, double Y2, double Width, Box[][] Clips)
    {
        public bool Covers(double x, double y) =>
            x >= Math.Min(X1, X2) - (Y1 == Y2 ? 0 : Width / 2) &&
            x <= Math.Max(X1, X2) + (Y1 == Y2 ? 0 : Width / 2) &&
            y >= Math.Min(Y1, Y2) - (X1 == X2 ? 0 : Width / 2) &&
            y <= Math.Max(Y1, Y2) + (X1 == X2 ? 0 : Width / 2) &&
            Clips.All(group => group.Count(box => box.Contains(x, y)) % 2 == 1);
    }
}
