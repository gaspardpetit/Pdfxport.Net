// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using System.Globalization;
using FluentAssertions;
using MigraDoc.DocumentObjectModel;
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
public class ScriptFontScaleTests : IDisposable
{
    public ScriptFontScaleTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(true, .5)]
    [InlineData(false, .5)]
    [InlineData(true, .625)]
    [InlineData(false, .625)]
    [InlineData(true, .75)]
    [InlineData(false, .75)]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    public void PolicyControlsPaintedSizeAndFollowingTextAdvance(bool subscript, double scale)
    {
        var calls = new List<(double Size, bool Subscript)>();
        var result = Render(subscript, (font, sub) =>
        {
            calls.Add((font.Size, sub));
            return scale;
        });
        calls.Should().NotBeEmpty().And.OnlyContain(call => call.Size == 12 && call.Subscript == subscript);
        result.FontSizes.Should().Contain(12 * scale);
        var script = result.Runs.Single(run => run.Text == "script");
        var end = result.Runs.Single(run => run.Text == "END");
        (end.X - script.X).Should().BeApproximately(Measure("script") * scale, .003);
        if (scale == 1)
            script.Y.Should().BeApproximately(result.Runs.Single(run => run.Text == "BASE").Y, .003);
    }

    [Fact]
    public void OnePolicyCanChooseDifferentScalesForBothScriptKinds()
    {
        var document = Create();
        var paragraph = document.LastSection.AddParagraph("BASE");
        paragraph.AddFormattedText("S").Subscript = true;
        paragraph.AddFormattedText("U").Superscript = true;
        paragraph.AddText("END");
        var renderer = new PdfDocumentRenderer { Document = document };
        var seen = new HashSet<bool>();
        renderer.DocumentRenderer.ScriptFontScale = (font, sub) =>
        {
            font.Size.Should().Be(12);
            seen.Add(sub);
            return sub ? .5 : .75;
        };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        FontSizes(pdf.Pages[0]).Should().Contain(6).And.Contain(9).And.Contain(12);
        seen.Should().BeEquivalentTo(new[] { false, true });
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(true, 0.0)]
    [InlineData(false, 0.0)]
    [InlineData(true, -.5)]
    [InlineData(false, -.5)]
    [InlineData(true, 1.1)]
    [InlineData(false, 1.1)]
    [InlineData(true, double.NaN)]
    [InlineData(false, double.NaN)]
    [InlineData(true, double.PositiveInfinity)]
    [InlineData(false, double.PositiveInfinity)]
    [InlineData(true, double.NegativeInfinity)]
    [InlineData(false, double.NegativeInfinity)]
    public void NullOrInvalidScaleRetainsDefaultRendering(bool subscript, double? scale)
    {
        var expected = Render(subscript, null);
        var actual = Render(subscript, (_, _) => scale);
        actual.Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
    }

    [Fact]
    public void OrdinaryTextDoesNotInvokeScriptPolicy()
    {
        var document = Create();
        document.LastSection.AddParagraph("BASE");
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.ScriptFontScale = (_, _) => throw new InvalidOperationException("Not script text");
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        FontSizes(pdf.Pages[0]).Should().OnlyContain(size => size == 12);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LineFittingUsesTheSameScaleAsPainting(bool subscript)
    {
        var width = (2 * Measure("script") + Measure(" ")) * .625;
        var smaller = Render(subscript, (_, _) => .5, width: width, scriptOnly: true);
        var larger = Render(subscript, (_, _) => .75, width: width, scriptOnly: true);
        smaller.Runs.Select(run => run.Y).Distinct().Should().ContainSingle();
        larger.Runs.Select(run => run.Y).Distinct().Should().HaveCount(2);
        smaller.FontSizes.Should().OnlyContain(size => size == 6);
        larger.FontSizes.Should().OnlyContain(size => size == 9);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TabLeaderPolicyReceivesTheScaledScriptFont(bool subscript)
    {
        var document = Create();
        var paragraph = document.LastSection.AddParagraph("A");
        paragraph.Format.Font.Subscript = subscript;
        paragraph.Format.Font.Superscript = !subscript;
        paragraph.Format.TabStops.AddTabStop(Unit.FromPoint(80), TabAlignment.Right, TabLeader.Dots);
        paragraph.AddTab();
        paragraph.AddText("B");
        var renderer = new PdfDocumentRenderer { Document = document };
        var sizes = new List<double>();
        renderer.DocumentRenderer.ScriptFontScale = (_, _) => .5;
        renderer.DocumentRenderer.TabLeaderGridPitch = (_, _, font) => { sizes.Add(font.Size); return 5; };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        sizes.Should().NotBeEmpty().And.OnlyContain(size => size == 6);
        FontSizes(pdf.Pages[0]).Should().OnlyContain(size => size == 6);
    }

    [Theory]
    [InlineData(true, .5)]
    [InlineData(false, .5)]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    public void ShiftedScriptEnvelopeUsesThePaintedScale(bool subscript, double scale)
    {
        var result = Render(subscript, (_, _) => scale, shift: 30);
        var script = result.Runs.Single(run => run.Text == "script");
        var font = new XFont("Arial", 12);
        var descent = font.Size * font.Metrics.Descent / font.FontFamily.GetEmHeight(font.Style);
        (script.Y + scale * (font.GetHeight() - descent)).Should().BeLessThanOrEqualTo(result.Top + .003);
        (script.Y - scale * descent).Should().BeGreaterThanOrEqualTo(result.Top - result.Height - .003);
        result.FontSizes.Should().Contain(12 * scale);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void TrailingKerningUsesTheSelectedScriptScale(bool subscript, bool renderOnly)
    {
        var baseline = Render(subscript, (_, _) => .5);
        var adjusted = Render(subscript, (_, _) => .5, configure: renderer =>
        {
            if (renderOnly)
                renderer.RenderOnlyTrailingGlyphKerning = (_, word, _) => word == "script" ? 2.0 : null;
            else
                renderer.TrailingGlyphKerning = (_, word, _) => word == "script" ? 2.0 : null;
        });
        double Width(Result result)
        {
            result.Runs.First().Text.Should().Be("BASE");
            result.Runs.Last().Text.Should().Be("END");
            // The kerning paint path may split the script word's final glyph.
            return result.Runs.Last().X - result.Runs[1].X;
        }
        (Width(adjusted) - Width(baseline)).Should().BeApproximately(1, .003);
        adjusted.FontSizes.Should().Contain(6);
    }

    [Fact]
    public void PolicyCanQuantizeADerivedFontSize()
    {
        var result = Render(true, (font, _) =>
        {
            font.Size.Should().BeApproximately(13.2, .00001);
            var points = Math.Round(font.Size * .65 * 2, MidpointRounding.AwayFromZero) / 2;
            return points / font.Size;
        }, scriptSize: 13.2);
        result.FontSizes.Should().Contain(8.5);
        (result.Runs.Single(run => run.Text == "END").X - result.Runs.Single(run => run.Text == "script").X)
            .Should().BeApproximately(Measure("script", 13.2) * (8.5 / 13.2), .003);
    }

    static Document Create()
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        document.Styles.Normal.Font.Size = 12;
        document.AddSection();
        return document;
    }

    static Result Render(bool subscript, Func<XFont, bool, double?>? policy, double shift = 0,
        double? width = null, bool scriptOnly = false, Action<DocumentRenderer>? configure = null, double scriptSize = 12)
    {
        var document = Create();
        if (width.HasValue)
        {
            document.LastSection.PageSetup.PageWidth = Unit.FromPoint(width.Value + 40);
            document.LastSection.PageSetup.LeftMargin = document.LastSection.PageSetup.RightMargin = Unit.FromPoint(20);
        }
        var paragraph = document.LastSection.AddParagraph();
        if (scriptOnly)
        {
            paragraph.Format.Font.Subscript = subscript;
            paragraph.Format.Font.Superscript = !subscript;
            paragraph.AddText("script script");
        }
        else
        {
            paragraph.AddText("BASE");
            var script = paragraph.AddFormattedText("script");
            script.Font.Size = Unit.FromPoint(scriptSize);
            script.Subscript = subscript;
            script.Superscript = !subscript;
            script.Font.BaselineShift = Unit.FromPoint(shift);
            paragraph.AddText("END");
        }
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.ScriptFontScale = policy;
        configure?.Invoke(renderer.DocumentRenderer);
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        var area = renderer.DocumentRenderer.GetRenderInfoFromPage(1)!.Single().LayoutInfo.ContentArea;
        var runs = new List<(string Text, double X, double Y)>();
        var reader = PdfFileHelper.GetPageContentStreamEnumerator(pdf, 0).Text;
        while (reader.MoveAndGetNext(true, out var item)) runs.Add((item!.Text, item.X, item.Y));
        return new Result(pdf.Pages[0].Height.Point - area.Y.Point, area.Height.Point, runs, FontSizes(pdf.Pages[0]));
    }

    static double Measure(string text, double size = 12)
    {
        using var graphics = XGraphics.CreateMeasureContext(new XSize(100, 100), XGraphicsUnit.Point, XPageDirection.Downwards);
        return graphics.MeasureString(text, new XFont("Arial", size)).Width;
    }

    static double[] FontSizes(PdfSharp.Pdf.PdfPage page) => ContentReader.ReadContent(page).OfType<COperator>()
        .Where(op => op.OpCode.Name == "Tf")
        .Select(op => double.Parse(op.Operands[1].ToString()!, CultureInfo.InvariantCulture)).ToArray();

    sealed record Result(double Top, double Height, List<(string Text, double X, double Y)> Runs, double[] FontSizes);
}
