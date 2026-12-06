// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

using System.Globalization;
using PdfSharp;
using PdfSharp.Drawing;
using MigraDoc.DocumentObjectModel;

namespace MigraDoc.Rendering
{
    /// <summary>
    /// Represents a formatted document.
    /// </summary>
    public class FormattedDocument : IAreaProvider
    {
        enum PagePosition
        {
            First,
            Odd,
            Even
        }

        readonly struct HeaderFooterPosition
        {
            internal HeaderFooterPosition(int sectionNr, PagePosition pagePosition)
            {
                _sectionNr = sectionNr;
                _pagePosition = pagePosition;
            }

            public override bool Equals(object? obj)
            {
                if (obj is HeaderFooterPosition hfp)
                {
                    //HeaderFooterPosition hfp = (HeaderFooterPosition)obj;
                    return _sectionNr == hfp._sectionNr && _pagePosition == hfp._pagePosition;
                }
                return false;
            }

            public override int GetHashCode()
                => _sectionNr.GetHashCode() ^ _pagePosition.GetHashCode();

            readonly int _sectionNr;
            readonly PagePosition _pagePosition;
        }

        internal FormattedDocument(Document document, DocumentRenderer documentRenderer)
        {
            _document = document;
            _documentRenderer = documentRenderer;
        }

        /// <summary>
        /// Formats the document by performing line breaks and page breaks.
        /// </summary>
        internal void Format(XGraphics gfx)
        {
            //_bookmarks = new Dictionary<string, FieldInfos.BookmarkInfo>();
            //_pageRenderInfos = new Dictionary<int, List<RenderInfo>>();
            //_pageInfos = new Dictionary<int, PageInfo>();
            //_pageFieldInfos = new Dictionary<int, FieldInfos>();
            //_formattedHeaders = new Dictionary<HeaderFooterPosition, FormattedHeaderFooter>();
            //_formattedFooters = new Dictionary<HeaderFooterPosition, FormattedHeaderFooter>();
            _gfx = gfx;
            _currentPage = 0;
            _sectionNumber = 0;
            PageCount = 0;
            _shownPageNumber = 0;
            _documentRenderer.ProgressCompleted = 0;
            _documentRenderer.ProgressMaximum = 0;
            if (_documentRenderer.HasPrepareDocumentProgress)
            {
                foreach (var section in _document.Sections.Cast<Section>())
                    _documentRenderer.ProgressMaximum += section.Elements.Count;
            }
            foreach (var section in _document.Sections.Cast<Section>())
            {
                _isNewSection = true;
                _currentSection = section;
                ++_sectionNumber;
                _sectionFieldInfos.Clear();
                _sectionFirstOwnedPage = 0;
                _continuousStartY = section.PageSetup.SectionStart == BreakType.BreakContinuous &&
                    _currentPage > 0 && _pageInfos.TryGetValue(_currentPage, out var pageInfo) &&
                    Math.Abs(pageInfo.Width.Point - section.PageSetup.PageWidth.Point) < 0.01 &&
                    Math.Abs(pageInfo.Height.Point - section.PageSetup.PageHeight.Point) < 0.01 &&
                    pageInfo.Orientation == CalcPageOrientation(section.PageSetup) &&
                    _pageRenderInfos.TryGetValue(_currentPage, out var preceding)
                    ? Math.Max(section.PageSetup.TopMargin.Point,
                        preceding.Where(info => info.LayoutInfo.Floating != Floating.None)
                            .Select(info => info.LayoutInfo.ContentArea.Y.Point +
                            info.LayoutInfo.ContentArea.Height.Point +
                            info.LayoutInfo.MarginBottom.Point).DefaultIfEmpty(0).Max())
                    : null;
                _continuousRestartPending = _continuousStartY != null &&
                    section.PageSetup.Values.StartingNumber != null;
                if (NeedsEmptyPage())
                    InsertEmptyPage();

                (_balancedPage, _balancedHeight) = section.PageSetup.BalanceColumns &&
                    section.PageSetup.ColumnCount > 1
                    ? MeasureBalancedColumnHeight(section) : (null, null);
                var formatter = new TopDownFormatter(this, _documentRenderer, section.Elements);
                formatter.FormatOnAreas(gfx, true);
                _balancedPage = null;
                _balancedHeight = null;
                FillSectionPagesInfo();
                _documentRenderer.ProgressCompleted += section.Elements.Count;
            }
            PageCount = _currentPage;
            FillNumPagesInfo();
        }

        internal bool IsBalanceProbe { get; private set; }
        internal bool BalanceProbeFailed { get; set; }
        int? _balancedPage;
        double? _balancedHeight;

        (int? Page, double? Height) MeasureBalancedColumnHeight(Section section)
        {
            var beforeSpacing = section.Elements.OfType<Paragraph>()
                .Select(p => (Paragraph: p, SpaceBefore: p.Format.Values.SpaceBefore)).ToArray();
            (int Page, double Height) MeasureAt(int? limitedPage, double? height)
            {
                var probe = new FormattedDocument(_document, _documentRenderer)
                {
                    _gfx = _gfx,
                    _currentSection = section,
                    _sectionNumber = _sectionNumber,
                    _currentPage = _currentPage,
                    _shownPageNumber = _shownPageNumber,
                    _isNewSection = true,
                    _continuousStartY = _continuousStartY,
                    _continuousRestartPending = _continuousRestartPending,
                    IsBalanceProbe = true,
                    _balancedPage = limitedPage,
                    _balancedHeight = height
                };
                foreach (var bottom in _physicalPageBodyBottoms)
                    probe._physicalPageBodyBottoms.Add(bottom.Key, bottom.Value);
                if (_pageWrapExclusions != null)
                    probe._pageWrapExclusions = _pageWrapExclusions;
                foreach (var bookmark in _bookmarks)
                    probe._bookmarks.Add(bookmark.Key, bookmark.Value);
                try
                {
                    _documentRenderer.PreserveListNumbering(() =>
                        new TopDownFormatter(probe, _documentRenderer, section.Elements)
                            .FormatOnAreas(_gfx, true));
                    return probe.BalanceProbeFailed ? (int.MaxValue, 0) :
                        (probe._currentPage, probe.CalcColumnRect(probe._currentPage, 0).Height.Point);
                }
                finally
                {
                    foreach (var (paragraph, spaceBefore) in beforeSpacing)
                        paragraph.Format.Values.SpaceBefore = spaceBefore;
                }
            }

            // Read the ordinary final-page height with the probe's section and
            // displayed-page state, including restarted numbering and footer variants.
            var (finalPage, fullHeight) = MeasureAt(null, null);
            if (finalPage == int.MaxValue)
                return (null, null);
            if (MeasureAt(finalPage, fullHeight).Page != finalPage)
                return (null, null);
            var lower = 0.0;
            var upper = fullHeight;
            // Keep a successful upper bound; an unfit first element in a
            // speculative short area must not use oversized-element fallback.
            for (var iteration = 0; iteration < 12; iteration++)
            {
                var middle = (lower + upper) / 2;
                if (MeasureAt(finalPage, middle).Page == finalPage)
                    upper = middle;
                else
                    lower = middle;
            }
            return (finalPage, upper);
        }

        PagePosition CurrentPagePosition
        {
            get
            {
                if (_isNewSection || _currentPage == _sectionFirstOwnedPage)
                    return PagePosition.First;

                // Choose header and footer based on the shown page number, not the physical page number.
                if (_shownPageNumber % 2 == 0)
                    return PagePosition.Even;
                return PagePosition.Odd;
            }
        }

        void FormatHeadersFooters()
        {
            var headers = _currentSection.Values.Headers;
            if (headers != null)
            {
                var pagePos = CurrentPagePosition;
                var hfp = new HeaderFooterPosition(_sectionNumber, pagePos);
                if (!_formattedHeaders.ContainsKey(hfp))
                    FormatHeader(hfp, ChooseHeaderFooter(headers, pagePos));
            }

            var footers = _currentSection.Values.Footers;
            if (footers != null)
            {
                var pagePos = CurrentPagePosition;
                var hfp = new HeaderFooterPosition(_sectionNumber, pagePos);
                if (!_formattedFooters.ContainsKey(hfp))
                    FormatFooter(hfp, ChooseHeaderFooter(footers, pagePos));
            }
        }

        void FormatHeader(HeaderFooterPosition hfp, HeaderFooter? header)
        {
            if (header != null && !_formattedHeaders.ContainsKey(hfp))
            {
                var formattedHeaderFooter = new FormattedHeaderFooter(header, _documentRenderer, _currentFieldInfos, this)
                {
                    ContentRect = GetHeaderArea(_currentSection, _currentPage)
                };
                formattedHeaderFooter.Format(_gfx);
                _formattedHeaders.Add(hfp, formattedHeaderFooter);
            }
        }

        void FormatFooter(HeaderFooterPosition hfp, HeaderFooter? footer)
        {
            if (footer != null && !_formattedFooters.ContainsKey(hfp))
            {
                var formattedHeaderFooter = new FormattedHeaderFooter(footer, _documentRenderer, _currentFieldInfos, this);
                formattedHeaderFooter.ContentRect = GetFooterArea(_currentSection, _currentPage);
                formattedHeaderFooter.Format(_gfx);
                _formattedFooters.Add(hfp, formattedHeaderFooter);
            }
        }

        /// <summary>
        /// Fills the number pages information after formatting the document.
        /// </summary>
        void FillNumPagesInfo()
        {
            foreach (var fields in _allFieldInfos)
                fields.NumPages = PageCount;
        }

        /// <summary>
        /// Updates every field context, including sections sharing a physical page.
        /// </summary>
        void FillSectionPagesInfo()
        {
            foreach (var fields in _sectionFieldInfos)
                fields.SectionPages = _sectionPages;
        }

        // Header/footer shapes use page margins, independently of body exclusions.
        internal void FormatHeaderFooter(int page, Action format)
        {
            var previousPage = _headerFooterPage;
            _headerFooterPage = page;
            try
            {
                format();
            }
            finally
            {
                _headerFooterPage = previousPage;
            }
        }

        int? _headerFooterPage;

        Rectangle CalcContentRect(int page)
        {
            page = _headerFooterPage ?? page;
            var pageSetup = _currentSection.PageSetup;
            XUnitPt width = pageSetup.PageWidth.Point;

            width -= pageSetup.RightMargin.Point;
            width -= pageSetup.LeftMargin.Point;

            XUnitPt height = pageSetup.PageHeight.Point;

            height -= pageSetup.TopMargin.Point;
            height -= pageSetup.BottomMargin.Point;
            var continuingBody = _continuousStartY != null && page == _currentPage &&
                _physicalPageBodyBottoms.TryGetValue(page, out _);
            if (_headerFooterPage == null && continuingBody)
                height = _physicalPageBodyBottoms[page] - pageSetup.TopMargin.Point;
            if (_headerFooterPage == null && !continuingBody)
            {
                // A bottom-aligned footer can grow above the nominal bottom margin.
                // Keep body lines out of the area occupied by its formatted content.
                var pageOffset = page - _currentPage;
                var shownPageNumber = _shownPageNumber + pageOffset;
                var pagePosition = page == _sectionFirstOwnedPage ||
                    _sectionFirstOwnedPage == 0 && pageOffset == 1 ? PagePosition.First :
                    shownPageNumber % 2 == 0 ? PagePosition.Even : PagePosition.Odd;
                var footerPosition = new HeaderFooterPosition(_sectionNumber, pagePosition);
                _formattedFooters.TryGetValue(footerPosition, out var formattedFooter);
                if (pageOffset != 0)
                {
                    // Lookahead may reach a footer variant that has not been formatted yet.
                    // Use target-page fields without caching speculative layout or changing current state.
                    var footer = ChooseHeaderFooter(_currentSection.Values.Footers, pagePosition, shownPageNumber);
                    formattedFooter = null;
                    if (footer != null)
                    {
                        var fields = new FieldInfos(new Dictionary<string, FieldInfos.BookmarkInfo>(_bookmarks))
                        {
                            PhysicalPageNr = page,
                            DisplayPageNr = shownPageNumber,
                            Section = _sectionNumber
                        };
                        formattedFooter = new FormattedHeaderFooter(footer, _documentRenderer, fields, this)
                        {
                            ContentRect = GetFooterArea(_currentSection, page)
                        };
                        _documentRenderer.PreserveListNumbering(() => formattedFooter.Format(_gfx));
                    }
                }
                if (formattedFooter != null)
                {
                    // Only flowing items are moved by footer bottom alignment.
                    // Empty footers and absolute-positioned shapes reserve no body space.
                    var footerInfos = formattedFooter.GetRenderInfos();
                    var flowingInfos = footerInfos
                        .Where(info => info.LayoutInfo.Floating != Floating.None).ToArray();
                    if (flowingInfos.Length > 0)
                    {
                        // Match RenderFooter's offset, including absolute items in its total height.
                        var alignedTop = pageSetup.PageHeight.Point - pageSetup.FooterDistance.Point -
                            RenderInfo.GetTotalHeight(footerInfos);
                        var offsetY = footerInfos[0].LayoutInfo.ContentArea.Y.Point - alignedTop;
                        var footerTop = flowingInfos.Min(info => info.LayoutInfo.ContentArea.Y.Point) - offsetY;
                        height = Math.Min(height, footerTop - pageSetup.TopMargin.Point);
                    }
                }
                var reservation = _documentRenderer.BodyBottomReservation?.Invoke(page) ?? 0;
                if (double.IsNaN(reservation) || double.IsInfinity(reservation) || reservation < 0 ||
                    (reservation > 0 && reservation >= height.Point))
                    throw new ArgumentOutOfRangeException(nameof(DocumentRenderer.BodyBottomReservation),
                        reservation, "A reservation must be finite, nonnegative, and leave positive body height.");
                height -= reservation;
            }
            XUnitPt x;
            XUnitPt y = pageSetup.TopMargin.Point;
            if (pageSetup.MirrorMargins)
                x = page % 2 == 0 ? pageSetup.RightMargin.Point : pageSetup.LeftMargin.Point;
            else
                x = pageSetup.LeftMargin.Point;
            return new Rectangle(x, y, width, height);
        }

        Rectangle CalcColumnRect(int page, int column)
        {
            var rect = CalcContentRect(page);
            // Header/footer shapes always align to the complete margin area.
            if (_headerFooterPage != null)
                return rect;
            var setup = _currentSection.PageSetup;
            var count = setup.ColumnCount;
            var spacing = setup.ColumnSpacing.Point;
            if (count < 1)
                throw new ArgumentOutOfRangeException(nameof(PageSetup.ColumnCount));
            if (double.IsNaN(spacing) || double.IsInfinity(spacing) || spacing < 0)
                throw new ArgumentOutOfRangeException(nameof(PageSetup.ColumnSpacing));
            var widths = setup.ColumnWidthsPoints;
            var gaps = setup.ColumnGapsPoints;
            if (widths != null && (widths.Length != count ||
                widths.Any(w => double.IsNaN(w) || double.IsInfinity(w) || w <= 0)))
                throw new ArgumentOutOfRangeException(nameof(PageSetup.ColumnWidthsPoints));
            if (gaps != null && (gaps.Length != count - 1 ||
                gaps.Any(g => double.IsNaN(g) || double.IsInfinity(g) || g < 0)))
                throw new ArgumentOutOfRangeException(nameof(PageSetup.ColumnGapsPoints));
            var totalGap = gaps?.Sum() ?? spacing * (count - 1);
            var width = widths?[column] ?? (rect.Width.Point - totalGap) / count;
            var usedWidth = (widths?.Sum() ?? width * count) + totalGap;
            if ((widths != null || gaps != null) &&
                (double.IsNaN(usedWidth) || double.IsInfinity(usedWidth) ||
                 width <= 0 || usedWidth > rect.Width.Point + 0.001))
                throw new ArgumentOutOfRangeException(nameof(PageSetup.ColumnWidthsPoints),
                    "Column widths and gaps must fit inside the body width.");
            if (count > 1 && (double.IsNaN(width) || double.IsInfinity(width) || width <= 0))
                throw new ArgumentOutOfRangeException(nameof(PageSetup.ColumnSpacing),
                    "Column gaps must leave positive body width.");
            var x = rect.X.Point;
            for (var index = 0; index < column; index++)
                x += (widths?[index] ?? width) + (gaps?[index] ?? spacing);
            var startY = page == _currentPage ? _continuousStartY ?? rect.Y.Point : rect.Y.Point;
            var availableHeight = rect.Y + rect.Height - startY;
            return new Rectangle(x, startY, width,
                _balancedPage == page && _balancedHeight is { } height
                    ? Math.Min(availableHeight, height) : availableHeight);
        }

        readonly Dictionary<int, double> _physicalPageBodyBottoms = new();
        readonly List<FieldInfos> _allFieldInfos = new();
        readonly List<FieldInfos> _sectionFieldInfos = new();
        SideExclusionArea? _pageWrapExclusions;

        internal void StoreWrapExclusions(SideExclusionArea exclusions)
            => _pageWrapExclusions = exclusions;

        Area GetColumnArea(int page, int column)
        {
            var rect = CalcColumnRect(page, column);
            return page == _currentPage && _pageWrapExclusions != null
                ? _pageWrapExclusions.OnArea(rect) : rect;
        }

        internal bool IsLaterColumn => _currentColumn > 0;

        internal bool HasFlowInPreviousColumns => IsLaterColumn &&
            _pageRenderInfos.TryGetValue(_currentPage, out var infos) &&
            infos.Any(info => info.LayoutInfo.VerticalReference == VerticalReference.PreviousElement);

        // Explicit page breaks skip all remaining columns on the physical page.
        internal void EndColumnsOnPage() => _currentColumn = _currentSection.PageSetup.ColumnCount - 1;
        int _sectionFirstOwnedPage;
        bool _continuousRestartPending;
        double? _continuousStartY;
        internal bool IsContinuingPage => _continuousStartY is not null;

        // Oversized-element fallback is bounded by the full body, independently
        // of the remaining shared-page space or a balanced column's height.
        internal XUnitPt FullBodyHeight => CalcContentRect(_currentPage).Height;

        /// <summary>
        /// Gets the rendering information for the page content.
        /// </summary>
        /// <param name="page">The page to render.</param>
        /// <returns>Rendering information for the page content.</returns>
        public RenderInfo[]? GetRenderInfos(int page)
        {
            if (_pageRenderInfos.ContainsKey(page))
                return (_pageRenderInfos[page]).ToArray();
            return null;
        }
        readonly Dictionary<int, List<RenderInfo>> _pageRenderInfos = new();

        /// <summary>
        /// Gets a formatted header/footer object for header of the given page.
        /// </summary>
        /// <param name="page">The physical page the header shall appear on.</param>
        /// <returns>The required header, null if none exists to render.</returns>
        internal FormattedHeaderFooter? GetFormattedHeader(int page)
        {
            // Section parity padding pages have no field information or story.
            if (IsEmptyPage(page))
                return null;
            var fieldInfos = _pageFieldInfos[page];
            int logicalPage = fieldInfos.DisplayPageNr;

            var pagePos = logicalPage % 2 == 0 ? PagePosition.Even : PagePosition.Odd;

            if (page == 1)
                pagePos = PagePosition.First;
            else //page > 1
            {
                if (IsEmptyPage(page - 1)) // these empty pages only occur between sections.
                    pagePos = PagePosition.First;
                else
                {
                    FieldInfos prevFieldInfos = _pageFieldInfos[page - 1];
                    if (fieldInfos.Section != prevFieldInfos.Section)
                        pagePos = PagePosition.First;
                }
            }

            var hfp = new HeaderFooterPosition(fieldInfos.Section, pagePos);
            if (_formattedHeaders.ContainsKey(hfp))
                return _formattedHeaders[hfp];
            return null;
        }

        /// <summary>
        /// Gets a formatted header/footer object for footer of the given page.
        /// </summary>
        /// <param name="page">The physical page the footer shall appear on.</param>
        /// <returns>The required footer, null if none exists to render.</returns>
        internal FormattedHeaderFooter? GetFormattedFooter(int page)
        {
            // Section parity padding pages have no field information or story.
            if (IsEmptyPage(page))
                return null;
            var fieldInfos = _pageFieldInfos[page];
            int logicalPage = fieldInfos.DisplayPageNr;

            var pagePos = logicalPage % 2 == 0 ? PagePosition.Even : PagePosition.Odd;

            if (page == 1)
                pagePos = PagePosition.First;
            else //page > 1
            {
                if (IsEmptyPage(page - 1)) // these empty pages only occur between sections.
                    pagePos = PagePosition.First;
                else
                {
                    var prevFieldInfos = _pageFieldInfos[page - 1];
                    if (fieldInfos.Section != prevFieldInfos.Section)
                        pagePos = PagePosition.First;
                }
            }

            var hfp = new HeaderFooterPosition(fieldInfos.Section, pagePos);
            if (_formattedFooters.ContainsKey(hfp))
                return _formattedFooters[hfp];
            return null;
        }

        Rectangle GetHeaderArea(Section section, int page)
        {
            var pageSetup = section.PageSetup;
            XUnitPt xPos;
            if (pageSetup.MirrorMargins && page % 2 == 0)
                xPos = pageSetup.RightMargin.Point;
            else
                xPos = pageSetup.LeftMargin.Point;

            XUnitPt width = pageSetup.PageWidth.Point;
            width -= (pageSetup.LeftMargin + pageSetup.RightMargin).Point;

            XUnitPt yPos = pageSetup.HeaderDistance.Point;
            XUnitPt height = (pageSetup.TopMargin - pageSetup.HeaderDistance).Point;
            return new Rectangle(xPos, yPos, width, height);
        }

        internal Rectangle GetHeaderArea(int page)
        {
            var fieldInfos = _pageFieldInfos[page];
            var section = _document.Sections[fieldInfos.Section - 1];
            return GetHeaderArea(section, page);
        }

        internal Rectangle GetFooterArea(int page)
        {
            var fieldInfos = _pageFieldInfos[page];
            var section = _document.Sections[fieldInfos.Section - 1];
            return GetFooterArea(section, page);
        }

        Rectangle GetFooterArea(Section section, int page)
        {
            var pageSetup = section.PageSetup;
            XUnitPt xPos;
            if (pageSetup.MirrorMargins && page % 2 == 0)
                xPos = pageSetup.RightMargin.Point;
            else
                xPos = pageSetup.LeftMargin.Point;

            XUnitPt width = pageSetup.PageWidth.Point;
            width -= (pageSetup.LeftMargin + pageSetup.RightMargin).Point;
            XUnitPt yPos = pageSetup.PageHeight.Point;

            yPos -= pageSetup.BottomMargin.Point;
            XUnitPt height = (pageSetup.BottomMargin - pageSetup.FooterDistance).Point;
            return new Rectangle(xPos, yPos, width, height);
        }

        HeaderFooter? ChooseHeaderFooter(HeadersFooters? hfs, PagePosition pagePos, int? shownPageNumber = null)
        {
            if (hfs == null)
                return null;

            PageSetup pageSetup = _currentSection.PageSetup;

            if (pagePos == PagePosition.First)
            {
                if (pageSetup.DifferentFirstPageHeaderFooter)
                    return hfs.Values.FirstPage;
            }
            if (pagePos == PagePosition.Even || (shownPageNumber ?? _shownPageNumber) % 2 == 0)
            {
                if (pageSetup.OddAndEvenPagesHeaderFooter)
                    return hfs.Values.EvenPage;
            }
            return hfs.Values.Primary;
        }

        /// <summary>
        /// Gets the number of pages of the document.
        /// </summary>
        public int PageCount { get; private set; }

        /// <summary>
        /// Gets information about the specified page.
        /// </summary>
        /// <param name="page">The page the information is asked for.</param>
        /// <returns>The page information.</returns>
        public PageInfo GetPageInfo(int page)
        {
            if (page < 1 || page > PageCount)
                throw new ArgumentOutOfRangeException(nameof(page), page, page.ToString(CultureInfo.InvariantCulture));

            return _pageInfos[page];
        }

        #region IAreaProvider Members

        Area IAreaProvider.GetNextArea()
        {
            if (_isNewSection)
                _sectionPages = 0;

            var columnCount = Math.Max(1, _currentSection.PageSetup.ColumnCount);
            if (_isNewSection && _continuousStartY is not null)
            {
                _currentColumn = 0;
                // Count the shared page only once it receives section content.
                InitFieldInfos();
            }
            else if (_isNewSection || _currentColumn >= columnCount - 1)
            {
                _currentColumn = 0;
                _continuousStartY = null;
                _pageWrapExclusions = null;
                ++_currentPage;
                ++_shownPageNumber;
                // A restart belongs to the first page that actually receives
                // section content, even if no element fit on the shared page.
                if (_continuousRestartPending)
                    _shownPageNumber = _currentSection.PageSetup.StartingNumber;
                _continuousRestartPending = false;
                ++_sectionPages;
                InitFieldInfos();
                if (_sectionFirstOwnedPage == 0)
                    _sectionFirstOwnedPage = _currentPage;
                FormatHeadersFooters();
                var body = CalcContentRect(_currentPage);
                _physicalPageBodyBottoms[_currentPage] = body.Y.Point + body.Height.Point;
            }
            else
                ++_currentColumn;
            _isNewSection = false;
            return GetColumnArea(_currentPage, _currentColumn);
        }

        int _currentPage;
        int _currentColumn;

        Area IAreaProvider.ProbeNextArea()
            => _isNewSection && _continuousStartY is not null
                ? GetColumnArea(_currentPage, 0)
                : _isNewSection || _currentColumn >= Math.Max(1, _currentSection.PageSetup.ColumnCount) - 1
                ? GetColumnArea(_currentPage + 1, 0)
                : GetColumnArea(_currentPage, _currentColumn + 1);

        void InitFieldInfos()
        {
            _currentFieldInfos = new(_bookmarks)
            {
                PhysicalPageNr = _currentPage,
                Section = _sectionNumber
            };

            if (_isNewSection && _currentSection.PageSetup.Values.StartingNumber is not null)
                _shownPageNumber = _currentSection.PageSetup.StartingNumber;

            _currentFieldInfos.DisplayPageNr = _shownPageNumber;
            _allFieldInfos.Add(_currentFieldInfos);
            _sectionFieldInfos.Add(_currentFieldInfos);
        }

        void IAreaProvider.StoreRenderInfos(List<RenderInfo> renderInfos)
        {
            foreach (var info in renderInfos)
                info.FieldInfos = _currentFieldInfos;
            if (renderInfos.Any(info => !info.FormatInfo.IsEmpty))
            {
                if (_continuousStartY != null && _sectionPages == 0)
                    ++_sectionPages;
                _continuousRestartPending = false;
            }
            if (_pageRenderInfos.TryGetValue(_currentPage, out var existing))
            {
                existing.AddRange(renderInfos);
                return;
            }
            _pageRenderInfos.Add(_currentPage, renderInfos);
            var pageSize = CalcPageSize(_currentSection.PageSetup);
            var pageOrientation = CalcPageOrientation(_currentSection.PageSetup);
            var pageInfo = new PageInfo(pageSize.Width, pageSize.Height, pageOrientation);
            _pageInfos.Add(_currentPage, pageInfo);
            _pageFieldInfos.Add(_currentPage, _currentFieldInfos);
        }

        PageOrientation CalcPageOrientation(PageSetup _)
        {
            var pageOrientation = PageOrientation.Portrait;
            if (_currentSection.PageSetup.Orientation == Orientation.Landscape)
                pageOrientation = PageOrientation.Landscape;

            return pageOrientation;
        }

        XSize CalcPageSize(PageSetup pageSetup)
            => new((float_)pageSetup.PageWidth.Point, (float_)pageSetup.PageHeight.Point);

        bool IAreaProvider.PositionHorizontally(LayoutInfo layoutInfo)
        {
            return layoutInfo.HorizontalReference switch
            {
                HorizontalReference.PageMargin => PositionHorizontallyToMargin(layoutInfo),
                HorizontalReference.AreaBoundary => PositionHorizontallyToMargin(layoutInfo),
                HorizontalReference.Page => PositionHorizontallyToPage(layoutInfo),
                _ => false
            };
        }

        /// <summary>
        /// Gets the alignment depending on the currentPage for the alignments "Outside" and "Inside".
        /// </summary>
        /// <param name="alignment">The original alignment.</param>
        /// <returns>The alignment depending on the currentPage for the alignments "Outside" and "Inside".</returns>
        ElementAlignment GetCurrentAlignment(ElementAlignment alignment)
        {
            var align = alignment;

            align = align switch
            {
                ElementAlignment.Inside => (_headerFooterPage ?? _currentPage) % 2 == 0 ? ElementAlignment.Far : ElementAlignment.Near,
                ElementAlignment.Outside => (_headerFooterPage ?? _currentPage) % 2 == 0 ? ElementAlignment.Near : ElementAlignment.Far,
                _ => align
            };
            return align;
        }

        bool PositionHorizontallyToMargin(LayoutInfo layoutInfo)
        {
            var rect = layoutInfo.HorizontalReference == HorizontalReference.AreaBoundary
                ? CalcColumnRect(_currentPage, _currentColumn)
                : CalcContentRect(_currentPage);
            var align = GetCurrentAlignment(layoutInfo.HorizontalAlignment);

            switch (align)
            {
                case ElementAlignment.Near:
                    // Shape layout starts at the supplied column origin. A
                    // page-margin reference must use the physical margin even
                    // when Left is zero or no offset was explicitly supplied.
                    if (layoutInfo.HorizontalReference == HorizontalReference.PageMargin)
                        layoutInfo.ContentArea.X = rect.X;
                    if (layoutInfo.HasExplicitLeft || layoutInfo.Left != 0)
                    {
                        layoutInfo.ContentArea.X += layoutInfo.Left;
                        return true;
                    }
                    if (layoutInfo.MarginLeft != 0)
                    {
                        layoutInfo.ContentArea.X += layoutInfo.MarginLeft;
                        return true;
                    }
                    return layoutInfo.HorizontalReference == HorizontalReference.PageMargin;

                case ElementAlignment.Far:
                    XUnitPt xPos = rect.X + rect.Width;
                    xPos -= layoutInfo.ContentArea.Width;
                    xPos -= layoutInfo.MarginRight;
                    layoutInfo.ContentArea.X = xPos;
                    return true;

                case ElementAlignment.Center:
                    xPos = rect.Width;
                    xPos -= layoutInfo.ContentArea.Width;
                    xPos = rect.X + xPos / 2;
                    layoutInfo.ContentArea.X = xPos;
                    return true;
            }
            return false;
        }

        bool PositionHorizontallyToPage(LayoutInfo layoutInfo)
        {
            XUnitPt xPos;
            var align = GetCurrentAlignment(layoutInfo.HorizontalAlignment);
            switch (align)
            {
                case ElementAlignment.Near:
#if true
                    // Attempt to make it compatible with MigraDoc CPP.
                    // Ignore layoutInfo.Left if absolute position is specified in layoutInfo.MarginLeft.
                    // Use layoutInfo.Left if layoutInfo.MarginLeft is 0.
                    // TODO_OLD We would need HasValue for XUnitPt to determine whether a value was assigned.
                    if (layoutInfo.HorizontalReference is HorizontalReference.Page or HorizontalReference.PageMargin)
                        xPos = layoutInfo.MarginLeft != 0 ? layoutInfo.MarginLeft : layoutInfo.Left;
                    else
                        xPos = Math.Max(layoutInfo.MarginLeft, layoutInfo.Left);
#else
                    if (layoutInfo.HorizontalReference == HorizontalReference.Page ||
                      layoutInfo.HorizontalReference == HorizontalReference.PageMargin)
                        xPos = layoutInfo.MarginLeft; // ignore layoutInfo.Left if absolute position is specified
                    else
                        xPos = Math.Max(layoutInfo.MarginLeft, layoutInfo.Left);
#endif
                    layoutInfo.ContentArea.X = xPos;
                    break;

                case ElementAlignment.Far:
                    xPos = _currentSection.PageSetup.PageWidth.Point;
                    xPos -= layoutInfo.ContentArea.Width;
                    xPos -= layoutInfo.MarginRight;
                    layoutInfo.ContentArea.X = xPos;
                    break;

                case ElementAlignment.Center:
                    xPos = _currentSection.PageSetup.PageWidth.Point;
                    xPos -= layoutInfo.ContentArea.Width;
                    xPos /= 2;
                    layoutInfo.ContentArea.X = xPos;
                    break;
            }
            return true;
        }

        bool PositionVerticallyToMargin(LayoutInfo layoutInfo)
        {
            Rectangle rect = CalcContentRect(_currentPage);
            XUnitPt yPos;
            switch (layoutInfo.VerticalAlignment)
            {
                case ElementAlignment.Near:
                    yPos = rect.Y;
                    if (layoutInfo.Top == 0)
                        yPos += layoutInfo.MarginTop;
                    else
                        yPos += layoutInfo.Top;
                    layoutInfo.ContentArea.Y = yPos;
                    break;

                case ElementAlignment.Far:
                    yPos = rect.Y + rect.Height;
                    yPos -= layoutInfo.ContentArea.Height;
                    yPos -= layoutInfo.MarginBottom;
                    layoutInfo.ContentArea.Y = yPos;
                    break;

                case ElementAlignment.Center:
                    yPos = rect.Height;
                    yPos -= layoutInfo.ContentArea.Height;
                    yPos = rect.Y + yPos / 2;
                    layoutInfo.ContentArea.Y = yPos;
                    break;
            }
            return true;
        }

        bool NeedsEmptyPage()
        {
            int nextPage = _currentPage + 1;
            var pageSetup = _currentSection.PageSetup;
            bool startOnEvenPage = pageSetup.SectionStart == BreakType.BreakEvenPage;
            bool startOnOddPage = pageSetup.SectionStart == BreakType.BreakOddPage;

            if (startOnOddPage)
                return nextPage % 2 == 0;
            if (startOnEvenPage)
                return nextPage % 2 == 1;

            return false;
        }

        void InsertEmptyPage()
        {
            ++_currentPage;
            ++_shownPageNumber;
            _emptyPages.Add(_currentPage, null);

            var pageSize = CalcPageSize(_currentSection.PageSetup);
            var pageOrientation = CalcPageOrientation(_currentSection.PageSetup);
            var pageInfo = new PageInfo(pageSize.Width, pageSize.Height, pageOrientation);
            _pageInfos.Add(_currentPage, pageInfo);
        }

        bool PositionVerticallyToPage(LayoutInfo layoutInfo)
        {
            XUnitPt yPos;
            switch (layoutInfo.VerticalAlignment)
            {
                case ElementAlignment.Near:
                    yPos = Math.Max(layoutInfo.MarginTop, layoutInfo.Top);
                    layoutInfo.ContentArea.Y = yPos;
                    break;

                case ElementAlignment.Far:
                    yPos = _currentSection.PageSetup.PageHeight.Point;
                    yPos -= layoutInfo.ContentArea.Height;
                    yPos -= layoutInfo.MarginBottom;
                    layoutInfo.ContentArea.Y = yPos;
                    break;

                case ElementAlignment.Center:
                    yPos = _currentSection.PageSetup.PageHeight.Point;
                    yPos -= layoutInfo.ContentArea.Height;
                    yPos /= 2;
                    layoutInfo.ContentArea.Y = yPos;
                    break;
            }
            return true;
        }

        bool IAreaProvider.PositionVertically(LayoutInfo layoutInfo)
        {
            return layoutInfo.VerticalReference switch
            {
                VerticalReference.PreviousElement => false,
                VerticalReference.AreaBoundary => PositionVerticallyToMargin(layoutInfo),
                VerticalReference.PageMargin => PositionVerticallyToMargin(layoutInfo),
                VerticalReference.Page => PositionVerticallyToPage(layoutInfo),
                _ => false
            };
        }

        internal FieldInfos GetFieldInfos(int page)
            => _pageFieldInfos[page];

        FieldInfos IAreaProvider.AreaFieldInfos => _currentFieldInfos;

        bool IAreaProvider.IsAreaBreakBefore(LayoutInfo layoutInfo)
            => layoutInfo.PageBreakBefore;

        internal bool IsEmptyPage(int page)
            => _emptyPages.ContainsKey(page);

        #endregion

        int _sectionPages;
        int _shownPageNumber;
        int _sectionNumber;
        Section _currentSection = null!;  // Set in foreach loop.
        bool _isNewSection;
        FieldInfos _currentFieldInfos = null!;  // Set in InitFieldInfos.
        readonly Dictionary<string, FieldInfos.BookmarkInfo> _bookmarks = [];
        readonly Dictionary<int, FieldInfos> _pageFieldInfos = [];
        readonly Dictionary<HeaderFooterPosition, FormattedHeaderFooter> _formattedHeaders = [];
        readonly Dictionary<HeaderFooterPosition, FormattedHeaderFooter> _formattedFooters = [];
        readonly DocumentRenderer _documentRenderer;
        readonly Dictionary<int, PageInfo> _pageInfos = [];
        readonly Dictionary<int, object?> _emptyPages = [];
        readonly Document _document;
        XGraphics _gfx = null!;  // Set in Format
    }
}
