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
public class CompoundBorderRailProfileTests : IDisposable
{
    public CompoundBorderRailProfileTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }

    public void Dispose() => PdfSharpCore.ResetAll();

    [Fact]
    public void FactoriesExposeImmutableWidthsAndBand()
    {
        var two = BorderRailProfile.CreateTwoRail(2, .5, .25);
        two.Count.Should().Be(2);
        two.WidthAt(0).Should().Be(2);
        two.WidthAt(1).Should().Be(.5);
        two.Gap.Should().Be(.25);
        two.BandMultiplier.Should().Be(2.75);
        var three = BorderRailProfile.CreateThreeRail(.5, 2, .25);
        three.Count.Should().Be(3);
        three.WidthAt(2).Should().Be(.5);
        three.BandMultiplier.Should().Be(3.5);
        BorderRailProfile.CreateTwoRail(1, 2, 0).BandMultiplier.Should().Be(3);
        Action read = () => two.WidthAt(2);
        read.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(-1, 1, 1)]
    [InlineData(double.NaN, 1, 1)]
    [InlineData(double.PositiveInfinity, 1, 1)]
    [InlineData(1, 0, 1)]
    [InlineData(1, -1, 1)]
    [InlineData(1, double.NaN, 1)]
    [InlineData(1, double.PositiveInfinity, 1)]
    [InlineData(1, 1, -1)]
    [InlineData(1, 1, double.NaN)]
    [InlineData(1, 1, double.PositiveInfinity)]
    public void FactoriesRejectInvalidDimensions(double first, double middle, double gap)
    {
        Action two = () => BorderRailProfile.CreateTwoRail(first, middle, gap);
        Action three = () => BorderRailProfile.CreateThreeRail(first, middle, gap);
        two.Should().Throw<ArgumentOutOfRangeException>();
        three.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void FactoriesRejectAnOverflowingBand()
    {
        Action two = () => BorderRailProfile.CreateTwoRail(double.MaxValue, double.MaxValue, 1);
        Action three = () => BorderRailProfile.CreateThreeRail(double.MaxValue, 1, 0);
        two.Should().Throw<ArgumentException>();
        three.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(double.MaxValue, 0)]
    [InlineData(double.Epsilon, 0)]
    public void UnrepresentableScaledDimensionsRetainNativeGeometry(double width, double gap)
    {
        var document = Create("partial", BorderStyle.ThinThickSmallGap);
        document.LastSection.Elements.OfType<Table>().Single().Borders.Width = Unit.FromPoint(width == double.MaxValue ? 3 : .1);
        var control = document.Clone();
        Render(document, (_, _) => BorderRailProfile.CreateTwoRail(width, .1, gap))
            .Should().Be(Render(control));
    }

    [Theory]
    [InlineData("single", BorderStyle.ThinThickMediumGap)]
    [InlineData("grid", BorderStyle.ThinThickMediumGap)]
    [InlineData("spaced", BorderStyle.ThinThickMediumGap)]
    [InlineData("partial", BorderStyle.ThinThickMediumGap)]
    [InlineData("junction", BorderStyle.ThinThickMediumGap)]
    [InlineData("competition", BorderStyle.ThinThickLargeGap)]
    [InlineData("single", BorderStyle.ThinThickThinMediumGap)]
    [InlineData("grid", BorderStyle.ThinThickThinMediumGap)]
    [InlineData("spaced", BorderStyle.ThinThickThinMediumGap)]
    [InlineData("partial", BorderStyle.ThinThickThinMediumGap)]
    [InlineData("junction", BorderStyle.ThinThickThinMediumGap)]
    [InlineData("merged", BorderStyle.ThinThickThinMediumGap)]
    [InlineData("fragment", BorderStyle.ThinThickThinMediumGap)]
    public void SelectedProfileMatchesNativeGeometryAcrossLayoutAndPainting(string scenario, BorderStyle equivalent)
    {
        var profile = BorderStyleDescriptor.For(equivalent).Rails;
        var expected = Render(Create(scenario, equivalent));
        var actual = Render(Create(scenario, BorderStyle.ThinThickSmallGap), (_, _) => profile);
        actual.Should().Be(expected);
        // Ensure this is a meaningful override rather than equivalent defaults.
        actual.Should().NotBe(Render(Create(scenario, BorderStyle.ThinThickSmallGap)));
    }

    [Theory]
    [InlineData(.25)]
    [InlineData(2)]
    public void AThreeRailStyleCanUseTwoRailsAtDifferentNominalWidths(double width)
    {
        var actual = Create("grid", BorderStyle.ThinThickThinLargeGap);
        var expected = Create("grid", BorderStyle.ThickThinMediumGap);
        actual.LastSection.Elements.OfType<Table>().Single().Borders.Width = Unit.FromPoint(width);
        expected.LastSection.Elements.OfType<Table>().Single().Borders.Width = Unit.FromPoint(width);
        Render(actual, (_, suppliedWidth) =>
        {
            suppliedWidth.Should().Be(width);
            return BorderRailProfile.CreateTwoRail(.5, 1, .5);
        }).Should().Be(Render(expected));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NullOrEmptySelectionRetainsNativeGeometry(bool empty)
    {
        var expected = Render(Create("junction", BorderStyle.ThinThickSmallGap));
        Render(Create("junction", BorderStyle.ThinThickSmallGap),
            (_, _) => empty ? default(BorderRailProfile) : null).Should().Be(expected);
    }

    [Theory]
    [InlineData(BorderStyle.Double)]
    [InlineData(BorderStyle.Triple)]
    [InlineData(BorderStyle.Single)]
    [InlineData(BorderStyle.Wave)]
    [InlineData(BorderStyle.DoubleWave)]
    [InlineData(BorderStyle.DashDotStroked)]
    [InlineData(BorderStyle.Emboss3D)]
    public void UnrelatedStylesDoNotInvokeTheSelector(BorderStyle style)
    {
        Render(Create("single", style), (_, _) => throw new InvalidOperationException())
            .Should().Be(Render(Create("single", style)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RendererPolicyCanBeReappliedToClonedOrSerializedDocuments(bool serialize)
    {
        var document = Create("grid", BorderStyle.ThinThickSmallGap);
        var ddl = DdlWriter.WriteToString(document);
        var copy = serialize ? DdlReader.DocumentFromString(ddl)! : document.Clone();
        Func<BorderStyle, double, BorderRailProfile?> selector = (_, _) =>
            BorderRailProfile.CreateThreeRail(.5, 1, .25);
        Render(copy, selector).Should().Be(Render(document, selector));
    }

    [Fact]
    public void SelectorUsesActualStrokeWidthAndDoesNotLeakBetweenRenderers()
    {
        var seen = new HashSet<double>();
        Func<BorderStyle, double, BorderRailProfile?> selector = (style, width) =>
        {
            style.Should().Be(BorderStyle.ThinThickSmallGap);
            seen.Add(width);
            return BorderRailProfile.CreateTwoRail(1, .5, .5);
        };
        var selected = Render(Create("partial", BorderStyle.ThinThickSmallGap), selector);
        var native = Render(Create("partial", BorderStyle.ThinThickSmallGap));
        selected.Should().NotBe(native);
        Render(Create("partial", BorderStyle.ThinThickSmallGap), selector).Should().Be(selected);
        seen.Should().Contain(3);
    }

    static Document Create(string scenario, BorderStyle style)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        document.Styles.Normal.Font.Size = 10;
        var section = document.AddSection();
        section.PageSetup.PageWidth = Unit.FromPoint(300);
        section.PageSetup.PageHeight = Unit.FromPoint(scenario == "fragment" ? 160 : 400);
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromPoint(20);
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromPoint(20);
        var table = section.AddTable();
        var count = scenario is "single" or "partial" ? 1 : 2;
        for (var i = 0; i < count; i++) table.AddColumn(Unit.FromPoint(100));
        table.Borders.Visible = true;
        table.Borders.Style = style;
        table.Borders.Width = Unit.FromPoint(3);
        table.Borders.Color = Colors.Red;
        if (scenario == "spaced") table.CellSpacing = Unit.FromPoint(4);
        for (var row = 0; row < (scenario == "fragment" ? 10 : count); row++)
        {
            var cells = table.AddRow();
            cells.Height = Unit.FromPoint(25);
            cells.HeightRule = RowHeightRule.AtLeast;
            for (var col = 0; col < count; col++) cells[col].AddParagraph("Alpha Beta");
        }
        if (scenario == "partial")
        {
            table.Borders.Top.Visible = table.Borders.Bottom.Visible = table.Borders.Right.Visible = false;
        }
        if (scenario is "junction" or "competition")
        {
            table[0, 1].Borders.Left.Style = BorderStyle.Single;
            table[0, 1].Borders.Left.Width = Unit.FromPoint(scenario == "competition" ? 6 : 1);
            table[0, 1].Borders.Left.Color = Colors.Blue;
            table[1, 0].Borders.Top.Style = BorderStyle.Single;
            table[1, 0].Borders.Top.Width = Unit.FromPoint(1);
        }
        if (scenario == "merged") table[0, 0].MergeRight = 1;
        if (scenario == "fragment") table.Rows[0].HeadingFormat = true;
        return document;
    }

    static string Render(Document document, Func<BorderStyle, double, BorderRailProfile?>? selector = null)
    {
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.TableCompoundBorderRailProfile = selector;
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        return string.Join("\n---PAGE---\n", Enumerable.Range(0, pdf.PageCount)
            .Select(page => PdfFileHelper.GetPageContentStream(pdf, page)));
    }
}
