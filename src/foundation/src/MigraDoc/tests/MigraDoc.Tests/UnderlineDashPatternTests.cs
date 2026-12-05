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
public class UnderlineDashPatternTests : IDisposable
{
    public UnderlineDashPatternTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(Underline.Dotted, 12)]
    [InlineData(Underline.Dotted, 24)]
    [InlineData(Underline.Dash, 12)]
    [InlineData(Underline.Dash, 24)]
    [InlineData(Underline.DotDash, 12)]
    [InlineData(Underline.DotDash, 24)]
    [InlineData(Underline.DotDotDash, 12)]
    [InlineData(Underline.DotDotDash, 24)]
    public void PatternLengthsArePointsIndependentOfPenWidth(Underline style, double size)
    {
        var control = Render(null, style, size: size, width: size / 12);
        var actual = Render(_ => [3, 2, 1, 2], style, size: size, width: size / 12);
        actual.Patterns.Single().Should().Equal(3, 2, 1, 2);
        actual.Text.Should().Equal(control.Text);
        actual.Path.Should().Equal(control.Path);
        actual.Widths.Should().Equal(control.Widths);
        actual.Height.Should().Be(control.Height);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void InvalidOrNullPatternsRetainTheDefault(int kind)
    {
        double[]? pattern = kind switch
        {
            0 => null,
            1 => [],
            2 => [0, 1],
            3 => [-1, 1],
            4 => [double.NaN, 1],
            5 => [double.PositiveInfinity, 1],
            _ => [double.NegativeInfinity, 1],
        };
        Render(_ => pattern).Should().BeEquivalentTo(Render(null));
    }

    [Theory]
    [InlineData(double.MaxValue, .5)]
    [InlineData(double.Epsilon, 2)]
    public void UnrepresentableRelativeLengthsRetainDefault(double value, double width)
        => Render(_ => [value, 1], width: width).Should().BeEquivalentTo(Render(null, width: width));

    [Theory]
    [InlineData(Underline.None)]
    [InlineData(Underline.Single)]
    [InlineData(Underline.Double)]
    [InlineData(Underline.Thick)]
    [InlineData(Underline.Wavy)]
    [InlineData(Underline.Words)]
    public void OtherStylesDoNotInvokePolicy(Underline style)
        => Render(_ => throw new InvalidOperationException("Not dashed"), style);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverflowingPatternTotalsRetainDefault(bool relative)
    {
        var width = relative ? .5 : 1;
        var value = relative ? double.MaxValue / 2 : double.MaxValue;
        Render(_ => [value, value], width: width).Should().BeEquivalentTo(Render(null, width: width));
    }

    [Fact]
    public void OddLengthPatternsRetainDefaultStyle()
        => Render(_ => [2, 1, 3]).Should().BeEquivalentTo(Render(null));

    [Theory]
    [InlineData(.0001, 1)]
    [InlineData(.0004, 1)]
    [InlineData(.0001, .3)]
    [InlineData(.0001, 2)]
    public void PatternsThatSerializeToAllZeroRetainDefault(double length, double width)
    {
        var actual = Render(_ => [length, length], width: width);
        actual.Should().BeEquivalentTo(Render(null, width: width));
        actual.Patterns.Single().Should().Contain(value => value > 0);
    }

    [Theory]
    [InlineData(.3)]
    [InlineData(1)]
    [InlineData(2)]
    public void MixedZeroAndNonzeroSerializedEntriesRemainValid(double width)
    {
        var actual = Render(_ => [.0001, .002], width: width);
        actual.Patterns.Single().Should().Equal(0, .002);
    }

    [Theory]
    [InlineData(.3)]
    [InlineData(1)]
    [InlineData(2)]
    public void SmallRepresentablePatternsRemainSelected(double width)
        => Render(_ => [.0006, .0006], width: width).Patterns.Single().Should().Equal(.001, .001);

    [Fact]
    public void HairlineDoesNotInvokePolicy()
        => Render(_ => throw new InvalidOperationException("Hairline"), width: 0);

    [Theory]
    [InlineData(Underline.Dotted, Underline.Dash)]
    [InlineData(Underline.Dash, Underline.Dotted)]
    [InlineData(Underline.DotDash, Underline.DotDotDash)]
    public void DifferentCustomPatternsSplitSegments(Underline first, Underline second)
    {
        var actual = Render(font => font.Underline == first ? [1, 1] : [4, 2],
            first, secondStyle: second);
        actual.Strokes.Should().Be(2);
        actual.Patterns.Should().HaveCount(2);
        actual.Patterns[0].Should().Equal(1, 1);
        actual.Patterns[1].Should().Equal(4, 2);
    }

    [Fact]
    public void EqualPatternsCanShareAStrokeAcrossStyleNames()
    {
        var actual = Render(_ => [3, 2], Underline.Dotted, secondStyle: Underline.Dash);
        actual.Strokes.Should().Be(1);
        actual.Patterns.Should().HaveCount(1);
    }

    [Fact]
    public void FontSelectedPatternsAreCopiedBeforeTheNextLeafChangesTheArray()
    {
        double[] shared = [1, 2];
        var actual = Render(font =>
        {
            if (font.Name == "Times New Roman") shared[0] = 7;
            return shared;
        }, secondStyle: Underline.Dotted, secondFont: "Times New Roman");
        actual.Strokes.Should().Be(2);
        actual.Patterns[0].Should().Equal(1, 2);
        actual.Patterns[1].Should().Equal(7, 2);
    }

    static Result Render(Func<Font, double[]?>? policy, Underline style = Underline.Dotted,
        double size = 12, double width = 1, Underline? secondStyle = null, string? secondFont = null)
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        document.Styles.Normal.Font.Size = size;
        var paragraph = document.AddSection().AddParagraph();
        paragraph.Format.LineSpacingRule = LineSpacingRule.Exactly;
        paragraph.Format.LineSpacing = Unit.FromPoint(100);
        paragraph.AddFormattedText("First").Underline = style;
        if (secondStyle.HasValue)
        {
            var second = paragraph.AddFormattedText("Last");
            second.Underline = secondStyle.Value;
            if (secondFont != null) second.Font.Name = secondFont;
        }
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.UnderlineGeometry = font => (width / font.Size.Point, .5);
        renderer.DocumentRenderer.UnderlineDashPattern = policy;
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        var ops = ContentReader.ReadContent(pdf.Pages[0]).OfType<COperator>().ToArray();
        var patterns = ops.Where(op => op.OpCode.Name == "d")
            .Select(op => ((CArray)op.Operands[0]).Select(N).ToArray()).ToArray();
        var path = ops.Where(op => op.OpCode.Name is "m" or "l" or "c")
            .Select(op => op.OpCode.Name + " " + string.Join(" ", op.Operands.Select(v => v.ToString()))).ToArray();
        var text = new List<(string Text, double X, double Y)>();
        var reader = PdfFileHelper.GetPageContentStreamEnumerator(pdf, 0).Text;
        while (reader.MoveAndGetNext(true, out var item)) text.Add((item!.Text, item.X, item.Y));
        return new Result(patterns, path, ops.Where(op => op.OpCode.Name == "w").Select(op => N(op.Operands[0])).ToArray(),
            text.ToArray(), renderer.DocumentRenderer.GetRenderInfoFromPage(1)![0].LayoutInfo.ContentArea.Height.Point,
            ops.Count(op => op.OpCode.Name == "S"));
    }

    static double N(CObject value) => double.Parse(value.ToString()!, CultureInfo.InvariantCulture);
    sealed record Result(double[][] Patterns, string[] Path, double[] Widths,
        (string Text, double X, double Y)[] Text, double Height, int Strokes);
}
