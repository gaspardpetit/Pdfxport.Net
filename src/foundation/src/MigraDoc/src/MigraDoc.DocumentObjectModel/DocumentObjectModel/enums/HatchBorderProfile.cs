// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

namespace MigraDoc.DocumentObjectModel
{
    /// <summary>Geometry for the grouped diagonal strokes of a DashDotStroked table border.</summary>
    /// <remarks>Band, stroke and pitch multiply nominal stroke width; the minimum pen width is in points. Native grouping, slope and minimum 0.4-point slot spacing are retained.</remarks>
    public readonly record struct HatchBorderProfile
    {
        HatchBorderProfile(double band, double stroke, double minimum, double pitch)
        {
            BandMultiplier = band;
            StrokeWidthMultiplier = stroke;
            MinimumStrokeWidthPoints = minimum;
            PitchMultiplier = pitch;
        }

        /// <summary>Gets the full reserved band width multiplier.</summary>
        public double BandMultiplier { get; }
        /// <summary>Gets the hatch pen width multiplier before the absolute minimum.</summary>
        public double StrokeWidthMultiplier { get; }
        /// <summary>Gets the minimum hatch pen width in points.</summary>
        public double MinimumStrokeWidthPoints { get; }
        /// <summary>Gets the full eight-slot group pitch multiplier before minimum slot spacing.</summary>
        public double PitchMultiplier { get; }

        /// <summary>Creates finite geometry with positive band, stroke and pitch multipliers and a nonnegative minimum pen width.</summary>
        /// <exception cref="ArgumentOutOfRangeException">A dimension is nonfinite or outside its permitted range.</exception>
        public static HatchBorderProfile Create(double bandMultiplier, double strokeWidthMultiplier,
            double minimumStrokeWidthPoints, double pitchMultiplier)
        {
            Validate(bandMultiplier, nameof(bandMultiplier), true);
            Validate(strokeWidthMultiplier, nameof(strokeWidthMultiplier), true);
            Validate(minimumStrokeWidthPoints, nameof(minimumStrokeWidthPoints), false);
            Validate(pitchMultiplier, nameof(pitchMultiplier), true);
            return new(bandMultiplier, strokeWidthMultiplier, minimumStrokeWidthPoints, pitchMultiplier);
        }

        static void Validate(double value, string name, bool positive)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || positive && value == 0)
                throw new ArgumentOutOfRangeException(name);
        }

        internal static HatchBorderProfile Resolve(BorderStyle style, double width,
            Func<BorderStyle, double, HatchBorderProfile?>? selector)
        {
            var nominal = new HatchBorderProfile(1, .35, .35, 3.84);
            if (width <= 0 || double.IsNaN(width) || double.IsInfinity(width))
                return nominal;
            var selected = selector?.Invoke(style, width);
            if (selected is not { BandMultiplier: > 0, StrokeWidthMultiplier: > 0, PitchMultiplier: > 0 } profile)
                return nominal;
            var band = width * profile.BandMultiplier;
            var pen = Math.Max(profile.MinimumStrokeWidthPoints, width * profile.StrokeWidthMultiplier);
            if (band <= 0 || pen <= 0 || double.IsInfinity(band) || double.IsInfinity(pen) ||
                double.IsInfinity(width * profile.PitchMultiplier))
                return nominal;
            return profile;
        }
    }
}
