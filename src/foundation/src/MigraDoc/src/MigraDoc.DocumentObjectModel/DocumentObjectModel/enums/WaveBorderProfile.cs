// MigraDoc - Creating Documents on the Fly
// See the LICENSE file in the solution root for more information.

namespace MigraDoc.DocumentObjectModel
{
    /// <summary>Relative geometry for one or two clipped wave-border rails.</summary>
    /// <remarks>All dimensions multiply the nominal border stroke width. The native wave pen and minimum 1.5-point repeat pitch are retained.</remarks>
    public readonly record struct WaveBorderProfile
    {
        WaveBorderProfile(double band, double amplitude, double pitch, double center, double spacing)
        {
            BandMultiplier = band;
            AmplitudeMultiplier = amplitude;
            PitchMultiplier = pitch;
            FirstRailCenterMultiplier = center;
            RailSpacingMultiplier = spacing;
        }

        /// <summary>Gets the full reserved band width multiplier.</summary>
        public double BandMultiplier { get; }
        /// <summary>Gets the excursion on either side of each rail center.</summary>
        public double AmplitudeMultiplier { get; }
        /// <summary>Gets the full repeat-pitch multiplier, before the 1.5-point minimum.</summary>
        public double PitchMultiplier { get; }
        /// <summary>Gets the first rail center's distance from the start of the band.</summary>
        public double FirstRailCenterMultiplier { get; }
        /// <summary>Gets the distance between double-wave rail centers; ignored for a single wave.</summary>
        public double RailSpacingMultiplier { get; }

        /// <summary>Creates finite wave geometry. Rail centers must lie within the reserved band; ink beyond it is clipped.</summary>
        /// <exception cref="ArgumentOutOfRangeException">Band and pitch must be positive; amplitude, center and spacing nonnegative; all values finite.</exception>
        /// <exception cref="ArgumentException">The rail centers lie outside the band.</exception>
        public static WaveBorderProfile Create(double bandMultiplier, double amplitudeMultiplier,
            double pitchMultiplier, double firstRailCenterMultiplier, double railSpacingMultiplier = 0)
        {
            Validate(bandMultiplier, nameof(bandMultiplier), true);
            Validate(amplitudeMultiplier, nameof(amplitudeMultiplier), false);
            Validate(pitchMultiplier, nameof(pitchMultiplier), true);
            Validate(firstRailCenterMultiplier, nameof(firstRailCenterMultiplier), false);
            Validate(railSpacingMultiplier, nameof(railSpacingMultiplier), false);
            if (firstRailCenterMultiplier + railSpacingMultiplier > bandMultiplier)
                throw new ArgumentException("The rail centers must lie within the band.");
            return new(bandMultiplier, amplitudeMultiplier, pitchMultiplier,
                firstRailCenterMultiplier, railSpacingMultiplier);
        }

        static void Validate(double value, string name, bool positive)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || positive && value == 0)
                throw new ArgumentOutOfRangeException(name);
        }

        internal static WaveBorderProfile Resolve(BorderStyle style, double width,
            Func<BorderStyle, double, WaveBorderProfile?>? selector)
        {
            var nominal = style == BorderStyle.DoubleWave
                ? new WaveBorderProfile(2.5, .28, 1.45, .7, 1.1)
                : new WaveBorderProfile(1, .28, 1.45, .5, 0);
            if (width <= 0 || double.IsNaN(width) || double.IsInfinity(width))
                return nominal;
            var selected = selector?.Invoke(style, width);
            if (selected is not { BandMultiplier: > 0, PitchMultiplier: > 0 } profile)
                return nominal;
            if (profile.BandMultiplier * width <= 0 ||
                double.IsInfinity(profile.BandMultiplier * width) ||
                double.IsInfinity(profile.AmplitudeMultiplier * width) ||
                double.IsInfinity(profile.PitchMultiplier * width))
                return nominal;
            return profile;
        }
    }
}
