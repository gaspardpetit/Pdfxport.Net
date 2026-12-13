// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Fonts;
using PdfSharp.Quality;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class InlineImageCommonDescentTests : IDisposable
{
    const string Pixel = "base64:iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4//8/AwAI/AL+p5qgoAAAAABJRU5ErkJggg==";
    public InlineImageCommonDescentTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(false, LineSpacingRule.Single, 1, false, 8, 24)]
    [InlineData(true, LineSpacingRule.Single, 1, false, 8, 24)]
    [InlineData(false, LineSpacingRule.AtLeast, 1, false, 8, 24)]
    [InlineData(true, LineSpacingRule.AtLeast, 1, false, 8, 24)]
    [InlineData(false, LineSpacingRule.OnePtFive, 1.5, false, 8, 24)]
    [InlineData(true, LineSpacingRule.OnePtFive, 1.5, false, 8, 24)]
    [InlineData(false, LineSpacingRule.Double, 2, false, 8, 24)]
    [InlineData(true, LineSpacingRule.Double, 2, false, 8, 24)]
    [InlineData(false, LineSpacingRule.Multiple, 0.8, false, 8, 24)]
    [InlineData(true, LineSpacingRule.Multiple, 0.8, false, 8, 24)]
    [InlineData(false, LineSpacingRule.Multiple, 1.2, false, 8, 24)]
    [InlineData(true, LineSpacingRule.Multiple, 1.2, false, 8, 24)]
    [InlineData(false, LineSpacingRule.Exactly, 1, false, 8, 24)]
    [InlineData(true, LineSpacingRule.Exactly, 1, false, 8, 24)]
    [InlineData(false, LineSpacingRule.Single, 1, true, 8, 24)]
    [InlineData(true, LineSpacingRule.Single, 1, true, 8, 24)]
    [InlineData(false, LineSpacingRule.Single, 1, false, 24, 8)]
    [InlineData(true, LineSpacingRule.Single, 1, false, 24, 8)]
    public void InlinePictureStaysInsideTheNaturalLineBox(bool imageFirst, LineSpacingRule rule,
        double factor, bool occupiesDescent, int imageFontSize, int textFontSize)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        var paragraph = document.AddSection().AddParagraph();
        paragraph.Format.LineSpacingRule = rule;
        paragraph.Format.LineSpacing = Unit.FromPoint(rule == LineSpacingRule.Exactly ? 20 :
            rule == LineSpacingRule.AtLeast ? 1 : factor);
        void AddText() => paragraph.AddFormattedText("Text").Font.Size = Unit.FromPoint(textFontSize);
        void AddImage()
        {
            var run = paragraph.AddFormattedText("");
            run.Font.Size = Unit.FromPoint(imageFontSize);
            var image = run.AddImage(Pixel);
            image.Width = Unit.FromPoint(10);
            image.Height = Unit.FromPoint(50);
        }
        if (imageFirst) { AddImage(); AddText(); } else { AddText(); AddImage(); }
        double? imageY = null;
        var renderer = new PdfDocumentRenderer { Document = document };
        if (occupiesDescent) renderer.DocumentRenderer.InlineImageOccupiesDescent = _ => true;
        renderer.DocumentRenderer.InlineImageOverlay = (_, _, _, y, w, h) =>
        {
            imageY = y;
            w.Should().BeApproximately(10, .002);
            h.Should().BeApproximately(50, .002);
        };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        var info = renderer.DocumentRenderer.GetRenderInfoFromPage(1)!.OfType<ParagraphRenderInfo>().Single();
        imageY.Should().NotBeNull();
        if (rule == LineSpacingRule.Exactly)
            info.LayoutInfo.ContentArea.Height.Point.Should().BeApproximately(20, .002);
        else if (occupiesDescent)
            info.LayoutInfo.ContentArea.Height.Point.Should().BeApproximately(50, .002,
                "the explicit policy keeps the picture's descent inside its selected slot");
        else
        {
            imageY!.Value.Should().BeGreaterThanOrEqualTo(info.LayoutInfo.ContentArea.Y.Point - .002);
            // Compact multiples can intentionally overlap the following line;
            // other modes must contain the whole picture in the advance as well.
            if (factor >= 1)
                (imageY.Value + 50).Should().BeLessThanOrEqualTo(
                    info.LayoutInfo.ContentArea.Y.Point + info.LayoutInfo.ContentArea.Height.Point + .002);
        }
    }
    [Theory]
    [InlineData(LineSpacingRule.Single, 1, false)]
    [InlineData(LineSpacingRule.Double, 2, false)]
    [InlineData(LineSpacingRule.OnePtFive, 1.5, false)]
    [InlineData(LineSpacingRule.Multiple, 1.2, false)]
    [InlineData(LineSpacingRule.Multiple, .8, false)]
    [InlineData(LineSpacingRule.Exactly, 1, false)]
    [InlineData(LineSpacingRule.Double, 2, true)]
    [InlineData(LineSpacingRule.Multiple, 1.2, true)]
    public void ThreeRunPermutationsKeepTheSameAdvance(LineSpacingRule rule, double factor, bool minimumMetrics)
    {
        (double Height, double NextY, double ImageOffset) Render(string order)
        {
            var document = new Document();
            document.Styles.Normal.Font.Name = "Arial";
            var section = document.AddSection();
            var paragraph = section.AddParagraph();
            paragraph.Format.LineSpacingRule = rule;
            paragraph.Format.LineSpacing = Unit.FromPoint(rule == LineSpacingRule.Exactly ? 20 : factor);
            foreach (var item in order)
            {
                var run = paragraph.AddFormattedText("");
                run.Font.Size = Unit.FromPoint(item == '0' ? 8 : item == '1' ? 24 : 40);
                if (item == '0')
                {
                    var image = run.AddImage(Pixel);
                    image.Width = Unit.FromPoint(10);
                    image.Height = Unit.FromPoint(50);
                }
                else run.AddText("Text");
            }
            var following = section.AddParagraph("Following");
            double? imageY = null;
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.DocumentRenderer.InlineImageOverlay = (_, _, _, y, _, _) => imageY = y;
            if (minimumMetrics)
                renderer.DocumentRenderer.MinimumLineMetricsForFont = (_, font) =>
                    font.Size >= 40 ? (100, 40) : null;
            renderer.RenderDocument();
            using var pdf = renderer.PdfDocument;
            var infos = renderer.DocumentRenderer.GetRenderInfoFromPage(1)!;
            var box = infos.Single(i => ReferenceEquals(i.DocumentObject, paragraph)).LayoutInfo.ContentArea;
            imageY.Should().NotBeNull();
            return (box.Height.Point,
                infos.Single(i => ReferenceEquals(i.DocumentObject, following)).LayoutInfo.ContentArea.Y.Point,
                imageY!.Value - box.Y.Point);
        }
        var expected = Render("210");
        foreach (var order in new[] { "012", "021", "102", "120", "201" })
        {
            var actual = Render(order);
            actual.Height.Should().BeApproximately(expected.Height, .002, "run order {0}", order);
            actual.NextY.Should().BeApproximately(expected.NextY, .002, "run order {0}", order);
            actual.ImageOffset.Should().BeApproximately(expected.ImageOffset, .002, "run order {0}", order);
        }
    }

}
