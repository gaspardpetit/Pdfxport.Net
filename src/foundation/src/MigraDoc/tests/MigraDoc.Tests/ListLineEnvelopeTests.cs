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
public class ListLineEnvelopeTests : IDisposable
{
    public ListLineEnvelopeTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(ListType.NumberList1, -.01)]
    [InlineData(ListType.NumberList1, .01)]
    [InlineData(ListType.NumberList1, 1)]
    [InlineData(ListType.NumberList1, 6)]
    [InlineData(ListType.NumberList2, -.01)]
    [InlineData(ListType.NumberList2, .01)]
    [InlineData(ListType.NumberList2, 1)]
    [InlineData(ListType.NumberList2, 6)]
    public void AListSymbolDoesNotAddASecondDescentToShiftedText(ListType list, double shift)
    {
        Render(list, 0).Should().BeApproximately(Render(null, 0), .002);
        Render(list, shift).Should().BeApproximately(Render(null, shift), .002,
            "the same-size list symbol must not introduce extra descent when a text run is shifted");
    }

    static double Render(ListType? list, double shift)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        document.Styles.Normal.Font.Size = 12;
        var paragraph = document.AddSection().AddParagraph();
        if (list is { } selected) paragraph.Format.ListInfo.ListType = selected;
        paragraph.AddFormattedText("Shifted").Font.BaselineShift = Unit.FromPoint(shift);
        paragraph.AddText(" baseline");
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.IncludeBaselineShiftInLineMetrics = true;
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        return renderer.DocumentRenderer.GetRenderInfoFromPage(1)!
            .OfType<ParagraphRenderInfo>().Single().LayoutInfo.ContentArea.Height.Point;
    }
}
