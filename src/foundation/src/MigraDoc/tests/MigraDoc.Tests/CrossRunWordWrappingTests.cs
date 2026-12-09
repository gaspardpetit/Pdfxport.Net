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

namespace MigraDoc.Tests
{
    [Collection("PDFsharp")]
    public class CrossRunWordWrappingTests : IDisposable
    {
        public CrossRunWordWrappingTests()
        {
            PdfSharpCore.ResetAll();
#if CORE
            GlobalFontSettings.FontResolver = new UnitTestFontResolver();
#endif
        }

        public void Dispose() => PdfSharpCore.ResetAll();

        [Theory]
        [InlineData("")]
        [InlineData("\u200B")]
        [InlineData("\u200C")]
        public void TrailingBreakDoesNotBypassBottomBorderFit(string marker)
        {
            var document = CreateDocument(280);
            var section = document.LastSection;
            section.PageSetup.PageHeight = Unit.FromPoint(120);
            section.PageSetup.TopMargin = Unit.FromPoint(20);
            section.PageSetup.BottomMargin = Unit.FromPoint(20);
            section.AddParagraph("Before").Format.SpaceAfter = Unit.FromPoint(45);
            var paragraph = section.AddParagraph("Bordered" + marker);
            paragraph.Format.Borders.Bottom.Width = Unit.FromPoint(10);
            paragraph.Format.Borders.DistanceFromBottom = Unit.FromPoint(5);
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            renderer.PageCount.Should().Be(2);
            renderer.DocumentRenderer.GetRenderInfoFromPage(2)!
                .Should().Contain(info => ReferenceEquals(info.DocumentObject, paragraph));
        }

        [Theory]
        [InlineData(")", false)]
        [InlineData(")", true)]
        [InlineData("]", false)]
        [InlineData("]", true)]
        [InlineData("}", false)]
        [InlineData("}", true)]
        [InlineData(".", false)]
        [InlineData(".", true)]
        [InlineData("?!", false)]
        [InlineData("?!", true)]
        [InlineData("\u201d", false)]
        [InlineData("\u201d", true)]
        public void ClosingPunctuationAcrossRunsStaysWithTheWord(string punctuation, bool hanging)
        {
            using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200),
                XGraphicsUnit.Point, XPageDirection.Downwards);
            var font = new XFont("Arial", 12);
            var width = measure.MeasureString("Lead Word", font).Width +
                measure.MeasureString(punctuation, font).Width / 2;
            var document = CreateDocument(width);
            var paragraph = document.LastSection.AddParagraph("Lead ");
            paragraph.AddFormattedText("Word").Color = Colors.Blue;
            paragraph.AddFormattedText(punctuation).Color = Colors.Red;
            var renderer = new PdfDocumentRenderer { Document = document };
            if (hanging)
                renderer.DocumentRenderer.LineEndOverhang = (_, text, _) =>
                    text == punctuation ? measure.MeasureString(punctuation, font).Width : 0;
            renderer.RenderDocument();
            using var pdf = renderer.PdfDocument;
            var stream = PdfFileHelper.GetPageContentStreamEnumerator(pdf, 0);
            stream.Text.MoveAndGetNext(info => info.Text == "Lead", true, out var lead).Should().BeTrue();
            stream.Text.MoveAndGetNext(info => info.Text == "Word", true, out var word).Should().BeTrue();
            stream.Text.MoveAndGetNext(_ => true, true, out var closing).Should().BeTrue();
            if (hanging)
                word!.Y.Should().BeApproximately(lead!.Y, .01,
                    "an explicit hanging allowance still permits punctuation beyond the line edge");
            else
                word!.Y.Should().BeLessThan(lead!.Y,
                    "formatting boundaries must not split a word from its closing punctuation");
            closing!.Y.Should().BeApproximately(word.Y, .01);
        }

        [Theory]
        [InlineData("(", false, false)]
        [InlineData("[", false, false)]
        [InlineData("{", false, false)]
        [InlineData("\u201c", false, false)]
        [InlineData("\u00ab", false, false)]
        [InlineData("([", false, false)]
        [InlineData("([", true, false)]
        [InlineData("(", false, true)]
        [InlineData("\u201c", false, true)]
        public void OpeningPunctuationAcrossRunsStaysWithTheWord(string punctuation, bool splitMarks, bool explicitBreak)
        {
            using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200),
                XGraphicsUnit.Point, XPageDirection.Downwards);
            var font = new XFont("Arial", 12);
            var width = measure.MeasureString("Lead " + punctuation, font).Width +
                measure.MeasureString("Word", font).Width / 2;
            var document = CreateDocument(width);
            var paragraph = document.LastSection.AddParagraph("Lead ");
            if (splitMarks)
                foreach (var mark in punctuation) paragraph.AddFormattedText(mark.ToString()).Color = Colors.Red;
            else
                paragraph.AddFormattedText(punctuation).Color = Colors.Red;
            if (explicitBreak) paragraph.AddText("\u200b");
            paragraph.AddFormattedText("Word").Color = Colors.Blue;
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            using var pdf = renderer.PdfDocument;
            var stream = PdfFileHelper.GetPageContentStreamEnumerator(pdf, 0);
            stream.Text.MoveAndGetNext(info => info.Text == "Lead", true, out var lead).Should().BeTrue();
            stream.Text.MoveAndGetNext(_ => true, true, out var opening).Should().BeTrue();
            stream.Text.MoveAndGetNext(info => info.Text == "Word", true, out var word).Should().BeTrue();
            if (explicitBreak)
            {
                opening!.Y.Should().BeApproximately(lead!.Y, .01);
                word!.Y.Should().BeLessThan(opening.Y,
                    "an explicit zero-width break still permits separation after an opening mark");
            }
            else
            {
                opening!.Y.Should().BeLessThan(lead!.Y,
                    "a formatting boundary must not leave an opening mark at the end of the previous line");
                word!.Y.Should().BeApproximately(opening.Y, .01);
            }
        }

        [Theory]
        [InlineData("'", 0, false)]
        [InlineData("'", 1, false)]
        [InlineData("'", 2, false)]
        [InlineData("\u2019", 0, false)]
        [InlineData("\u2019", 1, false)]
        [InlineData("\u2019", 2, false)]
        [InlineData("'", 1, true)]
        [InlineData("\u2019", 1, true)]
        public void ApostrophesDoNotCreateRunBoundaryBreaks(string apostrophe, int split, bool explicitBreak)
        {
            using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200),
                XGraphicsUnit.Point, XPageDirection.Downwards);
            var font = new XFont("Arial", 12);
            var width = measure.MeasureString("Lead can" + apostrophe, font).Width +
                measure.MeasureString("t", font).Width / 2;
            var document = CreateDocument(width);
            var paragraph = document.LastSection.AddParagraph("Lead ");
            var fragments = split == 0 ? new[] { "can", apostrophe, "t" } :
                split == 1 ? new[] { "can" + apostrophe, "t" } : new[] { "can", apostrophe + "t" };
            for (int i = 0; i < fragments.Length; i++)
            {
                if (explicitBreak && i == 1) paragraph.AddText("\u200b");
                paragraph.AddFormattedText(fragments[i]).Color = i % 2 == 0 ? Colors.Blue : Colors.Red;
            }
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            using var pdf = renderer.PdfDocument;
            var stream = PdfFileHelper.GetPageContentStreamEnumerator(pdf, 0);
            stream.Text.MoveAndGetNext(info => info.Text == "Lead", true, out var lead).Should().BeTrue();
            var positions = new List<double>();
            while (stream.Text.MoveAndGetNext(true, out var part)) positions.Add(part!.Y);
            positions.Should().HaveCount(fragments.Length);
            if (explicitBreak)
            {
                positions[0].Should().BeApproximately(lead!.Y, .01);
                positions[1].Should().BeLessThan(positions[0]);
            }
            else
            {
                positions[0].Should().BeLessThan(lead!.Y,
                    "a formatting boundary inside an apostrophe-bearing word must not create a line break");
                positions.Should().OnlyContain(y => Math.Abs(y - positions[0]) < .01);
            }
        }

        [Theory]
        [InlineData(0x4E00, false)]
        [InlineData(0x20000, false)]
        [InlineData(0x30000, false)]
        [InlineData(0x10400, true)]
        public void UnicodeWordBoundariesUseCompleteCodePoints(int codePoint, bool joined)
        {
            var firstText = char.ConvertFromUtf32(codePoint);
            var lastText = char.ConvertFromUtf32(codePoint + 1);
            using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200),
                XGraphicsUnit.Point, XPageDirection.Downwards);
            var font = new XFont("Arial", 12);
            var leadWidth = measure.MeasureString("Lead ", font).Width;
            var firstWidth = measure.MeasureString(firstText, font).Width;
            var lastWidth = measure.MeasureString(lastText, font).Width;
            firstWidth.Should().BeGreaterThan(0);
            lastWidth.Should().BeGreaterThan(0);
            var document = CreateDocument(leadWidth + firstWidth + lastWidth / 2);
            var paragraph = document.LastSection.AddParagraph("Lead ");
            paragraph.AddFormattedText(firstText).Color = Colors.Blue;
            paragraph.AddFormattedText(lastText).Color = Colors.Red;
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            var stream = PdfFileHelper.GetPageContentStreamEnumerator(renderer.PdfDocument, 0);
            stream.Text.MoveAndGetNext(info => info.Text == "Lead", true, out var lead).Should().BeTrue();
            // Arial's missing-glyph fallback still has a measurable advance; test positions rather than glyph encoding.
            stream.Text.MoveAndGetNext(_ => true, true, out var first).Should().BeTrue();
            stream.Text.MoveAndGetNext(_ => true, true, out var last).Should().BeTrue();
            if (joined)
            {
                first!.Y.Should().BeLessThan(lead!.Y);
                last!.Y.Should().BeApproximately(first.Y, 0.01);
            }
            else
            {
                first!.Y.Should().BeApproximately(lead!.Y, 0.01);
                last!.Y.Should().BeLessThan(first.Y);
            }
        }

        [Theory]
        [InlineData("\u200B")]
        [InlineData("\u200C")]
        public void BoundaryMetadataSurvivesFormattingCloneAndRepeatedPreparation(string marker)
        {
            var document = CreateDocument(65);
            var paragraph = document.LastSection.AddParagraph("Lead Alpha");
            paragraph.AddFormattedText(marker).Size = 72;
            paragraph.AddFormattedText("bet").Color = Colors.Red;
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.DocumentRenderer.PrepareDocument();
            renderer.DocumentRenderer.PrepareDocument();
            var clonedDocument = CreateDocument(65);
            clonedDocument.LastSection.Add(paragraph.Clone());
            var cloneRenderer = new PdfDocumentRenderer { Document = clonedDocument };
            cloneRenderer.RenderDocument();
            AssertPositions(cloneRenderer, true, false);
        }

        [Theory]
        [InlineData("\u200B")]
        [InlineData("\u200C")]
        public void MarkersAreExcludedFromOutlineAndVisibleFontCallbacks(string marker)
        {
            var document = CreateDocument(280);
            var paragraph = document.LastSection.AddParagraph("Lead");
            paragraph.Format.OutlineLevel = OutlineLevel.Level1;
            paragraph.AddFormattedText(marker).Size = 72;
            paragraph.AddText(" text");
            paragraph.AddText(marker);
            var renderer = new PdfDocumentRenderer { Document = document };
            var called = false;
            renderer.DocumentRenderer.ParagraphPaintBaselineOffset = (_, fonts) =>
            {
                called = true;
                fonts.Should().OnlyContain(font => font.Size == 12);
                return null;
            };
            renderer.DocumentRenderer.HangingTerminalLineSpaceThreshold = (_, word, _) =>
            {
                word.Should().Be("text");
                return null;
            };
            renderer.RenderDocument();
            called.Should().BeTrue();
            renderer.PdfDocument.Outlines[0].Title.Should().Be("Lead text");
        }

        [Theory]
        [InlineData("\u200B", 0)]
        [InlineData("\u200C", 0)]
        [InlineData("\u200B", 1)]
        [InlineData("\u200C", 1)]
        [InlineData("\u200B", 2)]
        [InlineData("\u200C", 2)]
        public void MarkerFontDoesNotAffectLineMetrics(string marker, int position)
        {
            var document = CreateDocument(280);
            var paragraph = document.LastSection.AddParagraph();
            if (position == 0)
                paragraph.AddFormattedText(marker).Size = 72;
            paragraph.AddText("Lead");
            if (position == 1)
                paragraph.AddFormattedText(marker).Size = 72;
            paragraph.AddText(" text");
            if (position == 2)
                paragraph.AddFormattedText(marker).Size = 72;
            var control = document.LastSection.AddParagraph("Lead text");
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            var paragraphs = renderer.DocumentRenderer.GetRenderInfoFromPage(1)!
                .OfType<ParagraphRenderInfo>().ToArray();
            paragraphs.Single(info => ReferenceEquals(info.DocumentObject, paragraph)).LayoutInfo.ContentArea.Height.Point
                .Should().BeApproximately(paragraphs.Single(info => ReferenceEquals(info.DocumentObject, control))
                    .LayoutInfo.ContentArea.Height.Point, 0.01);
        }

        [Theory]
        [InlineData("\u200B")]
        [InlineData("\u200C")]
        public void OptionalSpaceLooksPastBreakMarker(string marker)
        {
            (double X, double Y) Render(bool extraSpace)
            {
                using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200),
                    XGraphicsUnit.Point, XPageDirection.Downwards);
                var font = new XFont("Arial", 12);
                var document = CreateDocument(measure.MeasureString("LeadDelta", font).Width +
                    measure.MeasureString(" ", font).Width / 2);
                var paragraph = document.LastSection.AddParagraph("Lead");
                var extra = extraSpace ? paragraph.AddSpace(1) : null;
                paragraph.AddText(marker + "Delta");
                var renderer = new PdfDocumentRenderer { Document = document };
                if (extra != null)
                    renderer.DocumentRenderer.CollapsibleSpaceBeforeWrap = (_, space) => ReferenceEquals(space, extra);
                renderer.RenderDocument();
                var stream = PdfFileHelper.GetPageContentStreamEnumerator(renderer.PdfDocument, 0);
                stream.Text.MoveAndGetNext(info => info.Text == "Delta", true, out var word).Should().BeTrue();
                return (word!.X, word.Y);
            }
            var control = Render(false);
            var actual = Render(true);
            actual.X.Should().BeApproximately(control.X, 0.01);
            actual.Y.Should().BeApproximately(control.Y, 0.01);
        }

        [Theory]
        [InlineData("")]
        [InlineData("\u200B")]
        [InlineData("\u200C")]
        [InlineData("\u200B\u200C")]
        public void DecimalTabSkipsLeadingBreakMarkers(string markers)
        {
            var document = CreateDocument(280);
            document.Culture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            var paragraph = document.LastSection.AddParagraph();
            paragraph.Format.TabStops.AddTabStop(Unit.FromPoint(150), TabAlignment.Decimal);
            paragraph.AddTab();
            paragraph.AddText(markers + "12.34");
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200),
                XGraphicsUnit.Point, XPageDirection.Downwards);
            var integerWidth = measure.MeasureString("12", new XFont("Arial", 12)).Width;
            var stream = PdfFileHelper.GetPageContentStreamEnumerator(renderer.PdfDocument, 0);
            stream.Text.MoveAndGetNext(info => info.Text == "12.34", true, out var number).Should().BeTrue();
            number!.X.Should().BeApproximately(20 + 150 - integerWidth, 0.01);
            renderer.DocumentRenderer.GetRenderInfoFromPage(1)!
                .OfType<ParagraphRenderInfo>().Single().LineCount.Should().Be(1);
        }

        [Fact]
        public void DecimalTabFollowedOnlyByBreakMarkersDoesNotThrow()
        {
            var document = CreateDocument(280);
            var paragraph = document.LastSection.AddParagraph("Lead");
            paragraph.Format.TabStops.AddTabStop(Unit.FromPoint(150), TabAlignment.Decimal);
            paragraph.AddTab();
            paragraph.AddText("\u200B\u200C");
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            renderer.DocumentRenderer.GetRenderInfoFromPage(1)!
                .OfType<ParagraphRenderInfo>().Single().LineCount.Should().Be(1);
        }

        [Theory]
        [InlineData(12, 24)]
        [InlineData(24, 12)]
        public void JoinedTerminalContractionUsesActualPrecedingSpace(int firstSize, int finalSize)
        {
            using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200),
                XGraphicsUnit.Point, XPageDirection.Downwards);
            var firstFont = new XFont("Arial", firstSize);
            var finalFont = new XFont("Arial", finalSize);
            // The preceding space is 12 point, regardless of either joined fragment's size.
            var overrun = 0.75 * measure.MeasureString(" ", new XFont("Arial", 12)).Width;
            var bodyWidth = measure.MeasureString("Lead ", new XFont("Arial", 12)).Width +
                measure.MeasureString("Alpha", firstFont).Width + measure.MeasureString("bet", finalFont).Width -
                overrun;
            var document = CreateDocument(bodyWidth);
            var paragraph = document.LastSection.AddParagraph("Lead ");
            paragraph.Format.Alignment = ParagraphAlignment.Justify;
            paragraph.AddFormattedText("Alpha").Size = firstSize;
            paragraph.AddFormattedText("bet").Size = finalSize;
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.DocumentRenderer.JustifiedSpaceShrinkFactorForParagraph = _ => 0.5;
            renderer.RenderDocument();
            renderer.DocumentRenderer.GetRenderInfoFromPage(1)!
                .OfType<ParagraphRenderInfo>().Single().LineCount.Should().Be(2, "the overrun exceeds half of the actual preceding space width");
        }

        [Theory]
        [InlineData(false, "\u200B", 1)]
        [InlineData(true, "\u200B", 1)]
        [InlineData(false, "\u200C", 1)]
        [InlineData(true, "\u200C", 1)]
        [InlineData(false, " \u200B ", 1)]
        [InlineData(true, " \u200B ", 1)]
        [InlineData(false, " \u200C ", 1)]
        [InlineData(true, " \u200C ", 1)]
        [InlineData(false, "\u200B tail", 2)]
        [InlineData(true, "\u200B tail", 2)]
        [InlineData(false, "\u200C tail", 2)]
        [InlineData(true, "\u200C tail", 2)]
        public void BreakMarkersPreserveTerminalContractionPolicy(bool joined, string suffix, int expectedLines)
        {
            using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200),
                XGraphicsUnit.Point, XPageDirection.Downwards);
            var document = CreateDocument(measure.MeasureString("Lead Alphabet", new XFont("Arial", 12)).Width - 1);
            var paragraph = document.LastSection.AddParagraph("Lead ");
            paragraph.Format.Alignment = ParagraphAlignment.Justify;
            if (joined)
            {
                paragraph.AddFormattedText("Alpha").Color = Colors.Blue;
                paragraph.AddFormattedText("bet").Color = Colors.Red;
            }
            else
                paragraph.AddText("Alphabet");
            paragraph.AddText(suffix);
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.DocumentRenderer.JustifiedSpaceShrinkFactorForParagraph = _ => 0.1;
            renderer.RenderDocument();
            renderer.DocumentRenderer.GetRenderInfoFromPage(1)!
                .OfType<ParagraphRenderInfo>().Single().LineCount.Should().Be(expectedLines);
        }

        [Theory]
        [InlineData("\u200B")]
        [InlineData("\u200C")]
        public void ExplicitZeroWidthBreakIsPreserved(string separator)
        {
            var document = CreateDocument(65);
            document.LastSection.AddParagraph("Lead Alpha" + separator + "bet");
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            AssertPositions(renderer, firstOnLeadLine: true, lastOnLeadLine: false);
        }

        [Theory]
        [InlineData(false, false, "")]
        [InlineData(true, false, "")]
        [InlineData(false, true, "")]
        [InlineData(true, true, "")]
        [InlineData(true, true, " \u200B ")]
        [InlineData(true, true, " \u200C ")]
        public void JoinedWordHonorsFinalFragmentOverhang(bool additive, bool contraction, string suffix)
        {
            using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200),
                XGraphicsUnit.Point, XPageDirection.Downwards);
            var bodyWidth = measure.MeasureString("Lead Alphabet.", new XFont("Arial", 12)).Width -
                (contraction ? 4 : 1);
            var document = CreateDocument(bodyWidth);
            var paragraph = document.LastSection.AddParagraph("Lead ");
            if (contraction)
                paragraph.Format.Alignment = ParagraphAlignment.Justify;
            paragraph.AddFormattedText("Alpha").Color = Colors.Blue;
            paragraph.AddFormattedText("bet.").Color = Colors.Red;
            paragraph.AddText(suffix);
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.DocumentRenderer.LineEndOverhang = (_, word, _) => word == "bet." ? (contraction ? 3 : 2) : null;
            renderer.DocumentRenderer.AdditiveTerminalLineEndOverhang = additive;
            if (contraction)
                renderer.DocumentRenderer.JustifiedSpaceShrinkFactorForParagraph = _ => 0.4;
            renderer.RenderDocument();
            AssertPositions(renderer, additive || !contraction, additive || !contraction, "bet.");
        }

        [Fact]
        public void JoinedWordMovesToOtherSideOfImageOnSameLine()
        {
            var document = CreateDocument(280);
            var section = document.LastSection;
            section.PageSetup.TopMargin = Unit.FromPoint(20);
            var image = section.AddImage(
                "base64:iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4//8/AwAI/AL+p5qgoAAAAABJRU5ErkJggg==");
            image.RelativeHorizontal = RelativeHorizontal.Margin;
            image.RelativeVertical = RelativeVertical.Margin;
            image.Left = Unit.FromPoint(65);
            image.Top = Unit.FromPoint(0);
            image.Width = Unit.FromPoint(60);
            image.Height = Unit.FromPoint(90);
            image.WrapFormat.Style = WrapStyle.BothSides;
            var paragraph = section.AddParagraph("Lead ");
            paragraph.AddFormattedText("Alpha").Color = Colors.Blue;
            paragraph.AddFormattedText("bet").Color = Colors.Red;
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            AssertPositions(renderer, true, true, minimumFirstX: 145);
        }

        static Document CreateDocument(double bodyWidth)
        {
            var document = new Document();
            document.Styles.Normal.Font.Name = "Arial";
            document.Styles.Normal.Font.Size = 12;
            var section = document.AddSection();
            section.PageSetup.PageWidth = Unit.FromPoint(bodyWidth + 40);
            section.PageSetup.LeftMargin = Unit.FromPoint(20);
            section.PageSetup.RightMargin = Unit.FromPoint(20);
            return document;
        }

        static void AssertPositions(PdfDocumentRenderer renderer, bool firstOnLeadLine,
            bool lastOnLeadLine, string lastText = "bet", double minimumFirstX = 20)
        {
            var stream = PdfFileHelper.GetPageContentStreamEnumerator(renderer.PdfDocument, 0);
            stream.Text.MoveAndGetNext(info => info.Text == "Lead", true, out var lead).Should().BeTrue();
            stream.Text.MoveAndGetNext(info => info.Text == "Alpha", true, out var first).Should().BeTrue();
            stream.Text.MoveAndGetNext(info => info.Text == lastText, true, out var last).Should().BeTrue();
            if (firstOnLeadLine)
                first!.Y.Should().BeApproximately(lead!.Y, 0.01);
            else
                first!.Y.Should().BeLessThan(lead!.Y);
            if (lastOnLeadLine)
                last!.Y.Should().BeApproximately(lead!.Y, 0.01);
            else
                last!.Y.Should().BeLessThan(lead!.Y);
            first.X.Should().BeGreaterOrEqualTo(minimumFirstX - 0.01);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void JoinedTerminalWordRetainsConfiguredSpaceContraction(bool trailingSpace)
        {
            using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200),
                XGraphicsUnit.Point, XPageDirection.Downwards);
            var font = new XFont("Arial", 12);
            var bodyWidth = measure.MeasureString("Lead Alphabet", font).Width - 1;
            var document = new Document();
            document.Styles.Normal.Font.Name = "Arial";
            document.Styles.Normal.Font.Size = 12;
            var section = document.AddSection();
            section.PageSetup.PageWidth = Unit.FromPoint(bodyWidth + 40);
            section.PageSetup.LeftMargin = Unit.FromPoint(20);
            section.PageSetup.RightMargin = Unit.FromPoint(20);
            var paragraph = section.AddParagraph("Lead ");
            paragraph.Format.Alignment = ParagraphAlignment.Justify;
            paragraph.AddFormattedText("Alpha").Color = Colors.Blue;
            paragraph.AddFormattedText("bet").Color = Colors.Red;
            if (trailingSpace)
                paragraph.AddText(" ");
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.DocumentRenderer.JustifiedSpaceShrinkFactorForParagraph = _ => 0.1;

            renderer.RenderDocument();

            renderer.DocumentRenderer.GetRenderInfoFromPage(1)!
                .OfType<ParagraphRenderInfo>().Single().LineCount.Should().Be(1);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void ExistingBreakOpportunitiesAndOversizedWordsArePreserved(bool spaceBetweenParts,
            bool oversizedWord)
        {
            var firstPart = oversizedWord ? "i" : "Alpha";
            var lastPart = oversizedWord ? "MMMMMMMM" : "bet";
            var document = new Document();
            document.Styles.Normal.Font.Name = "Arial";
            document.Styles.Normal.Font.Size = 12;
            var section = document.AddSection();
            var bodyWidth = oversizedWord ? 60 : spaceBetweenParts ? 65 : 200;
            section.PageSetup.PageWidth = Unit.FromPoint(bodyWidth + 40);
            section.PageSetup.LeftMargin = Unit.FromPoint(20);
            section.PageSetup.RightMargin = Unit.FromPoint(20);
            var paragraph = section.AddParagraph("Lead ");
            paragraph.AddFormattedText(firstPart).Color = Colors.Blue;
            if (spaceBetweenParts)
                paragraph.AddSpace(1);
            paragraph.AddFormattedText(lastPart).Color = Colors.Red;
            var renderer = new PdfDocumentRenderer { Document = document };

            renderer.RenderDocument();

            renderer.PageCount.Should().Be(1);
            var stream = PdfFileHelper.GetPageContentStreamEnumerator(renderer.PdfDocument, 0);
            stream.Text.MoveAndGetNext(info => info.Text == "Lead", true, out var lead).Should().BeTrue();
            stream.Text.MoveAndGetNext(info => info.Text == firstPart, true, out var first).Should().BeTrue();
            first!.Y.Should().BeApproximately(lead!.Y, 0.01);
            var lines = renderer.DocumentRenderer.GetRenderInfoFromPage(1)!
                .OfType<ParagraphRenderInfo>().Single().LineCount;
            if (spaceBetweenParts || oversizedWord)
                lines.Should().BeGreaterThan(1);
            else
                lines.Should().Be(1);
        }

        [Theory]
        [InlineData(ParagraphAlignment.Left, false)]
        [InlineData(ParagraphAlignment.Justify, false)]
        [InlineData(ParagraphAlignment.Left, true)]
        [InlineData(ParagraphAlignment.Justify, true)]
        public void FormattingBoundaryDoesNotSplitAWordThatFitsOnTheNextLine(
            ParagraphAlignment alignment, bool followingWord)
        {
            using var measure = XGraphics.CreateMeasureContext(new XSize(200, 200),
                XGraphicsUnit.Point, XPageDirection.Downwards);
            var font = new XFont("Arial", 12);
            var wordWidth = measure.MeasureString("Alphabet", font).Width;
            var leadWidth = measure.MeasureString("Lead ", font).Width;
            var bodyWidth = wordWidth + leadWidth / 2;
            (leadWidth + measure.MeasureString("Alpha", font).Width).Should().BeLessThan(bodyWidth);

            var document = new Document();
            document.Styles.Normal.Font.Name = "Arial";
            document.Styles.Normal.Font.Size = 12;
            var section = document.AddSection();
            section.PageSetup.PageWidth = Unit.FromPoint(bodyWidth + 40);
            section.PageSetup.LeftMargin = Unit.FromPoint(20);
            section.PageSetup.RightMargin = Unit.FromPoint(20);
            var paragraph = section.AddParagraph("Lead ");
            paragraph.Format.Alignment = alignment;
            paragraph.AddFormattedText("Alpha").Color = Colors.Blue;
            paragraph.AddFormattedText("bet").Color = Colors.Red;
            if (followingWord)
                paragraph.AddText(" tail");
            var renderer = new PdfDocumentRenderer { Document = document };

            renderer.RenderDocument();

            renderer.PageCount.Should().Be(1);
            var stream = PdfFileHelper.GetPageContentStreamEnumerator(renderer.PdfDocument, 0);
            stream.Text.MoveAndGetNext(info => info.Text == "Lead", true, out var lead).Should().BeTrue();
            stream.Text.MoveAndGetNext(info => info.Text == "Alpha", true, out var first).Should().BeTrue();
            stream.Text.MoveAndGetNext(info => info.Text == "bet", true, out var last).Should().BeTrue();
            first!.Y.Should().BeLessThan(lead!.Y);
            last!.Y.Should().BeApproximately(first.Y, 0.01);
            first.X.Should().BeApproximately(20, 0.01);
            last.X.Should().BeGreaterThan(first.X);
        }
    }
}
