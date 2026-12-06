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
public class BlankPageHeaderFooterInspectionTests : IDisposable
{
    public BlankPageHeaderFooterInspectionTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void InsertedBlankPageHasNoHeaderOrFooter(bool evenStart, bool footer)
    {
        var (renderer, blank, _, _, _, _) = Create(evenStart);
        var infos = footer ? renderer.GetFooterRenderInfos(blank) : renderer.GetHeaderRenderInfos(blank);
        infos.Should().BeEmpty("section parity padding pages render neither headers nor footers");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AdjacentContentPagesKeepTheirSectionHeaderAndFooter(bool evenStart)
    {
        var (renderer, blank, firstHeader, firstFooter, lastHeader, lastFooter) = Create(evenStart);
        renderer.GetHeaderRenderInfos(1).Select(i => i.DocumentObject).Should().Contain(firstHeader);
        renderer.GetFooterRenderInfos(1).Select(i => i.DocumentObject).Should().Contain(firstFooter);
        renderer.GetHeaderRenderInfos(blank + 1).Select(i => i.DocumentObject).Should().Contain(lastHeader);
        renderer.GetFooterRenderInfos(blank + 1).Select(i => i.DocumentObject).Should().Contain(lastFooter);
    }

    static (DocumentRenderer Renderer, int Blank, Paragraph FirstHeader, Paragraph FirstFooter,
        Paragraph LastHeader, Paragraph LastFooter) Create(bool evenStart)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        var first = document.AddSection();
        var firstHeader = first.Headers.Primary.AddParagraph("FirstHeader");
        var firstFooter = first.Footers.Primary.AddParagraph("FirstFooter");
        first.AddParagraph("FirstBody");
        if (evenStart) { first.AddPageBreak(); first.AddParagraph("SecondBody"); }
        var second = document.AddSection();
        second.PageSetup.SectionStart = evenStart ? BreakType.BreakEvenPage : BreakType.BreakOddPage;
        var lastHeader = second.Headers.Primary.AddParagraph("LastHeader");
        var lastFooter = second.Footers.Primary.AddParagraph("LastFooter");
        second.AddParagraph("LastBody");
        var renderer = new DocumentRenderer(document);
        renderer.PrepareDocument();
        var blank = evenStart ? 3 : 2;
        renderer.FormattedDocument.PageCount.Should().Be(blank + 1);
        return (renderer, blank, firstHeader, firstFooter, lastHeader, lastFooter);
    }
}
