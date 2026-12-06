// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Fonts;
using PdfSharp.Quality;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class MergedBoundaryReservationTests : IDisposable
{
    public MergedBoundaryReservationTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(BorderStyle.Single, 2, 0)]
    [InlineData(BorderStyle.Single, 2, 1)]
    [InlineData(BorderStyle.Single, 10, 0)]
    [InlineData(BorderStyle.Single, 10, 1)]
    [InlineData(BorderStyle.Double, 2, 0)]
    [InlineData(BorderStyle.Double, 2, 1)]
    [InlineData(BorderStyle.Double, 10, 0)]
    [InlineData(BorderStyle.Double, 10, 1)]
    public void WideCellReservesTheStrongestFollowingTopEdge(BorderStyle style, double width, int mergeDown)
    {
        var leading = Render(style, width, 0, true, mergeDown: mergeDown);
        var trailing = Render(style, width, 1, true, mergeDown: mergeDown);
        trailing.Should().BeApproximately(leading, .002,
            "moving the thick top edge along the same row boundary must not change the reserved band");
        trailing.Should().BeApproximately(Render(style, width, 1, false, mergeDown: mergeDown), .002,
            "a horizontal merge must not remove the following row's border reservation");
    }

    [Theory]
    [InlineData(BorderStyle.Single)]
    [InlineData(BorderStyle.Double)]
    public void SpacedCellLayoutKeepsIndependentBands(BorderStyle style)
    {
        Render(style, 3, 1, true, spacing: 4, after: true).Should().BeApproximately(
            Render(style, 3, 0, true, spacing: 4, after: true), .002);
    }

    [Theory]
    [InlineData(BorderStyle.Single, 20)]
    [InlineData(BorderStyle.Double, 5)]
    public void UnrelatedBorderDoesNotIncreaseTheTallCellReservation(BorderStyle style, double width)
    {
        double Observe(bool thick)
        {
            var document = new Document();
            document.Styles.Normal.Font.Name = "Arial";
            var table = document.AddSection().AddTable();
            for (int i = 0; i < 3; i++) table.AddColumn("100pt");
            table.AddRow(); table.AddRow();
            table.Borders.Width = Unit.FromPoint(1);
            table[0, 0].MergeRight = 1;
            var paragraph = table[0, 0].AddParagraph("Tall");
            for (int i = 0; i < 5; i++) { paragraph.AddLineBreak(); paragraph.AddText("Tall"); }
            if (thick)
            {
                table[1, 2].Borders.Top.Style = style;
                table[1, 2].Borders.Top.Width = Unit.FromPoint(width);
            }
            double? y = null;
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.DocumentRenderer.TableCellPlacement = (cell, context) =>
            {
                if (cell.Row!.Index == 1 && cell.Column!.Index == 0) y = context.GridRect.Y;
                return null;
            };
            renderer.RenderDocument();
            using var pdf = renderer.PdfDocument;
            y.Should().NotBeNull();
            return y!.Value;
        }
        Observe(true).Should().BeApproximately(Observe(false), .002,
            "the thick border is outside the tall merged cell's column span");
    }

    [Fact]
    public void ConnectedRowsMoveToTheNextPageWhenTheTouchingBandDoesNotFit()
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        var section = document.AddSection();
        section.PageSetup.PageHeight = Unit.FromPoint(120);
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromPoint(10);
        var preceding = section.AddParagraph("Before");
        preceding.Format.LineSpacingRule = LineSpacingRule.Exactly;
        preceding.Format.LineSpacing = Unit.FromPoint(20);
        var table = section.AddTable();
        table.AddColumn("100pt"); table.AddColumn("100pt");
        table.Borders.Width = Unit.FromPoint(1);
        table.Rows.Height = Unit.FromPoint(30);
        table.Rows.HeightRule = RowHeightRule.Exactly;
        table.AddRow(); table.AddRow();
        table[0, 0].MergeRight = 1;
        table.Rows[0].KeepWith = 1;
        table[1, 1].Borders.Top.Style = BorderStyle.Double;
        table[1, 1].Borders.Top.Width = Unit.FromPoint(10);
        table[1, 0].AddParagraph("Body");
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        renderer.PageCount.Should().Be(2,
            "the connected rows fit a fresh page but not the area after the paragraph once the whole band is reserved");
    }

    static double Render(BorderStyle style, double width, int thickColumn, bool merged, int mergeDown = 0, double spacing = 0, bool after = false)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        var table = document.AddSection().AddTable();
        table.AddColumn("100pt"); table.AddColumn("100pt");
        table.Borders.Width = Unit.FromPoint(1);
        table.CellSpacing = Unit.FromPoint(spacing);
        table.Rows.Height = Unit.FromPoint(30);
        table.Rows.HeightRule = RowHeightRule.Exactly;
        for (int i = 0; i < mergeDown + 3; i++) table.AddRow();
        if (merged) table[0, 0].MergeRight = 1;
        table[0, 0].MergeDown = mergeDown;
        if (!merged) table[0, 1].MergeDown = mergeDown;
        var followingRow = mergeDown + 1;
        table[followingRow, thickColumn].Borders.Top.Style = style;
        table[followingRow, thickColumn].Borders.Top.Width = Unit.FromPoint(width);
        table[followingRow, 0].AddParagraph("Body");
        double? y = null;
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.TableCellPlacement = (cell, context) =>
        {
            if (cell.Row!.Index == followingRow + (after ? 1 : 0) && cell.Column!.Index == 0) y = context.GridRect.Y;
            return null;
        };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        y.Should().NotBeNull();
        return y!.Value;
    }
}
