// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.IO;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Fonts;
using PdfSharp.Quality;
using PdfSharp.TestHelper;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class PatternBorderComparisonWidthTests : IDisposable
{
    public PatternBorderComparisonWidthTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    public static IEnumerable<object[]> BoundaryCases =>
        from style in new[] { BorderStyle.Wave, BorderStyle.DoubleWave, BorderStyle.DashDotStroked }
        from stacked in new[] { false, true }
        from patternFirst in new[] { false, true }
        select new object[] { style, stacked, patternFirst };

    [Theory]
    [MemberData(nameof(BoundaryCases))]
    public void NominalComparisonMatchesAManuallyResolvedSingleBorder(BorderStyle style, bool stacked, bool patternFirst)
    {
        var seen = false;
        var actual = Render(Create(style, stacked, patternFirst), (candidate, nominal, band) =>
        {
            candidate.Should().Be(style);
            nominal.Should().Be(1);
            band.Should().Be(4);
            seen = true;
            return nominal;
        });
        seen.Should().BeTrue();
        actual.Should().Be(Render(Create(style, stacked, patternFirst, resolvedPattern: false)));
        actual.Should().NotBe(Render(Create(style, stacked, patternFirst)));
    }

    [Theory]
    [MemberData(nameof(BoundaryCases))]
    public void MergedOwnersUseTheSameComparisonPolicy(BorderStyle style, bool stacked, bool patternFirst)
    {
        var actual = Render(Create(style, stacked, patternFirst, merged: true), (_, nominal, _) => nominal);
        actual.Should().Be(Render(Create(style, stacked, patternFirst, resolvedPattern: false, merged: true)));
        actual.Should().NotBe(Render(Create(style, stacked, patternFirst, merged: true)));
    }

    [Theory]
    [MemberData(nameof(BoundaryCases))]
    public void EqualComparisonWidthsKeepTheFirstBoundaryOwner(BorderStyle style, bool stacked, bool patternFirst)
    {
        Render(Create(style, stacked, patternFirst), (_, _, _) => 2)
            .Should().Be(Render(Create(style, stacked, patternFirst, resolvedPattern: patternFirst)));
    }

    [Theory]
    [InlineData(BorderStyle.Wave)]
    [InlineData(BorderStyle.DoubleWave)]
    [InlineData(BorderStyle.DashDotStroked)]
    public void ComparisonScoreDoesNotBecomePaintOrLayoutWidth(BorderStyle style)
    {
        Render(Create(style, false, true), (_, _, _) => 9999)
            .Should().Be(Render(Create(style, false, true)));
        Render(Create(style, false, true), (_, _, band) => band)
            .Should().Be(Render(Create(style, false, true)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void NullOrInvalidScoresKeepTheOccupiedBandRule(int mode)
    {
        foreach (var style in new[] { BorderStyle.Wave, BorderStyle.DoubleWave, BorderStyle.DashDotStroked })
            Render(Create(style, false, true), (_, _, _) => mode switch
            {
                0 => null,
                1 => 0,
                2 => -1,
                3 => double.NaN,
                4 => double.PositiveInfinity,
                _ => double.NegativeInfinity
            }).Should().Be(Render(Create(style, false, true)));
    }

    [Theory]
    [InlineData(BorderStyle.Single)]
    [InlineData(BorderStyle.Double)]
    [InlineData(BorderStyle.Triple)]
    [InlineData(BorderStyle.ThinThickSmallGap)]
    [InlineData(BorderStyle.Emboss3D)]
    [InlineData(BorderStyle.Engrave3D)]
    public void OtherCandidateStylesDoNotInvokeTheSelector(BorderStyle style)
    {
        Render(Create(style, false, true), (_, _, _) => throw new InvalidOperationException())
            .Should().Be(Render(Create(style, false, true)));
    }

    [Theory]
    [InlineData(BorderStyle.Double)]
    [InlineData(BorderStyle.Emboss3D)]
    [InlineData(BorderStyle.DashDotStroked)]
    public void NonSingleOpponentsDoNotInvokeTheSelector(BorderStyle opposing)
    {
        Render(Create(BorderStyle.Wave, false, true, opposing: opposing),
            (_, _, _) => throw new InvalidOperationException())
            .Should().Be(Render(Create(BorderStyle.Wave, false, true, opposing: opposing)));
    }

    [Theory]
    [InlineData(BorderStyle.Wave)]
    [InlineData(BorderStyle.DoubleWave)]
    [InlineData(BorderStyle.DashDotStroked)]
    public void SpacedCellsKeepIndependentBordersWithoutInvokingTheSelector(BorderStyle style)
    {
        Render(Create(style, false, true, spacing: 4), (_, _, _) => throw new InvalidOperationException())
            .Should().Be(Render(Create(style, false, true, spacing: 4)));
    }

    [Theory]
    [InlineData(BorderStyle.Wave)]
    [InlineData(BorderStyle.DoubleWave)]
    [InlineData(BorderStyle.DashDotStroked)]
    public void RepeatedHeadersUseTheSelectedBoundaryWinner(BorderStyle style)
    {
        Document Build(bool resolved)
        {
            var document = new Document();
            document.Styles.Normal.Font.Name = "Arial";
            var section = document.AddSection();
            section.PageSetup.PageHeight = Unit.FromPoint(140);
            section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromPoint(20);
            var table = section.AddTable();
            table.Borders.Visible = false;
            table.AddColumn(Unit.FromPoint(100));
            for (var index = 0; index < 9; index++)
            {
                var row = table.AddRow();
                row.Height = Unit.FromPoint(index == 0 ? 20 : 30);
                row.HeightRule = RowHeightRule.AtLeast;
                row[0].AddParagraph(index == 0 ? "Heading" : "Body" + index);
                var edge = index == 0 ? row[0].Borders.Bottom : row[0].Borders.Top;
                edge.Visible = true;
                edge.Style = index == 0 && !resolved ? style : BorderStyle.Single;
                edge.Width = Unit.FromPoint(index == 0 && !resolved ? 1 : 2);
                edge.Color = index == 0 && !resolved ? Colors.Red : Colors.Blue;
            }
            table.Rows[0].HeadingFormat = true;
            return document;
        }
        var actual = Render(Build(false), (_, nominal, _) => nominal);
        actual.Should().Contain("---PAGE---");
        actual.Should().Be(Render(Build(true)));
        actual.Should().NotBe(Render(Build(false)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PolicyCanBeReappliedAfterCloneOrDdl(bool serialize)
    {
        var document = Create(BorderStyle.DashDotStroked, true, false);
        var copy = serialize ? DdlReader.DocumentFromString(DdlWriter.WriteToString(document))! : document.Clone();
        Render(copy, (_, nominal, _) => nominal)
            .Should().Be(Render(Create(BorderStyle.DashDotStroked, true, false, resolvedPattern: false)));
    }

    [Fact]
    public void PoliciesDoNotLeakBetweenRenderers()
    {
        var native = Render(Create(BorderStyle.Wave, false, true));
        Render(Create(BorderStyle.Wave, false, true), (_, nominal, _) => nominal).Should().NotBe(native);
        Render(Create(BorderStyle.Wave, false, true)).Should().Be(native);
    }

    static Document Create(BorderStyle pattern, bool stacked, bool patternFirst,
        bool? resolvedPattern = null, double spacing = 0, BorderStyle opposing = BorderStyle.Single, bool merged = false)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        document.Styles.Normal.Font.Size = 10;
        var section = document.AddSection();
        var table = section.AddTable();
        table.Borders.Visible = false;
        table.CellSpacing = Unit.FromPoint(spacing);
        var columns = stacked ? 1 : merged ? 3 : 2;
        var rows = stacked ? merged ? 3 : 2 : 1;
        for (var col = 0; col < columns; col++) table.AddColumn(Unit.FromPoint(80));
        for (var row = 0; row < rows; row++)
        {
            var cells = table.AddRow();
            cells.Height = Unit.FromPoint(30);
            cells.HeightRule = RowHeightRule.AtLeast;
            for (var col = 0; col < columns; col++) cells[col].AddParagraph("Alpha Beta");
        }
        if (merged)
        {
            if (stacked) table[0, 0].MergeDown = 1;
            else table[0, 0].MergeRight = 1;
        }
        var first = stacked ? table[0, 0].Borders.Bottom : table[0, 0].Borders.Right;
        var neighbor = merged ? 2 : 1;
        var second = stacked ? table[neighbor, 0].Borders.Top : table[0, neighbor].Borders.Left;
        Set(first, resolvedPattern ?? patternFirst);
        Set(second, resolvedPattern ?? !patternFirst);
        return document;

        void Set(Border border, bool isPattern)
        {
            border.Visible = true;
            border.Style = isPattern ? pattern : opposing;
            border.Width = Unit.FromPoint(isPattern ? 1 : 2);
            border.Color = isPattern ? Colors.Red : Colors.Blue;
        }
    }

    static string Render(Document document, Func<BorderStyle, double, double, double?>? selector = null)
    {
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.TableWaveBorderProfile = (style, _) => style == BorderStyle.Wave
            ? WaveBorderProfile.Create(4, .28, 1.45, 2)
            : WaveBorderProfile.Create(4, .28, 1.45, 1.4, 1.1);
        renderer.DocumentRenderer.TableHatchBorderProfile = (_, _) => HatchBorderProfile.Create(4, .35, .35, 3.84);
        renderer.DocumentRenderer.TablePatternBorderComparisonWidth = selector;
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        return string.Join("\n---PAGE---\n", Enumerable.Range(0, pdf.PageCount)
            .Select(page => PdfFileHelper.GetPageContentStream(pdf, page)));
    }
}
