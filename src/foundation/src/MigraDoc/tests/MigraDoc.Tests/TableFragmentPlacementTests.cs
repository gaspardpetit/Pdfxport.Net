// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Quality;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class TableFragmentPlacementTests : IDisposable
{
    public TableFragmentPlacementTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Fact]
    public void SingleFragmentReportsTheEntireBodyInterval()
    {
        var (document, table) = Create(3);
        var (samples, pages) = Observe(document);
        pages.Should().Be(1);
        samples.Should().HaveCount(6);
        samples.Should().OnlyContain(sample => sample.Context.FragmentStartRowIndex == 0 &&
            sample.Context.FragmentEndRowIndex == 2 && !sample.Context.IsContinuation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void PaginationReportsBodyBoundsAndRepeatedHeaderContext(int headers)
    {
        var (document, table) = Create(headers + 5);
        for (int row = 0; row < headers; row++)
        {
            table.Rows[row].Height = Unit.FromPoint(10);
            table.Rows[row].HeadingFormat = true;
        }
        var (samples, pages) = Observe(document);
        var capacity = (120 - 10 * headers) / 40;
        var fragments = (5 + capacity - 1) / capacity;
        pages.Should().Be(fragments);
        for (int fragment = 0; fragment < fragments; fragment++)
        {
            var start = headers + fragment * capacity;
            var end = Math.Min(table.Rows.Count - 1, start + capacity - 1);
            var current = samples.Where(sample => sample.Context.FragmentStartRowIndex == start).ToArray();
            current.Should().HaveCount((end - start + 1 + headers) * 2);
            current.Should().OnlyContain(sample => sample.Context.FragmentEndRowIndex == end &&
                sample.Context.IsContinuation == (fragment > 0));
            current.Select(sample => sample.Row).Distinct().OrderBy(row => row).Should()
                .Equal(Enumerable.Range(0, headers).Concat(Enumerable.Range(start, end - start + 1)));
        }
    }

    [Fact]
    public void LaterColumnOnSamePageIsAContinuation()
    {
        var (document, _) = Create(6);
        document.LastSection.PageSetup.ColumnCount = 2;
        document.LastSection.PageSetup.ColumnSpacing = Unit.FromPoint(20);
        var (samples, pages) = Observe(document);
        pages.Should().Be(1);
        samples.Where(sample => sample.Row < 3).Should().OnlyContain(sample =>
            sample.Context.FragmentStartRowIndex == 0 && sample.Context.FragmentEndRowIndex == 2 && !sample.Context.IsContinuation);
        samples.Where(sample => sample.Row >= 3).Should().OnlyContain(sample =>
            sample.Context.FragmentStartRowIndex == 3 && sample.Context.FragmentEndRowIndex == 5 && sample.Context.IsContinuation);
        samples.Should().HaveCount(12);
    }

    [Fact]
    public void MovingFirstFragmentToAnotherPageDoesNotMakeItAContinuation()
    {
        var (document, _) = Create(1, precedingParagraph: true);
        var (samples, pages) = Observe(document);
        pages.Should().Be(2);
        samples.Should().HaveCount(2);
        samples.Should().OnlyContain(sample => sample.Context.FragmentStartRowIndex == 0 &&
            sample.Context.FragmentEndRowIndex == 0 && !sample.Context.IsContinuation);
    }

    [Fact]
    public void RowBoundsRespectConnectedVerticalMerges()
    {
        var (document, table) = Create(6);
        table.Rows.Height = Unit.FromPoint(30);
        table[2, 0].MergeDown = 2;
        var (samples, pages) = Observe(document);
        pages.Should().Be(2);
        samples.Where(sample => sample.Row < 2).Should().OnlyContain(sample =>
            sample.Context.FragmentStartRowIndex == 0 && sample.Context.FragmentEndRowIndex == 1 && !sample.Context.IsContinuation);
        samples.Where(sample => sample.Row >= 2).Should().OnlyContain(sample =>
            sample.Context.FragmentStartRowIndex == 2 && sample.Context.FragmentEndRowIndex == 5 && sample.Context.IsContinuation);
        samples.Should().HaveCount(10);
    }

    [Fact]
    public void AllHeadingRowsUseTheBodyIntervalWhenHeadingRepetitionIsDisabled()
    {
        var (document, table) = Create(2);
        foreach (Row row in table.Rows) row.HeadingFormat = true;
        var (samples, pages) = Observe(document);
        pages.Should().Be(1);
        samples.Should().HaveCount(4);
        samples.Should().OnlyContain(sample => sample.Context.FragmentStartRowIndex == 0 &&
            sample.Context.FragmentEndRowIndex == 1 && !sample.Context.IsContinuation);
    }

    [Fact]
    public void ExistingConstructorAndDeconstructionRemainAvailable()
    {
        var rect = new XRect(1, 2, 3, 4);
        var context = new TableCellPlacementContext(rect, rect, 1, 2, 3, 4, 5, 6, 7, 8, 9);
        var (grid, paint, width, pitch, topBand, bottomBand, left, right, top, bottom, padding) = context;
        grid.Should().Be(rect); paint.Should().Be(rect);
        new[] { width, pitch, topBand, bottomBand, left, right, top, bottom, padding }
            .Should().Equal(1, 2, 3, 4, 5, 6, 7, 8, 9);
        context.FragmentStartRowIndex.Should().Be(0);
        context.FragmentEndRowIndex.Should().Be(0);
        context.IsContinuation.Should().BeFalse();
        var enriched = context with { FragmentStartRowIndex = 2, FragmentEndRowIndex = 4, IsContinuation = true };
        enriched.FragmentStartRowIndex.Should().Be(2);
        enriched.FragmentEndRowIndex.Should().Be(4);
        enriched.IsContinuation.Should().BeTrue();
    }

    static (Document Document, Table Table) Create(int rows, bool precedingParagraph = false)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        document.Styles.Normal.Font.Size = 8;
        var section = document.AddSection();
        section.PageSetup.PageHeight = Unit.FromPoint(160);
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromPoint(20);
        if (precedingParagraph)
        {
            var paragraph = section.AddParagraph("Before");
            paragraph.Format.LineSpacingRule = LineSpacingRule.Exactly;
            paragraph.Format.LineSpacing = Unit.FromPoint(100);
        }
        var table = section.AddTable();
        table.AddColumn(Unit.FromPoint(30));
        table.AddColumn(Unit.FromPoint(30));
        for (int row = 0; row < rows; row++) table.AddRow();
        table.Rows.Height = Unit.FromPoint(40);
        table.Rows.HeightRule = RowHeightRule.Exactly;
        table.Borders.Visible = false;
        return (document, table);
    }

    static (List<(int Row, TableCellPlacementContext Context)> Samples, int Pages) Observe(Document document)
    {
        var result = new List<(int, TableCellPlacementContext)>();
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.TableCellPlacement = (cell, context) =>
        {
            result.Add((cell.Row!.Index, context));
            return null;
        };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        return (result, pdf.PageCount);
    }
}
