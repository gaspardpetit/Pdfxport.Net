// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using System.Globalization;
using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.IO;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Quality;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class HatchBorderProfileTests : IDisposable
{
    public HatchBorderProfileTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    static HatchBorderProfile Twice() => HatchBorderProfile.Create(2, .7, .35, 7.68);

    public static IEnumerable<object[]> GeometryCases =>
        from scenario in new[] { "single", "grid", "spaced", "partial", "merged", "fragment", "competition", "diagonal" }
        from width in new[] { .25, 3.0 }
        select new object[] { scenario, width };

    [Theory]
    [MemberData(nameof(GeometryCases))]
    public void SelectedGeometryMatchesEquivalentNativeBorders(string scenario, double width)
    {
        var actual = Render(Create(scenario, width), (style, nominal) =>
        {
            style.Should().Be(BorderStyle.DashDotStroked);
            nominal.Should().Be(width);
            return Twice();
        });
        actual.Should().Equal(Render(Create(scenario, width * 2)));
        actual.Should().NotEqual(Render(Create(scenario, width)));
    }

    [Theory]
    [InlineData(.25)]
    [InlineData(3)]
    public void BandSelectionChangesTheWidthAvailableForText(double width)
    {
        using var measure = XGraphics.CreateMeasureContext(new XSize(300, 300),
            XGraphicsUnit.Point, XPageDirection.Downwards);
        var textWidth = measure.MeasureString("Alpha Beta", new XFont("Arial", 10)).Width;
        double Height(double nominal, bool selected)
        {
            var document = Create("single", nominal);
            var table = document.LastSection.Elements.OfType<Table>().Single();
            table.LeftPadding = table.RightPadding = Unit.FromPoint(0);
            table.Columns[0].Width = Unit.FromPoint(textWidth + width * 1.5);
            var renderer = new PdfDocumentRenderer { Document = document };
            if (selected) renderer.DocumentRenderer.TableHatchBorderProfile = (_, _) => Twice();
            renderer.RenderDocument();
            using var pdf = renderer.PdfDocument;
            var format = (TableFormatInfo)renderer.DocumentRenderer.GetRenderInfoFromPage(1)!.Single().FormatInfo;
            return format.FormattedCells![table[0, 0]].ContentHeight.Point;
        }
        var expected = Height(width * 2, false);
        expected.Should().BeGreaterThan(Height(width, false));
        Height(width, true).Should().BeApproximately(expected, .001);
    }

    [Theory]
    [InlineData(.25)]
    [InlineData(3)]
    public void MinimumPenWidthIsInAbsolutePoints(double width)
    {
        var actual = Render(Create("partial", width), (_, _) => HatchBorderProfile.Create(1, .01, .6, 3.84));
        var expected = Render(Create("partial", width));
        actual.Where(op => !op.EndsWith(" w", StringComparison.Ordinal)).Should()
            .Equal(expected.Where(op => !op.EndsWith(" w", StringComparison.Ordinal)));
        PenWidths(actual).Should().NotBeEmpty().And.OnlyContain(value => Math.Abs(value - .6) < .00001);
    }

    [Fact]
    public void ZeroMinimumAllowsTheSelectedRelativePenWidth()
    {
        var actual = Render(Create("partial", .25), (_, _) => HatchBorderProfile.Create(1, .4, 0, 3.84));
        PenWidths(actual).Should().NotBeEmpty().And.OnlyContain(value => Math.Abs(value - .1) < .00001);
    }

    [Fact]
    public void TheNativeMinimumSlotSpacingIsRetained()
    {
        Render(Create("partial", .25), (_, _) => HatchBorderProfile.Create(1, .35, .35, double.Epsilon))
            .Should().Equal(Render(Create("partial", .25)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void NullDefaultAndExplicitNativeProfilesKeepNativeOutput(int mode)
    {
        Render(Create("grid", 3), (_, _) => mode switch
        {
            0 => null,
            1 => default(HatchBorderProfile),
            _ => HatchBorderProfile.Create(1, .35, .35, 3.84)
        }).Should().Equal(Render(Create("grid", 3)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void UnrepresentableScaledDimensionsKeepNativeOutput(int mode)
    {
        var width = mode >= 3 ? .1 : 3;
        Render(Create("partial", width), (_, _) => mode switch
        {
            0 => HatchBorderProfile.Create(double.MaxValue, .35, .35, 3.84),
            1 => HatchBorderProfile.Create(1, double.MaxValue, 0, 3.84),
            2 => HatchBorderProfile.Create(1, .35, .35, double.MaxValue),
            3 => HatchBorderProfile.Create(double.Epsilon, .35, .35, 3.84),
            _ => HatchBorderProfile.Create(1, double.Epsilon, 0, 3.84)
        }).Should().Equal(Render(Create("partial", width)));
    }

    [Theory]
    [InlineData(BorderStyle.Single)]
    [InlineData(BorderStyle.Double)]
    [InlineData(BorderStyle.Triple)]
    [InlineData(BorderStyle.ThinThickSmallGap)]
    [InlineData(BorderStyle.Wave)]
    [InlineData(BorderStyle.DoubleWave)]
    [InlineData(BorderStyle.Emboss3D)]
    [InlineData(BorderStyle.Engrave3D)]
    public void OtherStylesDoNotInvokeTheSelector(BorderStyle style)
    {
        var document = Create("single", 3);
        document.LastSection.Elements.OfType<Table>().Single().Borders.Style = style;
        var copy = document.Clone();
        Render(document, (_, _) => throw new InvalidOperationException()).Should().Equal(Render(copy));
    }

    [Fact]
    public void HatchSelectionDoesNotInvokeOtherSelectors()
    {
        Render(Create("grid", 3), (_, _) => Twice(), rejectOtherSelectors: true)
            .Should().Equal(Render(Create("grid", 6)));
    }

    [Fact]
    public void ParagraphBordersDoNotUseTheTableSelector()
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        var paragraph = document.AddSection().AddParagraph("Text");
        paragraph.Format.Borders.Visible = true;
        paragraph.Format.Borders.Style = BorderStyle.DashDotStroked;
        paragraph.Format.Borders.Width = Unit.FromPoint(3);
        var copy = document.Clone();
        Render(document, (_, _) => throw new InvalidOperationException()).Should().Equal(Render(copy));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PolicyCanBeReappliedAfterCloneOrDdl(bool serialize)
    {
        var document = Create("grid", 3);
        var copy = serialize ? DdlReader.DocumentFromString(DdlWriter.WriteToString(document))! : document.Clone();
        Render(copy, (_, _) => Twice()).Should().Equal(Render(Create("grid", 6)));
    }

    [Fact]
    public void PoliciesDoNotLeakBetweenRenderers()
    {
        var native = Render(Create("grid", 3));
        Render(Create("grid", 3), (_, _) => Twice()).Should().NotEqual(native);
        Render(Create("grid", 3)).Should().Equal(native);
    }

    [Theory]
    [InlineData(0, .35, .35, 3.84)]
    [InlineData(-1, .35, .35, 3.84)]
    [InlineData(double.NaN, .35, .35, 3.84)]
    [InlineData(double.PositiveInfinity, .35, .35, 3.84)]
    [InlineData(1, 0, .35, 3.84)]
    [InlineData(1, -1, .35, 3.84)]
    [InlineData(1, double.NaN, .35, 3.84)]
    [InlineData(1, double.PositiveInfinity, .35, 3.84)]
    [InlineData(1, .35, -1, 3.84)]
    [InlineData(1, .35, double.NaN, 3.84)]
    [InlineData(1, .35, double.PositiveInfinity, 3.84)]
    [InlineData(1, .35, .35, 0)]
    [InlineData(1, .35, .35, -1)]
    [InlineData(1, .35, .35, double.NaN)]
    [InlineData(1, .35, .35, double.PositiveInfinity)]
    public void FactoryRejectsInvalidDimensions(double band, double stroke, double minimum, double pitch)
    {
        Action create = () => HatchBorderProfile.Create(band, stroke, minimum, pitch);
        create.Should().Throw<ArgumentOutOfRangeException>();
    }

    static IEnumerable<double> PenWidths(IEnumerable<string> ops) => ops
        .Where(op => op.EndsWith(" w", StringComparison.Ordinal))
        .Select(op => double.Parse(op.Substring(0, op.Length - 2), CultureInfo.InvariantCulture));

    static Document Create(string scenario, double width)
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
        var count = scenario is "single" or "partial" or "diagonal" ? 1 : 2;
        for (var col = 0; col < count; col++) table.AddColumn(Unit.FromPoint(100));
        table.Borders.Visible = true;
        table.Borders.Style = BorderStyle.DashDotStroked;
        table.Borders.Width = Unit.FromPoint(width);
        table.Borders.Color = Colors.Red;
        if (scenario == "spaced") table.CellSpacing = Unit.FromPoint(4);
        for (var row = 0; row < (scenario == "fragment" ? 10 : count); row++)
        {
            var cells = table.AddRow();
            cells.Height = Unit.FromPoint(25);
            cells.HeightRule = RowHeightRule.AtLeast;
            for (var col = 0; col < count; col++) cells[col].AddParagraph("Alpha Beta");
        }
        if (scenario == "partial") table.Borders.Top.Visible = table.Borders.Bottom.Visible = table.Borders.Right.Visible = false;
        if (scenario == "competition")
        {
            table[0, 1].Borders.Left.Style = BorderStyle.Single;
            table[0, 1].Borders.Left.Width = Unit.FromPoint(4.5);
            table[0, 1].Borders.Left.Color = Colors.Blue;
        }
        if (scenario == "merged") table[0, 0].MergeRight = 1;
        if (scenario == "fragment") table.Rows[0].HeadingFormat = true;
        if (scenario == "diagonal")
        {
            var diagonal = table[0, 0].Borders.DiagonalDown;
            diagonal.Visible = true;
            diagonal.Style = BorderStyle.Single;
            diagonal.Width = Unit.FromPoint(2);
        }
        return document;
    }

    static string[] Render(Document document, Func<BorderStyle, double, HatchBorderProfile?>? selector = null,
        bool rejectOtherSelectors = false)
    {
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.TableHatchBorderProfile = selector;
        if (rejectOtherSelectors)
        {
            renderer.DocumentRenderer.TableCompoundBorderRailProfile = (_, _) => throw new InvalidOperationException();
            renderer.DocumentRenderer.TableThreeDimensionalBorderRailProfile = (_, _) => throw new InvalidOperationException();
            renderer.DocumentRenderer.TableWaveBorderProfile = (_, _) => throw new InvalidOperationException();
        }
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        return Enumerable.Range(0, pdf.PageCount).SelectMany(page =>
            new[] { "PAGE" }.Concat(ContentReader.ReadContent(pdf.Pages[page]).OfType<COperator>()
                .Select(op => string.Join(" ", op.Operands.Select(value => value.ToString())
                    .Concat(new[] { op.OpCode.Name }))))).ToArray();
    }
}
