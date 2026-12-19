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
public class ThreeDimensionalBorderRailProfileTests : IDisposable
{
    public ThreeDimensionalBorderRailProfileTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }

    public void Dispose() => PdfSharpCore.ResetAll();

    public static IEnumerable<object[]> GeometryCases =>
        from style in new[] { BorderStyle.Emboss3D, BorderStyle.Engrave3D }
        from scenario in new[] { "single", "grid", "spaced", "partial", "merged", "fragment", "competition", "diagonal" }
        select new object[] { style, scenario };

    [Theory]
    [MemberData(nameof(GeometryCases))]
    public void SelectedBandsMatchEquivalentNativeGeometry(BorderStyle style, string scenario)
    {
        // Doubling all relative band widths at nominal width 3 must produce
        // the native three-band geometry at nominal width 6, including layout.
        var actual = Render(Create(style, scenario, 3), (_, width) =>
        {
            width.Should().Be(3);
            return BorderRailProfile.CreateThreeRail(.75, 2, 0);
        });
        actual.Should().Be(Render(Create(style, scenario, 6)));
        actual.Should().NotBe(Render(Create(style, scenario, 3)));
    }

    [Theory]
    [InlineData(BorderStyle.Emboss3D, .25)]
    [InlineData(BorderStyle.Engrave3D, .25)]
    [InlineData(BorderStyle.Emboss3D, 2)]
    [InlineData(BorderStyle.Engrave3D, 2)]
    public void SelectorReceivesStyleAndActualStrokeWidth(BorderStyle style, double width)
    {
        Render(Create(style, "grid", width), (receivedStyle, receivedWidth) =>
        {
            receivedStyle.Should().Be(style);
            receivedWidth.Should().Be(width);
            return BorderRailProfile.CreateThreeRail(.75, 2, 0);
        }).Should().Be(Render(Create(style, "grid", width * 2)));
    }

    [Fact]
    public void MixedStylesWithDifferentProfilesDoNotUseOneUniformProfile()
    {
        var actual = Create(BorderStyle.Emboss3D, "grid", 3);
        var expected = Create(BorderStyle.Emboss3D, "grid", 6);
        foreach (var document in new[] { actual, expected })
        {
            var top = Table(document)[0, 0].Borders.Top;
            top.Style = BorderStyle.Engrave3D;
            top.Width = Unit.FromPoint(3);
        }
        Render(actual, (style, _) => style == BorderStyle.Emboss3D
            ? BorderRailProfile.CreateThreeRail(.75, 2, 0) : null)
            .Should().Be(Render(expected));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void NullEmptyUnsupportedOrUnrepresentableProfilesKeepNativeBands(int mode)
    {
        var width = mode == 5 ? .1 : 3;
        Render(Create(BorderStyle.Emboss3D, "grid", width), (_, _) => mode switch
        {
            0 => null,
            1 => default(BorderRailProfile),
            2 => BorderRailProfile.CreateTwoRail(1, 1, 0),
            3 => BorderRailProfile.CreateThreeRail(1, 1, .5),
            4 => BorderRailProfile.CreateThreeRail(double.MaxValue / 4, double.MaxValue / 4, 0),
            _ => BorderRailProfile.CreateThreeRail(double.Epsilon, 1, 0)
        }).Should().Be(Render(Create(BorderStyle.Emboss3D, "grid", width)));
    }

    [Theory]
    [InlineData(BorderStyle.Single)]
    [InlineData(BorderStyle.Double)]
    [InlineData(BorderStyle.Triple)]
    [InlineData(BorderStyle.ThinThickSmallGap)]
    [InlineData(BorderStyle.Wave)]
    [InlineData(BorderStyle.DoubleWave)]
    [InlineData(BorderStyle.DashDotStroked)]
    public void OtherStylesDoNotInvokeTheThreeDimensionalSelector(BorderStyle style)
    {
        Render(Create(style, "single", 3), (_, _) => throw new InvalidOperationException())
            .Should().Be(Render(Create(style, "single", 3)));
    }

    [Fact]
    public void TheCompoundSelectorRemainsIndependent()
    {
        Render(Create(BorderStyle.Emboss3D, "grid", 3),
            (_, _) => BorderRailProfile.CreateThreeRail(.75, 2, 0),
            (_, _) => throw new InvalidOperationException())
            .Should().Be(Render(Create(BorderStyle.Emboss3D, "grid", 6)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PolicyCanBeReappliedAfterCloneOrDdlRoundTrip(bool serialize)
    {
        var document = Create(BorderStyle.Engrave3D, "spaced", 3);
        var copy = serialize ? DdlReader.DocumentFromString(DdlWriter.WriteToString(document))! : document.Clone();
        Render(copy, (_, _) => BorderRailProfile.CreateThreeRail(.75, 2, 0))
            .Should().Be(Render(Create(BorderStyle.Engrave3D, "spaced", 6)));
    }

    [Fact]
    public void PoliciesDoNotLeakAcrossRenderers()
    {
        var native = Render(Create(BorderStyle.Emboss3D, "grid", 3));
        var custom = Render(Create(BorderStyle.Emboss3D, "grid", 3),
            (_, _) => BorderRailProfile.CreateThreeRail(.75, 2, 0));
        custom.Should().NotBe(native);
        Render(Create(BorderStyle.Emboss3D, "grid", 3)).Should().Be(native);
    }

    static Table Table(Document document) => document.LastSection.Elements.OfType<Table>().Single();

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
        var count = scenario is "single" or "partial" or "diagonal" ? 1 : 2;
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
        if (scenario == "partial")
            table.Borders.Top.Visible = table.Borders.Bottom.Visible = table.Borders.Right.Visible = false;
        if (scenario == "competition")
        {
            table[0, 1].Borders.Left.Style = BorderStyle.Single;
            table[0, 1].Borders.Left.Width = Unit.FromPoint(7);
            table[0, 1].Borders.Left.Color = Colors.Blue;
        }
        if (scenario == "diagonal")
        {
            var diagonal = table[0, 0].Borders.DiagonalDown;
            diagonal.Visible = true;
            diagonal.Style = BorderStyle.Single;
            diagonal.Width = Unit.FromPoint(2);
        }
        if (scenario == "merged") table[0, 0].MergeRight = 1;
        if (scenario == "fragment") table.Rows[0].HeadingFormat = true;
        return document;
    }

    static string Render(Document document, Func<BorderStyle, double, BorderRailProfile?>? selector = null,
        Func<BorderStyle, double, BorderRailProfile?>? compound = null)
    {
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.TableThreeDimensionalBorderRailProfile = selector;
        renderer.DocumentRenderer.TableCompoundBorderRailProfile = compound;
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        return string.Join("\n---PAGE---\n", Enumerable.Range(0, pdf.PageCount)
            .Select(page => PdfFileHelper.GetPageContentStream(pdf, page)));
    }
}
