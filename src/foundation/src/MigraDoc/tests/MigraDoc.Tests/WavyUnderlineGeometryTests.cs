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
public class WavyUnderlineGeometryTests : IDisposable
{
    public WavyUnderlineGeometryTests()
    {
        PdfSharpCore.ResetAll();
#if CORE
        GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
    }
    public void Dispose() => PdfSharpCore.ResetAll();

    [Theory]
    [InlineData(.2, .4, false, false)]
    [InlineData(1, 120, false, false)]
    [InlineData(3, 1.2, false, false)]
    [InlineData(3, 1.2, true, false)]
    [InlineData(3, 1.2, false, true)]
    [InlineData(3, 1.2, true, true)]
    public void GeometryChangesWaveWithoutChangingTextOrStroke(double amplitude, double halfPeriod, bool metrics, bool custom)
    {
        var control = Render(null, metrics, custom);
        var actual = Render(_ => (amplitude, halfPeriod), metrics, custom);
        actual.Text.Should().Equal(control.Text);
        actual.Height.Should().Be(control.Height);
        actual.Widths.Should().Equal(control.Widths);
        var wave = actual.Waves.Single();
        wave.Center.Should().Be(control.Waves.Single().Center);
        (wave.Curves[0][4] - wave.Left).Should().BeApproximately(Math.Min(halfPeriod / 2, wave.Right - wave.Left), .002);
        var peak = wave.Curves.SelectMany(c => new[] { c[1], c[3], c[5] }).Max();
        if (wave.Right - wave.Left >= halfPeriod / 2)
            peak.Should().BeApproximately(wave.Center + amplitude, .002);
        else
            peak.Should().BeInRange(wave.Center, wave.Center + amplitude);
        foreach (var curve in wave.Curves)
            for (int i = 0; i < 6; i += 2)
            {
                curve[i].Should().BeInRange(wave.Left - .002, wave.Right + .002);
                curve[i + 1].Should().BeInRange(wave.Bottom - .002, wave.Top + .002);
            }
        wave.Top.Should().BeGreaterThan(wave.Center + amplitude);
        wave.Bottom.Should().BeLessThan(wave.Center - amplitude);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(double.NaN, 1)]
    [InlineData(double.PositiveInfinity, 1)]
    [InlineData(1, 0)]
    [InlineData(1, -1)]
    [InlineData(1, double.NaN)]
    [InlineData(1, double.PositiveInfinity)]
    [InlineData(double.MaxValue, 1)]
    public void InvalidGeometryRetainsDefault(double amplitude, double halfPeriod)
    {
        Render(_ => (amplitude, halfPeriod)).Should().BeEquivalentTo(Render(null));
    }

    [Fact]
    public void NullGeometryRetainsDefaultWithFontMetrics()
        => Render(_ => null, metrics: true).Should().BeEquivalentTo(Render(null, metrics: true));

    [Theory]
    [InlineData(Underline.None)]
    [InlineData(Underline.Single)]
    [InlineData(Underline.Double)]
    [InlineData(Underline.Thick)]
    [InlineData(Underline.Dotted)]
    [InlineData(Underline.Words)]
    public void OtherStylesDoNotInvokePolicy(Underline style)
        => Render(_ => throw new InvalidOperationException("Not wavy"), style: style);

    [Fact]
    public void EqualPensKeepFontSelectedGeometryOnSeparateSegments()
    {
        var actual = Render(font => font.Size.Point == 12 ? (1, 2) : (3, 4), custom: true, mixed: true);
        actual.Waves.Should().HaveCount(2);
        for (int i = 0; i < 2; i++)
        {
            var wave = actual.Waves[i];
            (wave.Curves[0][4] - wave.Left).Should().BeApproximately(i == 0 ? 1 : 2, .002);
            (wave.Curves[0][5] - wave.Center).Should().BeApproximately(i == 0 ? 1 : 3, .002);
        }
        actual.Waves[0].Right.Should().BeApproximately(actual.Waves[1].Left, .002);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(.02)]
    public void HairlineAndThinWavesKeepFiniteClipping(double width)
    {
        var result = Render(_ => (.03, .4), strokeWidth: width);
        var wave = result.Waves.Single();
        wave.Top.Should().BeGreaterThan(wave.Bottom);
        wave.Curves.Should().NotBeEmpty();
        result.Widths.Single().Should().BeApproximately(width, .002);
    }

    [Fact]
    public void ExcessiveButRepresentablePitchFallsBackBeforeBuildingThePath()
    {
        // This pitch advances normally but would create tens of thousands
        // of curves without the preflight budget.
        var actual = Render(_ => (1, .001));
        actual.Waves.Single().Curves.Length.Should().BeLessThan(4096);
        actual.Should().BeEquivalentTo(Render(null));
    }

    [Theory]
    [InlineData(1e-8)]
    [InlineData(1e-6)]
    [InlineData(.001)]
    public void TinyRepresentablePitchesRetainDefaultOutput(double halfPeriod)
    {
        foreach (var metrics in new[] { false, true })
            Render(_ => (1, halfPeriod), metrics: metrics).Should().BeEquivalentTo(Render(null, metrics: metrics));
    }

    [Fact]
    public void CurveBudgetUsesTheRunExtentRatherThanAnAbsolutePitchThreshold()
    {
        // The same pitch is safe for a short run, so retain its selected amplitude.
        var shortRun = Render(_ => (1, .001), text: ".").Waves.Single();
        shortRun.Curves.Length.Should().BeInRange(1000, 4096);
        (shortRun.Curves[0][5] - shortRun.Center).Should().BeApproximately(1, .002);
        Render(_ => (1, .001)).Should().BeEquivalentTo(Render(null));
    }

    [Theory]
    [InlineData(true, .25)]
    [InlineData(true, .75)]
    [InlineData(false, .25)]
    [InlineData(false, .75)]
    public void PartialWaveIsAPrefixOfTheFullCubic(bool firstCurve, double t)
    {
        using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200), XGraphicsUnit.Point, XPageDirection.Downwards);
        var width = measure.MeasureString("Wavy", new XFont("Arial", 12)).Width;
        // Full cubic X coordinates are 0, .5, .5, 1. Choose the run's
        // cut at a known parameter so the reference subdivision is explicit.
        var fraction = 1.5 * t - 1.5 * t * t + t * t * t;
        var halfPeriod = firstCurve ? 2 * width / fraction : width / (.5 + fraction);
        const double amplitude = 2;
        var wave = Render(_ => (amplitude, halfPeriod)).Waves.Single();
        wave.Curves.Should().HaveCount(firstCurve ? 1 : 2);
        var curve = wave.Curves[^1];
        var start = firstCurve ? wave.Left : wave.Left + halfPeriod / 2;
        var fullWidth = firstCurve ? halfPeriod / 2 : halfPeriod;
        var startY = firstCurve ? wave.Center : wave.Center + amplitude;
        var deltaY = firstCurve ? amplitude : -2 * amplitude;
        curve[0].Should().BeApproximately(start + fullWidth * .5 * t, .002);
        curve[1].Should().BeApproximately(startY, .002);
        curve[2].Should().BeApproximately(start + fullWidth * (t - .5 * t * t), .002);
        curve[3].Should().BeApproximately(startY + deltaY * t * t, .002);
        curve[4].Should().BeApproximately(wave.Right, .002);
        curve[5].Should().BeApproximately(startY + deltaY * t * t * (3 - 2 * t), .002);
    }

    [Fact]
    public void VeryLongPeriodKeepsControlsInsideTheShortRun()
    {
        var wave = Render(_ => (1, double.MaxValue)).Waves.Single();
        var curve = wave.Curves.Single();
        for (int i = 0; i < 6; i += 2)
            curve[i].Should().BeInRange(wave.Left, wave.Right);
        curve[5].Should().BeApproximately(wave.Center, .002);
    }

    [Fact]
    public void SubResolutionPitchCannotStallThePaintLoop()
        => Render(_ => (1, double.Epsilon)).Should().BeEquivalentTo(Render(null));

    static Result Render(Func<Font, (double AmplitudePoints, double HalfPeriodPoints)?>? policy,
        bool metrics = false, bool custom = false, bool mixed = false,
        Underline style = Underline.Wavy, double? strokeWidth = null, string text = "Wavy")
    {
        var document = new Document();
        document.Styles.Normal.Font.Name = "Arial";
        document.Styles.Normal.Font.Size = 12;
        var paragraph = document.AddSection().AddParagraph();
        paragraph.Format.LineSpacingRule = LineSpacingRule.Exactly;
        paragraph.Format.LineSpacing = Unit.FromPoint(100);
        paragraph.AddFormattedText(text).Underline = style;
        if (mixed)
        {
            var last = paragraph.AddFormattedText("Last");
            last.Font.Size = 24;
            last.Underline = style;
        }
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.DocumentRenderer.UseFontUnderlineMetrics = metrics;
        if (custom || strokeWidth.HasValue)
            renderer.DocumentRenderer.UnderlineGeometry = font => ((strokeWidth ?? 1) / font.Size.Point, 0);
        var calls = 0;
        if (policy != null) renderer.DocumentRenderer.WavyUnderlineGeometry = font =>
        {
            calls++;
            font.Name.Should().Be("Arial");
            font.Underline.Should().Be(Underline.Wavy);
            return policy(font);
        };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        if (policy != null && style == Underline.Wavy) calls.Should().BeGreaterThan(0);
        var ops = ContentReader.ReadContent(pdf.Pages[0]).OfType<COperator>().ToArray();
        var waves = new List<Wave>();
        for (int index = 0; index < ops.Length; index++)
        {
            if (ops[index].OpCode.Name is not ("W" or "W*")) continue;
            var begin = Array.FindLastIndex(ops, index, op => op.OpCode.Name == "q");
            var end = Array.FindIndex(ops, index, op => op.OpCode.Name == "Q");
            var clip = ops.Skip(begin).Take(index - begin).Where(op => op.OpCode.Name is "m" or "l").ToArray();
            var path = ops.Skip(index + 1).Take(end - index - 1).ToArray();
            var center = N(path.First(op => op.OpCode.Name == "m").Operands[1]);
            waves.Add(new Wave(clip.Min(op => N(op.Operands[0])), clip.Max(op => N(op.Operands[0])),
                clip.Min(op => N(op.Operands[1])), clip.Max(op => N(op.Operands[1])), center,
                path.Where(op => op.OpCode.Name == "c").Select(op => op.Operands.Select(N).ToArray()).ToArray()));
        }
        var textRuns = new List<(string Text, double X, double Y)>();
        var reader = PdfFileHelper.GetPageContentStreamEnumerator(pdf, 0).Text;
        while (reader.MoveAndGetNext(true, out var item)) textRuns.Add((item!.Text, item.X, item.Y));
        return new Result(waves.ToArray(), ops.Where(op => op.OpCode.Name == "w").Select(op => N(op.Operands[0])).ToArray(),
            textRuns.ToArray(), renderer.DocumentRenderer.GetRenderInfoFromPage(1)![0].LayoutInfo.ContentArea.Height.Point);
    }

    static double N(CObject value) => double.Parse(value.ToString()!, CultureInfo.InvariantCulture);
    sealed record Wave(double Left, double Right, double Bottom, double Top, double Center, double[][] Curves);
    sealed record Result(Wave[] Waves, double[] Widths, (string Text, double X, double Y)[] Text, double Height);
}
