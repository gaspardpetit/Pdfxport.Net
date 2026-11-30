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
public class ScriptBaselineShiftTests : IDisposable
{
    public ScriptBaselineShiftTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(true, -6)]
    [InlineData(false, -6)]
    [InlineData(true, 4)]
    [InlineData(false, 4)]
    [InlineData(true, -30)]
    [InlineData(false, -30)]
    [InlineData(true, 30)]
    [InlineData(false, 30)]
    public void PolicyMatchesEquivalentExplicitScriptShift(bool subscript, double shift)
    {
        var expected = Render(subscript, fontShift: shift);
        var calls = 0;
        var actual = Render(subscript, policy: (font, sub, scale) =>
        {
            font.Size.Should().Be(12);
            sub.Should().Be(subscript);
            scale.Should().Be(.5);
            calls++;
            return shift;
        });
        calls.Should().BeGreaterThan(0);
        actual.Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
    }

    [Theory]
    [InlineData(true, -30)]
    [InlineData(false, -30)]
    [InlineData(true, 30)]
    [InlineData(false, 30)]
    public void ExactLinesKeepTheirHeightWhilePolicyMovesInk(bool subscript, double shift)
    {
        var expected = Render(subscript, fontShift: shift, rule: LineSpacingRule.Exactly);
        var actual = Render(subscript, policy: (_, _, _) => shift, rule: LineSpacingRule.Exactly);
        actual.Height.Should().BeApproximately(40, .002);
        actual.Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
    }

    [Theory]
    [InlineData(true, -30)]
    [InlineData(false, -30)]
    [InlineData(true, 30)]
    [InlineData(false, 30)]
    public void MetricExclusionStillMovesInkWithoutGrowingLines(bool subscript, double shift)
    {
        var baseline = Render(subscript, include: false);
        var actual = Render(subscript, policy: (_, _, _) => shift, include: false);
        actual.Height.Should().BeApproximately(baseline.Height, .002);
        actual.Runs.Where(run => run.Text == "BASE").Should()
            .Equal(baseline.Runs.Where(run => run.Text == "BASE"));
        var before = baseline.Runs.Where(run => run.Text == "script").ToArray();
        var after = actual.Runs.Where(run => run.Text == "script").ToArray();
        for (int index = 0; index < 2; index++)
            after[index].Y.Should().BeApproximately(before[index].Y + shift, .002);
    }

    [Theory]
    [InlineData(true, LineSpacingRule.Single)]
    [InlineData(false, LineSpacingRule.Single)]
    [InlineData(true, LineSpacingRule.Exactly)]
    [InlineData(false, LineSpacingRule.Exactly)]
    [InlineData(true, LineSpacingRule.Multiple)]
    [InlineData(false, LineSpacingRule.Multiple)]
    public void PolicyAndExplicitFontShiftAreAdditive(bool subscript, LineSpacingRule rule)
    {
        var expected = Render(subscript, fontShift: 8, rule: rule);
        var actual = Render(subscript, fontShift: 3, policy: (_, _, _) => 5, rule: rule);
        actual.Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(true, 0.0)]
    [InlineData(false, 0.0)]
    [InlineData(true, double.NaN)]
    [InlineData(false, double.NaN)]
    [InlineData(true, double.PositiveInfinity)]
    [InlineData(false, double.PositiveInfinity)]
    [InlineData(true, double.NegativeInfinity)]
    [InlineData(false, double.NegativeInfinity)]
    public void NullZeroOrNonfinitePolicyRetainsDefault(bool subscript, double? value)
    {
        var expected = Render(subscript);
        var actual = Render(subscript, policy: (_, _, _) => value);
        actual.Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PolicyReceivesTheSelectedScriptFontScale(bool subscript)
    {
        var expected = Render(subscript, fontShift: subscript ? -3.5 : 3.5, scale: .75);
        var actual = Render(subscript, policy: (font, sub, scale) =>
        {
            font.Size.Should().Be(12);
            sub.Should().Be(subscript);
            scale.Should().Be(.75);
            return sub ? -3.5 : 3.5;
        }, scale: .75);
        actual.Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
    }

    [Fact]
    public void OrdinaryTextDoesNotInvokeScriptBaselinePolicy()
    {
        var document = Create();
        var paragraph = document.LastSection.AddParagraph("ordinary");
        paragraph.Format.Font.BaselineShift = Unit.FromPoint(4);
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.ScriptBaselineShift = (_, _, _) => throw new InvalidOperationException("Not script text");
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

    static Result Render(bool subscript, double fontShift = 0,
        Func<XFont, bool, double, double?>? policy = null, bool include = true,
        LineSpacingRule rule = LineSpacingRule.Single, double scale = .5)
    {
        var document = Create();
        var paragraph = document.LastSection.AddParagraph();
        paragraph.Format.LineSpacingRule = rule;
        if (rule == LineSpacingRule.Exactly) paragraph.Format.LineSpacing = Unit.FromPoint(20);
        if (rule == LineSpacingRule.Multiple) paragraph.Format.LineSpacing = Unit.FromPoint(1.5);
        for (int line = 0; line < 2; line++)
        {
            if (line > 0) paragraph.AddLineBreak();
            paragraph.AddText("BASE");
            var script = paragraph.AddFormattedText("script");
            script.Subscript = subscript;
            script.Superscript = !subscript;
            script.Font.BaselineShift = Unit.FromPoint(fontShift);
            paragraph.AddText("END");
        }
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.ScriptFontScale = (_, _) => scale;
        renderer.DocumentRenderer.ScriptBaselineShift = policy;
        renderer.DocumentRenderer.IncludeBaselineShiftInLineMetrics = include;
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        var area = renderer.DocumentRenderer.GetRenderInfoFromPage(1)!.Single().LayoutInfo.ContentArea;
        var runs = new List<(string Text, double X, double Y)>();
        var reader = PdfFileHelper.GetPageContentStreamEnumerator(pdf, 0).Text;
        while (reader.MoveAndGetNext(true, out var item)) runs.Add((item!.Text, item.X, item.Y));
        runs.Should().HaveCount(6);
        var fontSizes = ContentReader.ReadContent(pdf.Pages[0]).OfType<COperator>()
            .Where(op => op.OpCode.Name == "Tf")
            .Select(op => double.Parse(op.Operands[1].ToString()!, CultureInfo.InvariantCulture)).ToArray();
        return new Result(pdf.Pages[0].Height.Point - area.Y.Point, area.Height.Point, runs, fontSizes);
    }

    sealed record Result(double Top, double Height, List<(string Text, double X, double Y)> Runs, double[] FontSizes);
}
