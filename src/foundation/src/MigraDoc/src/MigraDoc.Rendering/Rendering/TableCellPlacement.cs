using PdfSharp.Drawing;

namespace MigraDoc.Rendering
{
    /// <summary>
    /// Resolved table geometry in points, supplied to a cell placement callback.
    /// Rectangles use page coordinates with Y increasing downward.
    /// </summary>
    public readonly record struct TableCellPlacementContext(
        XRect GridRect,
        XRect DefaultPaintRect,
        double ColumnWidth,
        double RowPitch,
        double RowTopBand,
        double RowBottomBand,
        double LeftBand,
        double RightBand,
        double TopBand,
        double BottomBand,
        double LeftPadding)
    {
        /// <summary>
        /// Gets the smallest positive effective border band incident on this
        /// cell's logical top-row boundary, in points, or zero when none exists.
        /// </summary>
        /// <remarks>
        /// The measurement includes the boundary edges of cells above and below
        /// the row, including independent edges in spaced tables. It describes
        /// the logical row boundary rather than a repeated header's page position.
        /// </remarks>
        public double RowTopNarrowestBand { get; init; }

        /// <summary>
        /// Gets the zero-based first body row index in the current table fragment,
        /// inclusive. Actively repeated heading rows are excluded from this interval.
        /// </summary>
        public int FragmentStartRowIndex { get; init; }

        /// <summary>
        /// Gets the zero-based last body row index in the current table fragment,
        /// inclusive. Repeated heading cells can lie outside the body row interval.
        /// </summary>
        public int FragmentEndRowIndex { get; init; }

        /// <summary>
        /// Gets whether this body row interval follows an earlier fragment of the
        /// same table, including an earlier column on the same physical page.
        /// Moving the first fragment to a later page does not make it a continuation.
        /// </summary>
        public bool IsContinuation { get; init; }
    }

    /// <summary>
    /// Optional cell paint and content placement in page points.
    /// Null members retain their default placement.
    /// </summary>
    public readonly record struct TableCellPlacement(
        XRect? PaintRect = null,
        XRect? ContentRect = null,
        double? ContentLeftPadding = null);
}
