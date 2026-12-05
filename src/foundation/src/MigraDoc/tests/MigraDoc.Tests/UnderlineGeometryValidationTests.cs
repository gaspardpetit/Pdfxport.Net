// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Fonts;
using PdfSharp.Quality;
using PdfSharp.TestHelper;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class UnderlineGeometryValidationTests : IDisposable
{
    public UnderlineGeometryValidationTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(-1, .3)]
    [InlineData(double.NaN, .3)]
    [InlineData(double.PositiveInfinity, .3)]
    [InlineData(double.NegativeInfinity, .3)]
    [InlineData(double.MaxValue, .3)]
    [InlineData(.025, double.NaN)]
    [InlineData(.025, double.PositiveInfinity)]
    [InlineData(.025, double.NegativeInfinity)]
    [InlineData(.025, double.MaxValue)]
    public void InvalidGeometryFallsBackAsAWhole(double widthFactor, double offsetFactor)
    {
        foreach (var metrics in new[] { false, true })
        foreach (var style in new[] { Underline.Single, Underline.Double, Underline.Thick, Underline.Wavy })
            Render((widthFactor, offsetFactor), metrics, style).Should().Be(Render(null, metrics, style));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.MaxValue)]
    public void InvalidGlobalStrokeFactorRetainsDefault(double value)
    {
        foreach (var mixed in new[] { false, true })
            Render(null, globalWidth: value, mixedFonts: mixed).Should().Be(Render(null, mixedFonts: mixed));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.MaxValue)]
    public void InvalidGlobalOffsetFactorRetainsDefault(double value)
        => Render(null, globalOffset: value).Should().Be(Render(null));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThickStrokeMultiplierMustNotOverflow(bool global)
    {
        const double factor = double.MaxValue / 16;
        var actual = global ? Render(null, style: Underline.Thick, globalWidth: factor)
            : Render((factor, .3), style: Underline.Thick);
        actual.Should().Be(Render(null, style: Underline.Thick));
    }

    [Fact]
    public void ValidPerFontGeometryStillOverridesInvalidGlobalFactors()
        => Render((.025, .3), globalWidth: double.NaN, globalOffset: double.PositiveInfinity)
            .Should().Be(Render((.025, .3)));

    [Fact]
    public void PointOffsetStillOverridesAnInvalidGlobalOffset()
        => Render(null, globalOffset: double.PositiveInfinity, pointOffset: 3)
            .Should().Be(Render(null, pointOffset: 3));

    [Fact]
    public void ZeroStrokeFactorStillSelectsAHairline()
    {
        Render((0, .3)).Should().Contain("0 w");
        Render(null, globalWidth: 0).Should().Contain("0 w");
    }

    [Fact]
    public void FiniteNegativeOffsetsRemainSupported()
    {
        Render((.025, -.3)).Should().NotBe(Render((.025, .3)));
        Render(null, globalOffset: -.3).Should().NotBe(Render(null, globalOffset: .3));
    }

    static string Render((double StrokeWidthFactor, double VerticalOffsetFactor)? geometry,
        bool metrics = false, Underline style = Underline.Single,
        double? globalWidth = null, double? globalOffset = null, double? pointOffset = null,
        bool mixedFonts = false)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        document.Styles.Normal.Font.Size = 12;
        var paragraph = document.AddSection().AddParagraph();
        paragraph.Format.Font.Underline = style;
        if (mixedFonts)
        {
            paragraph.AddFormattedText("Large").Font.Size = 24;
            paragraph.AddText(" small");
        }
        else
            paragraph.AddText("underlined");
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.UseFontUnderlineMetrics = metrics;
        renderer.DocumentRenderer.UnderlineStrokeWidthFactor = globalWidth;
        renderer.DocumentRenderer.UnderlineVerticalOffsetFactor = globalOffset;
        renderer.DocumentRenderer.UnderlineGeometry = _ => geometry;
        renderer.DocumentRenderer.UnderlineBaselineOffset = _ => pointOffset;
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        return PdfFileHelper.GetPageContentStream(pdf, 0);
    }
}
