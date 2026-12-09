// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.
using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Quality;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class MixedFontEnvelopeTests : IDisposable
{
    public MixedFontEnvelopeTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    static double Descent(XFont font) => font.Metrics.Descent * font.Size / font.FontFamily.GetEmHeight(font.Style);

    [Theory]
    [InlineData(LineSpacingRule.Single, 1, false)]
    [InlineData(LineSpacingRule.Single, 1, true)]
    [InlineData(LineSpacingRule.AtLeast, 1, false)]
    [InlineData(LineSpacingRule.AtLeast, 1, true)]
    [InlineData(LineSpacingRule.OnePtFive, 1.5, false)]
    [InlineData(LineSpacingRule.OnePtFive, 1.5, true)]
    [InlineData(LineSpacingRule.Double, 2, false)]
    [InlineData(LineSpacingRule.Double, 2, true)]
    [InlineData(LineSpacingRule.Multiple, .8, false)]
    [InlineData(LineSpacingRule.Multiple, .8, true)]
    [InlineData(LineSpacingRule.Multiple, 1.2, false)]
    [InlineData(LineSpacingRule.Multiple, 1.2, true)]
    [InlineData(LineSpacingRule.Exactly, 1, false)]
    [InlineData(LineSpacingRule.Exactly, 1, true)]
    public void NaturalTextEnvelopeIsIndependentOfRunOrder(LineSpacingRule rule, double factor, bool reverse)
    {
        var fonts = new[] { "Arial", "Times New Roman", "Courier New" }
            .SelectMany(name => Enumerable.Range(8, 17).Select(size => new XFont(name, size))).ToArray();
        var pair = (from first in fonts from second in fonts
            let h = Math.Max(first.GetHeight(), second.GetHeight())
            let d = Math.Max(Descent(first), Descent(second))
            let a = Math.Max(first.GetHeight() - Descent(first),
                second.GetHeight() - Descent(second))
            where a + d > h + .01
            orderby a + d - h descending
            select (First: first, Second: second, Height: a + d)).First();
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        var paragraph = document.AddSection().AddParagraph();
        paragraph.Format.LineSpacingRule = rule;
        paragraph.Format.LineSpacing = Unit.FromPoint(rule == LineSpacingRule.Exactly ? 8 :
            rule == LineSpacingRule.AtLeast ? 1 : factor);
        foreach (var font in reverse ? new[] { pair.Second, pair.First } : new[] { pair.First, pair.Second })
        {
            var run = paragraph.AddFormattedText("Ag");
            run.Font.Name = font.Name;
            run.Font.Size = Unit.FromPoint(font.Size);
        }
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        var info = renderer.DocumentRenderer.GetRenderInfoFromPage(1)!.OfType<ParagraphRenderInfo>().Single();
        info.LayoutInfo.ContentArea.Height.Point.Should().BeApproximately(
            rule == LineSpacingRule.Exactly ? 8 : pair.Height * factor, .002);
    }
}
