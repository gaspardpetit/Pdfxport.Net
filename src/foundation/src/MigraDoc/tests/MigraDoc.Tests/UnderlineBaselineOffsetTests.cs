// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using System.Globalization;
using FluentAssertions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Diagnostics;
using PdfSharp.Fonts;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Quality;
using PdfSharp.TestHelper;
using Xunit;

namespace MigraDoc.Tests;

[Collection("PDFsharp")]
public class UnderlineBaselineOffsetTests : IDisposable
{
    public UnderlineBaselineOffsetTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(-3, false, false)]
    [InlineData(0, false, false)]
    [InlineData(4, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, true)]
    public void OffsetMovesOnlyDecorationAndOverridesOtherOffsetPolicies(double offset, bool metrics, bool custom)
    {
        foreach (var style in new[] { Underline.Single, Underline.Double, Underline.Thick, Underline.Wavy })
        {
            var control = Render(_ => 0, style, metrics, custom);
            var actual = Render(_ => offset, style, metrics, custom);
            actual.Text.Should().Equal(control.Text);
            actual.Height.Should().Be(control.Height);
            actual.Widths.Should().Equal(control.Widths);
            actual.PathX.Should().Equal(control.PathX);
            actual.PathY.Should().HaveCount(control.PathY.Length);
            for (int i = 0; i < actual.PathY.Length; i++)
                actual.PathY[i].Should().BeApproximately(control.PathY[i] - offset, .002);
            if (style != Underline.Wavy)
                (actual.Text[0].Y - actual.PathY[0]).Should().BeApproximately(offset, .002);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void NullOrNonfiniteOffsetRetainsExistingGeometry(double? value)
    {
        foreach (var metrics in new[] { false, true })
        foreach (var custom in new[] { false, true })
            Render(_ => value, metrics: metrics, custom: custom).Should().BeEquivalentTo(
                Render(null, metrics: metrics, custom: custom));
    }

    [Fact]
    public void SelectedOffsetsSplitEqualPensAndKeepEachSegmentsPosition()
    {
        var actual = Render(font => font.Size.Point == 12 ? 2 : 5, custom: true, mixed: true);
        actual.PathY.Should().HaveCount(4); // Move/line coordinates for each stroke.
        (actual.Text[0].Y - actual.PathY[0]).Should().BeApproximately(2, .002);
        (actual.Text[1].Y - actual.PathY[2]).Should().BeApproximately(5, .002);
        actual.PathX[1].Should().BeApproximately(actual.PathX[2], .002);
    }

    [Theory]
    [InlineData(-30)]
    [InlineData(30)]
    public void OffsetIsMeasuredFromTheShiftedGlyphBaseline(double shift)
    {
        var actual = Render(_ => 3, fontShift: shift);
        (actual.Text[0].Y - actual.PathY[0]).Should().BeApproximately(3, .002);
        var control = Render(_ => 3);
        actual.PathY[0].Should().BeApproximately(control.PathY[0] + shift, .002);
    }

    [Fact]
    public void PlainTextDoesNotInvokePolicy()
        => Render(_ => throw new InvalidOperationException("Not underlined"), style: Underline.None);

    [Fact]
    public void WordUnderlineDoesNotInvokePolicyForSpaces()
    {
        var calls = 0;
        var result = Render(_ => { calls++; return 3; }, style: Underline.Words, words: true);
        calls.Should().Be(2);
        result.PathY.Should().HaveCount(4);
    }

    static Result Render(Func<Font, double?>? policy, Underline style = Underline.Single,
        bool metrics = false, bool custom = false, bool mixed = false,
        double fontShift = 0, bool words = false)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        document.Styles.Normal.Font.Size = 12;
        var paragraph = document.AddSection().AddParagraph();
        paragraph.Format.LineSpacingRule = LineSpacingRule.Exactly;
        paragraph.Format.LineSpacing = Unit.FromPoint(100);
        var first = paragraph.AddFormattedText(words ? "First Last" : "First");
        first.Underline = style;
        first.Font.BaselineShift = Unit.FromPoint(fontShift);
        if (mixed)
        {
            var last = paragraph.AddFormattedText("Last");
            last.Font.Size = 24;
            last.Underline = style;
        }
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.UseFontUnderlineMetrics = metrics;
        renderer.DocumentRenderer.UnderlineVerticalOffsetFactor = .8;
        if (custom) renderer.DocumentRenderer.UnderlineGeometry = font => (1 / font.Size.Point, .5);
        renderer.DocumentRenderer.DoubleUnderlineSeparation = _ => 3;
        renderer.DocumentRenderer.WavyUnderlineGeometry = _ => (.7, 1.2);
        if (policy != null) renderer.DocumentRenderer.UnderlineBaselineOffset = font =>
        {
            font.Name.Should().Be("Arial");
            return policy(font);
        };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        var ops = ContentReader.ReadContent(pdf.Pages[0]).OfType<COperator>().ToArray();
        var pathOps = ops.Where(op => op.OpCode.Name is "m" or "l" or "c").ToArray();
        var pathX = pathOps.SelectMany(op => op.Operands.Where((_, i) => i % 2 == 0).Select(N)).ToArray();
        var pathY = pathOps.SelectMany(op => op.Operands.Where((_, i) => i % 2 != 0).Select(N)).ToArray();
        var text = new List<(string Text, double X, double Y)>();
        var reader = PdfFileHelper.GetPageContentStreamEnumerator(pdf, 0).Text;
        while (reader.MoveAndGetNext(true, out var item)) text.Add((item!.Text, item.X, item.Y));
        return new Result(pathX, pathY, ops.Where(op => op.OpCode.Name == "w").Select(op => N(op.Operands[0])).ToArray(),
            text.ToArray(), renderer.DocumentRenderer.GetRenderInfoFromPage(1)![0].LayoutInfo.ContentArea.Height.Point);
    }

    static double N(CObject value) => double.Parse(value.ToString()!, CultureInfo.InvariantCulture);
    sealed record Result(double[] PathX, double[] PathY, double[] Widths,
        (string Text, double X, double Y)[] Text, double Height);
}
