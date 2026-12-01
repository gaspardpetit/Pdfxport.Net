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
public class DoubleUnderlineSeparationTests : IDisposable
{
    public DoubleUnderlineSeparationTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(.25, false, false)]
    [InlineData(3.5, false, false)]
    [InlineData(8, false, false)]
    [InlineData(3.5, true, false)]
    [InlineData(3.5, false, true)]
    [InlineData(3.5, true, true)]
    public void PolicyMovesOnlySecondStroke(double separation, bool metrics, bool custom)
    {
        var control = Render(null, metrics, custom);
        var actual = Render(_ => separation, metrics, custom);
        actual.Strokes.Should().HaveCount(2);
        actual.Strokes[0].Should().Be(control.Strokes[0]);
        actual.Strokes[1].X.Should().Be(control.Strokes[1].X);
        actual.Strokes[1].EndX.Should().Be(control.Strokes[1].EndX);
        (actual.Strokes[0].Y - actual.Strokes[1].Y).Should().BeApproximately(separation, .002);
        actual.Widths.Should().Equal(control.Widths);
        actual.Text.Should().Equal(control.Text);
        actual.Height.Should().Be(control.Height);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(-3.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void InvalidResultsRetainDefault(double? value)
    {
        foreach (var metrics in new[] { false, true })
            Render(_ => value, metrics).Should().BeEquivalentTo(Render(null, metrics));
    }

    [Theory]
    [InlineData(Underline.None)]
    [InlineData(Underline.Single)]
    [InlineData(Underline.Thick)]
    [InlineData(Underline.Wavy)]
    [InlineData(Underline.Dotted)]
    [InlineData(Underline.Dash)]
    [InlineData(Underline.Words)]
    public void OtherStylesDoNotInvokePolicy(Underline style)
    {
        Render(_ => throw new InvalidOperationException("Not double underlined"), style: style);
    }

    [Fact]
    public void FontSelectionSplitsEqualPensAndCachesEachSegmentsSeparation()
    {
        var result = Render(font => font.Size.Point == 12 ? 3 : 5, custom: true, mixed: true);
        result.Strokes.Should().HaveCount(4);
        (result.Strokes[0].Y - result.Strokes[1].Y).Should().BeApproximately(3, .002);
        (result.Strokes[2].Y - result.Strokes[3].Y).Should().BeApproximately(5, .002);
        result.Strokes[0].EndX.Should().BeApproximately(result.Strokes[2].X, .002);
        result.Strokes[0].Y.Should().BeApproximately(result.Strokes[2].Y, .002);
    }

    [Theory]
    [InlineData(-30)]
    [InlineData(30)]
    public void ShiftedImageTransitionsKeepBothStrokesOnTheirOwningBaseline(double shift)
    {
        var control = Render(_ => 4, imageShift: 0);
        var actual = Render(_ => 4, imageShift: shift);
        actual.Strokes.Should().HaveCount(6);
        for (int index = 0; index < 6; index += 2)
            (actual.Strokes[index].Y - actual.Strokes[index + 1].Y).Should().BeApproximately(4, .002);
        actual.Strokes[2].Y.Should().BeApproximately(actual.Strokes[0].Y + shift, .002);
        actual.Strokes[4].Y.Should().BeApproximately(actual.Strokes[0].Y, .002);
        actual.Text.Should().Equal(control.Text);
    }

    static Result Render(Func<Font, double?>? policy, bool metrics = false,
        bool custom = false, bool mixed = false, Underline style = Underline.Double,
        double? imageShift = null)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        document.Styles.Normal.Font.Size = 12;
        var paragraph = document.AddSection().AddParagraph();
        paragraph.Format.LineSpacingRule = LineSpacingRule.Exactly;
        paragraph.Format.LineSpacing = Unit.FromPoint(100);
        var first = paragraph.AddFormattedText("First");
        first.Underline = style;
        if (imageShift.HasValue)
        {
            var run = paragraph.AddFormattedText();
            run.Underline = Underline.Double;
            var image = run.AddImage("base64:iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4//8/AwAI/AL+p5qgoAAAAABJRU5ErkJggg==");
            image.Width = Unit.FromPoint(20);
            image.Height = Unit.FromPoint(40);
        }
        var last = paragraph.AddFormattedText("Last");
        last.Underline = style;
        if (mixed) last.Font.Size = 24;
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.UseFontUnderlineMetrics = metrics;
        if (custom) renderer.DocumentRenderer.UnderlineGeometry = font => (1 / font.Size.Point, 0);
        var calls = 0;
        if (policy != null) renderer.DocumentRenderer.DoubleUnderlineSeparation = font =>
        {
            font.Name.Should().Be("Arial");
            font.Underline.Should().Be(Underline.Double);
            calls++;
            return policy(font);
        };
        if (imageShift.HasValue) renderer.DocumentRenderer.InlineImageBaselineShift = _ => imageShift;
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        if (policy != null && style == Underline.Double) calls.Should().BeGreaterThan(0);
        var operators = ContentReader.ReadContent(pdf.Pages[0]).OfType<COperator>().ToArray();
        var starts = operators.Where(op => op.OpCode.Name == "m").ToArray();
        var ends = operators.Where(op => op.OpCode.Name == "l").ToArray();
        var strokes = starts.Select((op, index) => (X: N(op.Operands[0]), Y: N(op.Operands[1]),
            EndX: N(ends[index].Operands[0]))).ToArray();
        var widths = operators.Where(op => op.OpCode.Name == "w").Select(op => N(op.Operands[0])).ToArray();
        var text = new List<(string Text, double X, double Y)>();
        var reader = PdfFileHelper.GetPageContentStreamEnumerator(pdf, 0).Text;
        while (reader.MoveAndGetNext(true, out var item)) text.Add((item!.Text, item.X, item.Y));
        return new Result(strokes, widths, text.ToArray(),
            renderer.DocumentRenderer.GetRenderInfoFromPage(1)![0].LayoutInfo.ContentArea.Height.Point);
    }

    static double N(CObject value) => double.Parse(value.ToString()!, CultureInfo.InvariantCulture);
    sealed record Result((double X, double Y, double EndX)[] Strokes, double[] Widths,
        (string Text, double X, double Y)[] Text, double Height);
}
