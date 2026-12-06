// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using System.Globalization;
using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Quality;
using PdfSharp.TestHelper;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class ClosedRailJunctionPlacementTests : IDisposable
{
    public ClosedRailJunctionPlacementTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(BorderStyle.Double, 7, 0)]
    [InlineData(BorderStyle.Double, 0, 11)]
    [InlineData(BorderStyle.Double, 7, 11)]
    [InlineData(BorderStyle.Triple, 7, 0)]
    [InlineData(BorderStyle.Triple, 0, 11)]
    [InlineData(BorderStyle.Triple, 7, 11)]
    [InlineData(BorderStyle.ThinThickSmallGap, 7, 11)]
    [InlineData(BorderStyle.ThickThinSmallGap, 7, 11)]
    [InlineData(BorderStyle.ThinThickThinMediumGap, 7, 11)]
    public void JunctionFollowsTranslatedClosedCellPaintRectangles(BorderStyle style, double dx, double dy)
    {
        foreach (var reverse in new[] { false, true })
            AssertMoved(Render(style, 0, 0, reverse: reverse), Render(style, dx, dy, reverse: reverse), dx, dy);
    }

    [Theory]
    [InlineData(BorderStyle.Double, 7, 11)]
    [InlineData(BorderStyle.Triple, -4, -6)]
    [InlineData(BorderStyle.ThinThickSmallGap, 7, -6)]
    [InlineData(BorderStyle.ThinThickThinMediumGap, -4, 11)]
    public void JunctionFollowsResizedInternalFrontiers(BorderStyle style, double dx, double dy)
    {
        foreach (var reverse in new[] { false, true })
            AssertMoved(Render(style, 0, 0, reverse: reverse, mode: "resize"),
                Render(style, dx, dy, reverse: reverse, mode: "resize"), dx, dy);
    }

    [Theory]
    [InlineData(BorderStyle.Double)]
    [InlineData(BorderStyle.Triple)]
    [InlineData(BorderStyle.ThinThickSmallGap)]
    public void DefaultNullAndIdentityPlacementRetainJunctionGeometry(BorderStyle style)
    {
        var original = Render(style, 0, 0, mode: "none");
        Render(style, 0, 0, mode: "null").Junction.Should().Equal(original.Junction);
        Render(style, 0, 0).Junction.Should().Equal(original.Junction);
    }

    [Theory]
    [InlineData(BorderStyle.Double, 20, 0)]
    [InlineData(BorderStyle.Double, 0, 20)]
    [InlineData(BorderStyle.Triple, 20, 0)]
    [InlineData(BorderStyle.Triple, 0, 20)]
    public void DisconnectedPaintFrontiersDoNotCreateAJunctionAtTheOldGridCrossing(BorderStyle style, double dx, double dy)
    {
        Render(style, 0, 0).ShortStrokes.Should().Be(style == BorderStyle.Triple ? 10 : 8);
        Render(style, dx, dy, mode: "one").ShortStrokes.Should().Be(0);
    }

    static void AssertMoved(Result control, Result actual, double dx, double dy)
    {
        actual.Text.Should().Equal(control.Text);
        actual.Junction.Length.Should().Be(control.Junction.Length);
        for (int i = 0; i < actual.Junction.Length; i++)
        {
            actual.Junction[i].X1.Should().BeApproximately(control.Junction[i].X1 + dx, .002);
            actual.Junction[i].X2.Should().BeApproximately(control.Junction[i].X2 + dx, .002);
            actual.Junction[i].Y1.Should().BeApproximately(control.Junction[i].Y1 - dy, .002);
            actual.Junction[i].Y2.Should().BeApproximately(control.Junction[i].Y2 - dy, .002);
        }
    }

    static Result Render(BorderStyle style, double dx, double dy, bool reverse = false, string mode = "translate")
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        var table = document.AddSection().AddTable();
        table.AddColumn(Unit.FromPoint(100));
        table.AddColumn(Unit.FromPoint(100));
        for (int row = 0; row < 2; row++)
        {
            var added = table.AddRow();
            added.Height = Unit.FromPoint(60);
            added.HeightRule = RowHeightRule.Exactly;
            for (int col = 0; col < 2; col++)
            {
                var closed = (row != col) != reverse;
                added[col].Borders.Style = closed ? style : BorderStyle.Single;
                added[col].Borders.Width = Unit.FromPoint(closed ? 2 : 1);
                added[col].AddParagraph($"R{row}C{col}");
            }
        }
        var renderer = new PdfDocumentRenderer { Document = document };
        if (mode != "none") renderer.DocumentRenderer.TableCellPlacement = (cell, context) =>
        {
            if (mode == "null") return null;
            var rect = context.DefaultPaintRect;
            if (mode == "resize")
            {
                // Move the shared crossing while keeping the outer table edges
                // fixed: extend one side and shrink the opposite side.
                var right = cell.Column!.Index == 1;
                var bottom = cell.Row!.Index == 1;
                rect = new XRect(rect.X + (right ? dx : 0), rect.Y + (bottom ? dy : 0),
                    rect.Width + (right ? -dx : dx), rect.Height + (bottom ? -dy : dy));
            }
            else if (mode != "one" || cell.Row!.Index == 0 && cell.Column!.Index == 1)
                rect = new XRect(rect.X + dx, rect.Y + dy, rect.Width, rect.Height);
            return new TableCellPlacement(PaintRect: rect, ContentRect: context.GridRect);
        };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        var lines = new List<Line>();
        COperator? move = null;
        COperator? end = null;
        var simple = false;
        foreach (var op in ContentReader.ReadContent(pdf.Pages[0]).OfType<COperator>())
        {
            switch (op.OpCode.Name)
            {
                case "m": move = op; end = null; simple = true; break;
                case "l": if (end != null) simple = false; end = op; break;
                case "c": case "re": case "h": simple = false; break;
                case "S":
                    if (simple && move != null && end != null)
                        lines.Add(new Line(N(move.Operands[0]), N(move.Operands[1]), N(end.Operands[0]), N(end.Operands[1])));
                    move = end = null; simple = false;
                    break;
                case "n": case "f": case "f*": move = end = null; simple = false; break;
            }
        }
        var count = BorderStyleDescriptor.For(style).Rails.Count == 3 ? 10 : 8;
        if (mode != "one") lines.Count.Should().BeGreaterThan(count);
        var text = new List<(string Text, double X, double Y)>();
        var reader = PdfFileHelper.GetPageContentStreamEnumerator(pdf, 0).Text;
        while (reader.MoveAndGetNext(true, out var item)) text.Add((item!.Text, item.X, item.Y));
        text.Should().HaveCount(4);
        return new Result(lines.TakeLast(count).ToArray(), text.ToArray(),
            lines.Count(line => Math.Abs(line.X2 - line.X1) < 20 && Math.Abs(line.Y2 - line.Y1) < 20));
    }

    static double N(CObject value) => double.Parse(value.ToString()!, CultureInfo.InvariantCulture);
    sealed record Line(double X1, double Y1, double X2, double Y2);
    sealed record Result(Line[] Junction, (string Text, double X, double Y)[] Text, int ShortStrokes);
}
