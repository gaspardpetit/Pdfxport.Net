// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Shapes;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Quality;
using PdfSharp.TestHelper;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class InlineImageBaselineShiftTests : IDisposable
{
    const string Pixel = "base64:iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4//8/AwAI/AL+p5qgoAAAAABJRU5ErkJggg==";

    public InlineImageBaselineShiftTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(LineSpacingRule.Single, -30)]
    [InlineData(LineSpacingRule.Single, 30)]
    [InlineData(LineSpacingRule.Exactly, -30)]
    [InlineData(LineSpacingRule.Exactly, 30)]
    [InlineData(LineSpacingRule.AtLeast, -30)]
    [InlineData(LineSpacingRule.AtLeast, 30)]
    [InlineData(LineSpacingRule.Multiple, -30)]
    [InlineData(LineSpacingRule.Multiple, 30)]
    public void PolicyMatchesExplicitImageRunShift(LineSpacingRule rule, double shift)
    {
        // Before text, after text, and an image-only paragraph exercise the
        // different baseline/descent owners without changing image dimensions.
        for (int location = 0; location < 3; location++)
        {
            var expected = Render(fontShift: shift, rule: rule, location: location);
            var actual = Render(policyShift: shift, rule: rule, location: location);
            actual.Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
            actual.Frames[0].Width.Should().BeApproximately(20, .002);
            actual.Frames[0].Height.Should().BeApproximately(40, .002);
        }
    }

    [Theory]
    [InlineData(-6)]
    [InlineData(6)]
    [InlineData(-30)]
    [InlineData(30)]
    public void MetricExclusionPreservesLayoutAndMovesOnlyTheSelectedImage(double shift)
    {
        var baseline = Render(include: false);
        var actual = Render(policyShift: shift, include: false);
        actual.Height.Should().BeApproximately(baseline.Height, .002);
        actual.Text.Should().Equal(baseline.Text);
        actual.Frames[0].Y.Should().BeApproximately(baseline.Frames[0].Y - shift, .002);
        actual.Frames[1].Should().Be(baseline.Frames[1]);
    }

    [Theory]
    [InlineData(-30)]
    [InlineData(30)]
    public void ExactLineHeightStaysFixedWhileImageMoves(double shift)
    {
        var baseline = Render(rule: LineSpacingRule.Exactly);
        var actual = Render(policyShift: shift, rule: LineSpacingRule.Exactly);
        actual.Height.Should().BeApproximately(100, .002);
        actual.Text.Should().Equal(baseline.Text);
        actual.Frames[0].Y.Should().BeApproximately(baseline.Frames[0].Y - shift, .002);
    }

    [Theory]
    [InlineData(LineSpacingRule.Single)]
    [InlineData(LineSpacingRule.Exactly)]
    [InlineData(LineSpacingRule.AtLeast)]
    [InlineData(LineSpacingRule.Multiple)]
    public void PolicyIsAdditiveToContainingFontShift(LineSpacingRule rule)
    {
        Render(fontShift: 3, policyShift: 5, rule: rule).Should().BeEquivalentTo(
            Render(fontShift: 8, rule: rule), options => options.WithStrictOrdering());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void NullZeroOrNonfiniteResultsPreserveDefault(double? shift)
    {
        Render(policyShift: shift).Should().BeEquivalentTo(Render(configurePolicy: false), options => options.WithStrictOrdering());
    }

    [Theory]
    [InlineData(-6)]
    [InlineData(6)]
    public void PaintOnlyOffsetRemainsIndependentOfBaselineShift(double shift)
    {
        var baseline = Render(policyShift: shift);
        var actual = Render(policyShift: shift, paintOffset: 7);
        actual.Height.Should().BeApproximately(baseline.Height, .002);
        actual.Text.Should().Equal(baseline.Text);
        actual.Frames[0].Y.Should().BeApproximately(baseline.Frames[0].Y + 7, .002);
        actual.Frames[1].Should().Be(baseline.Frames[1]);
    }

    [Theory]
    [InlineData(-30)]
    [InlineData(30)]
    public void ShiftUsesLayoutHeightAndEffectExtents(double shift)
    {
        Render(policyShift: shift, customize: true).Should().BeEquivalentTo(
            Render(fontShift: shift, customize: true), options => options.WithStrictOrdering());
    }

    [Theory]
    [InlineData(-30)]
    [InlineData(30)]
    public void MissingImagePlaceholderUsesTheSameShift(double shift)
    {
        Render(policyShift: shift, missing: true).Should().BeEquivalentTo(
            Render(fontShift: shift, missing: true), options => options.WithStrictOrdering());
    }

    [Theory]
    [InlineData(-60, false)]
    [InlineData(30, false)]
    [InlineData(-60, true)]
    [InlineData(30, true)]
    public void ShiftedEnvelopeControlsPageFitLikeAnExplicitRunShift(double shift, bool include)
    {
        var expected = RenderPaged(false);
        var actual = RenderPaged(true);
        actual.Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
        actual.Pages.Should().Be(include ? 2 : 1);

        (int Pages, (string Text, int Page, double Y)[] Text) RenderPaged(bool policy)
        {
            var document = Create();
            var section = document.LastSection;
            section.PageSetup.PageHeight = Unit.FromPoint(180);
            section.PageSetup.TopMargin = Unit.FromPoint(20);
            section.PageSetup.BottomMargin = Unit.FromPoint(20);
            var before = section.AddParagraph("BEFORE");
            before.Format.LineSpacingRule = LineSpacingRule.Exactly;
            before.Format.LineSpacing = Unit.FromPoint(80);
            var paragraph = section.AddParagraph();
            paragraph.AddText("IMAGE");
            var run = paragraph.AddFormattedText();
            run.Font.BaselineShift = Unit.FromPoint(policy ? 0 : shift);
            var image = run.AddImage(Pixel);
            image.Width = Unit.FromPoint(20);
            image.Height = Unit.FromPoint(40);
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.DocumentRenderer.IncludeBaselineShiftInLineMetrics = include;
            if (policy) renderer.DocumentRenderer.InlineImageBaselineShift = _ => shift;
            renderer.RenderDocument();
            using var pdf = renderer.PdfDocument;
            var text = new List<(string Text, int Page, double Y)>();
            for (int page = 0; page < pdf.PageCount; page++)
            {
                var reader = PdfFileHelper.GetPageContentStreamEnumerator(pdf, page).Text;
                while (reader.MoveAndGetNext(true, out var item)) text.Add((item!.Text, page, item.Y));
            }
            return (pdf.PageCount, text.ToArray());
        }
    }

    [Fact]
    public void OrdinaryTextDoesNotInvokeImagePolicy()
    {
        var document = Create();
        document.LastSection.AddParagraph("ordinary");
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.InlineImageBaselineShift = _ => throw new InvalidOperationException("Not an image");
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        pdf.PageCount.Should().Be(1);
    }

    static Document Create()
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        document.Styles.Normal.Font.Size = 12;
        document.AddSection();
        return document;
    }

    static Result Render(double fontShift = 0, double? policyShift = null,
        LineSpacingRule rule = LineSpacingRule.Single, int location = 0,
        bool include = true, double paintOffset = 0, bool customize = false,
        bool configurePolicy = true, bool missing = false)
    {
        var document = Create();
        var paragraph = document.LastSection.AddParagraph();
        paragraph.Format.LineSpacingRule = rule;
        if (rule is LineSpacingRule.Exactly or LineSpacingRule.AtLeast)
            paragraph.Format.LineSpacing = Unit.FromPoint(100);
        if (rule == LineSpacingRule.Multiple) paragraph.Format.LineSpacing = Unit.FromPoint(1.5);
        if (location == 1) paragraph.AddText("BEFORE");
        var run = paragraph.AddFormattedText();
        run.Font.BaselineShift = Unit.FromPoint(fontShift);
        var image = run.AddImage(missing ? "missing-baseline-shift-test.png" : Pixel);
        image.Width = Unit.FromPoint(20);
        image.Height = Unit.FromPoint(40);
        if (location == 0) paragraph.AddText("AFTER");
        // An unselected image verifies callback selection and per-image isolation.
        var other = paragraph.AddImage(Pixel);
        other.Width = Unit.FromPoint(8);
        other.Height = Unit.FromPoint(8);
        document.LastSection.AddParagraph("FOLLOWING");
        var renderer = new PdfDocumentRenderer { Document = document };
        var calls = 0;
        if (configurePolicy) renderer.DocumentRenderer.InlineImageBaselineShift = actual =>
        {
            actual.Should().BeOneOf(image, other);
            calls++;
            return ReferenceEquals(actual, image) ? policyShift : null;
        };
        renderer.DocumentRenderer.IncludeBaselineShiftInLineMetrics = include;
        renderer.DocumentRenderer.InlineImageVerticalOffset = actual => ReferenceEquals(actual, image) ? paintOffset : null;
        if (customize)
        {
            renderer.DocumentRenderer.InlineImageLayoutHeight = actual => ReferenceEquals(actual, image) ? 24 : null;
            renderer.DocumentRenderer.InlineImageEffectExtent = actual => ReferenceEquals(actual, image) ? (2, 3, 4, 5) : null;
        }
        var frames = new List<XRect>();
        renderer.DocumentRenderer.ImagePaintRectangle = (_, rect) => { frames.Add(rect); return rect; };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        if (configurePolicy) calls.Should().BeGreaterThan(0);
        frames.Should().HaveCount(2);
        var area = renderer.DocumentRenderer.GetRenderInfoFromPage(1)![0].LayoutInfo.ContentArea;
        var text = new List<(string Text, double X, double Y)>();
        var reader = PdfFileHelper.GetPageContentStreamEnumerator(pdf, 0).Text;
        while (reader.MoveAndGetNext(true, out var item)) text.Add((item!.Text, item.X, item.Y));
        return new Result(area.Height.Point, frames.ToArray(), text.ToArray());
    }

    sealed record Result(double Height, XRect[] Frames, (string Text, double X, double Y)[] Text);
}
