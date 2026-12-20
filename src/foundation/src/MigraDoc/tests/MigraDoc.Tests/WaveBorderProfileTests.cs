// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using System.Globalization;
using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.IO;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Fonts;
using PdfSharp.Drawing;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Quality;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class WaveBorderProfileTests : IDisposable
{
    public WaveBorderProfileTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    public static IEnumerable<object[]> GeometryCases =>
        from style in new[] { BorderStyle.Wave, BorderStyle.DoubleWave }
        from scenario in new[] { "single", "grid", "spaced", "partial", "merged", "fragment", "competition" }
        select new object[] { style, scenario };

    static WaveBorderProfile Twice(BorderStyle style) => style == BorderStyle.Wave
        ? WaveBorderProfile.Create(2, .56, 2.9, 1)
        : WaveBorderProfile.Create(5, .56, 2.9, 1.4, 2.2);

    [Theory]
    [MemberData(nameof(GeometryCases))]
    public void ProfilesMatchEquivalentNativeGeometryAndLayout(BorderStyle style, string scenario)
    {
        // At these widths the native pen is .25pt for both documents, so
        // doubling the relative profile must match all native PDF operators.
        var actual = Render(Create(style, scenario, .25), (s, w) =>
        {
            s.Should().Be(style);
            w.Should().Be(.25);
            return Twice(s);
        });
        actual.Should().Equal(Render(Create(style, scenario, .5)));
        actual.Should().NotEqual(Render(Create(style, scenario, .25)));
    }

    [Theory]
    [InlineData(BorderStyle.Wave)]
    [InlineData(BorderStyle.DoubleWave)]
    public void SelectedBandChangesTheWidthAvailableForText(BorderStyle style)
    {
        using var measure = XGraphics.CreateMeasureContext(new XSize(300, 300),
            XGraphicsUnit.Point, XPageDirection.Downwards);
        var textWidth = measure.MeasureString("Alpha Beta", new XFont("Arial", 10)).Width;
        var nominalBand = .25 * BorderStyleDescriptor.For(style).BandMultiplier;
        double Height(double width, bool selected)
        {
            var document = Create(style, "single", width);
            var table = document.LastSection.Elements.OfType<Table>().Single();
            table.LeftPadding = table.RightPadding = Unit.FromPoint(0);
            table.Columns[0].Width = Unit.FromPoint(textWidth + nominalBand * 1.5);
            var renderer = new PdfDocumentRenderer { Document = document };
            if (selected) renderer.DocumentRenderer.TableWaveBorderProfile = (s, _) => Twice(s);
            renderer.RenderDocument();
            using var pdf = renderer.PdfDocument;
            var format = (TableFormatInfo)renderer.DocumentRenderer.GetRenderInfoFromPage(1)!.Single().FormatInfo;
            return format.FormattedCells![table[0, 0]].ContentHeight.Point;
        }
        var reference = Height(.5, false);
        reference.Should().BeGreaterThan(Height(.25, false));
        Height(.25, true).Should().BeApproximately(reference, .001);
    }

    [Theory]
    [InlineData(BorderStyle.Wave)]
    [InlineData(BorderStyle.DoubleWave)]
    public void LargeBordersRetainNativePenWhileUsingSelectedCoordinates(BorderStyle style)
    {
        var actual = Render(Create(style, "partial", 3), (s, _) => Twice(s));
        var expected = Render(Create(style, "partial", 6));
        actual.Where(op => !op.EndsWith(" w", StringComparison.Ordinal)).Should()
            .Equal(expected.Where(op => !op.EndsWith(" w", StringComparison.Ordinal)));
        actual.Where(op => op.EndsWith(" w", StringComparison.Ordinal))
            .Select(op => double.Parse(op.Substring(0, op.Length - 2), CultureInfo.InvariantCulture))
            .Should().NotBeEmpty().And.OnlyContain(width => Math.Abs(width - .54) < .00001);
    }

    [Theory]
    [InlineData(BorderStyle.Wave)]
    [InlineData(BorderStyle.DoubleWave)]
    public void ExplicitNativeProfileAndNullSelectionPreserveOutput(BorderStyle style)
    {
        var expected = Render(Create(style, "grid", 3));
        Render(Create(style, "grid", 3), (_, _) => null).Should().Equal(expected);
        Render(Create(style, "grid", 3), (s, _) => s == BorderStyle.Wave
            ? WaveBorderProfile.Create(1, .28, 1.45, .5)
            : WaveBorderProfile.Create(2.5, .28, 1.45, .7, 1.1)).Should().Equal(expected);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void DefaultOrUnrepresentableProfilesUseNativeGeometry(int mode)
    {
        var width = mode == 4 ? .1 : 3;
        Render(Create(BorderStyle.Wave, "partial", width), (_, _) => mode switch
        {
            0 => default(WaveBorderProfile),
            1 => WaveBorderProfile.Create(double.MaxValue, .28, 1.45, 0),
            2 => WaveBorderProfile.Create(1, double.MaxValue, 1.45, .5),
            3 => WaveBorderProfile.Create(1, .28, double.MaxValue, .5),
            _ => WaveBorderProfile.Create(double.Epsilon, 0, 1, 0)
        }).Should().Equal(Render(Create(BorderStyle.Wave, "partial", width)));
    }

    [Fact]
    public void RepeatPitchHasANativeMinimumAndSingleWavesIgnoreRailSpacing()
    {
        Render(Create(BorderStyle.Wave, "partial", .25), (_, _) =>
            WaveBorderProfile.Create(1, .28, double.Epsilon, .5, .4))
            .Should().Equal(Render(Create(BorderStyle.Wave, "partial", .25)));
    }

    [Theory]
    [InlineData(BorderStyle.Single)]
    [InlineData(BorderStyle.ThinThickSmallGap)]
    [InlineData(BorderStyle.Double)]
    [InlineData(BorderStyle.Triple)]
    [InlineData(BorderStyle.Emboss3D)]
    [InlineData(BorderStyle.DashDotStroked)]
    public void OtherStylesDoNotInvokeTheSelector(BorderStyle style)
    {
        Render(Create(style, "single", 3), (_, _) => throw new InvalidOperationException())
            .Should().Equal(Render(Create(style, "single", 3)));
    }

    [Theory]
    [InlineData(BorderStyle.Wave)]
    [InlineData(BorderStyle.DoubleWave)]
    public void WaveSelectionDoesNotInvokeOtherProfileSelectors(BorderStyle style)
    {
        Render(Create(style, "grid", .25), (s, _) => Twice(s), rejectOtherSelectors: true)
            .Should().Equal(Render(Create(style, "grid", .5)));
    }

    [Fact]
    public void ParagraphBordersDoNotUseTheTableSelector()
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        var paragraph = document.AddSection().AddParagraph("Text");
        paragraph.Format.Borders.Style = BorderStyle.Wave;
        paragraph.Format.Borders.Width = Unit.FromPoint(3);
        paragraph.Format.Borders.Visible = true;
        var copy = document.Clone();
        Render(document, (_, _) => throw new InvalidOperationException()).Should().Equal(Render(copy));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PolicyCanBeReappliedAfterCloneOrDdl(bool serialize)
    {
        var document = Create(BorderStyle.DoubleWave, "grid", .25);
        var copy = serialize ? DdlReader.DocumentFromString(DdlWriter.WriteToString(document))! : document.Clone();
        Render(copy, (s, _) => Twice(s)).Should().Equal(Render(Create(BorderStyle.DoubleWave, "grid", .5)));
    }

    [Fact]
    public void PoliciesDoNotLeakBetweenRenderers()
    {
        var native = Render(Create(BorderStyle.Wave, "grid", 3));
        Render(Create(BorderStyle.Wave, "grid", 3), (s, _) => Twice(s)).Should().NotEqual(native);
        Render(Create(BorderStyle.Wave, "grid", 3)).Should().Equal(native);
    }

    [Theory]
    [InlineData(0, .28, 1, .5, 0)]
    [InlineData(-1, .28, 1, 0, 0)]
    [InlineData(double.NaN, .28, 1, .5, 0)]
    [InlineData(double.PositiveInfinity, .28, 1, .5, 0)]
    [InlineData(1, -.1, 1, .5, 0)]
    [InlineData(1, double.NaN, 1, .5, 0)]
    [InlineData(1, double.PositiveInfinity, 1, .5, 0)]
    [InlineData(1, .28, 0, .5, 0)]
    [InlineData(1, .28, double.NaN, .5, 0)]
    [InlineData(1, .28, double.PositiveInfinity, .5, 0)]
    [InlineData(1, .28, 1, -.1, 0)]
    [InlineData(1, .28, 1, double.NaN, 0)]
    [InlineData(1, .28, 1, .5, -.1)]
    [InlineData(1, .28, 1, .5, double.PositiveInfinity)]
    public void FactoryRejectsInvalidDimensions(double band, double amplitude, double pitch, double center, double spacing)
    {
        Action create = () => WaveBorderProfile.Create(band, amplitude, pitch, center, spacing);
        create.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void FactoryRejectsRailCentersOutsideTheBand()
    {
        Action center = () => WaveBorderProfile.Create(1, .28, 1, 2);
        Action second = () => WaveBorderProfile.Create(1, .28, 1, .5, 1);
        center.Should().Throw<ArgumentException>();
        second.Should().Throw<ArgumentException>();
    }

    static Document Create(BorderStyle style, string scenario, double width)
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
        for (var col = 0; col < count; col++) table.AddColumn(Unit.FromPoint(100));
        table.Borders.Visible = true;
        table.Borders.Style = style;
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
            table[0, 1].Borders.Left.Width = Unit.FromPoint(style == BorderStyle.Wave ? .4 : 1);
            table[0, 1].Borders.Left.Color = Colors.Blue;
        }
        if (scenario == "merged") table[0, 0].MergeRight = 1;
        if (scenario == "fragment") table.Rows[0].HeadingFormat = true;
        return document;
    }

    static string[] Render(Document document, Func<BorderStyle, double, WaveBorderProfile?>? selector = null,
        bool rejectOtherSelectors = false)
    {
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.TableWaveBorderProfile = selector;
        if (rejectOtherSelectors)
        {
            renderer.DocumentRenderer.TableCompoundBorderRailProfile = (_, _) => throw new InvalidOperationException();
            renderer.DocumentRenderer.TableThreeDimensionalBorderRailProfile = (_, _) => throw new InvalidOperationException();
        }
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        return Enumerable.Range(0, pdf.PageCount).SelectMany(page =>
            new[] { "PAGE" }.Concat(ContentReader.ReadContent(pdf.Pages[page])
                .OfType<COperator>().Select(op => string.Join(" ",
                    op.Operands.Select(value => value.ToString()).Concat(new[] { op.OpCode.Name })))))
            .ToArray();
    }
}
