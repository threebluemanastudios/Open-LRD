using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace OPEN_LRD.Desktop.Converters
{
    /// <summary>
    /// Converts a boolean value to a <see cref="Visibility"/> value, with optional inverse behavior.
    /// </summary>
    public class BooleanToVisibilityConverter : IValueConverter
    {
        /// <summary>Gets or sets whether to invert the boolean value.</summary>
        public bool IsInverse { get; set; }

        /// <inheritdoc/>
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            bool flag = value is bool b && b;
            if (IsInverse)
            {
                flag = !flag;
            }

            return flag ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <inheritdoc/>
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            bool isVisible = value is Visibility v && v == Visibility.Visible;
            return IsInverse ? !isVisible : isVisible;
        }
    }

    /// <summary>
    /// Converts null/not-null to a <see cref="Visibility"/> value.
    /// </summary>
    public class NullToVisibilityConverter : IValueConverter
    {
        /// <summary>Gets or sets whether to invert the null check.</summary>
        public bool IsInverse { get; set; }

        /// <inheritdoc/>
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            bool isNotNull = value is not null;
            if (IsInverse)
            {
                isNotNull = !isNotNull;
            }

            return isNotNull ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <inheritdoc/>
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>
    /// Maps a trust rating in [0.0, 1.0] to a color brush (red/amber to green/blue).
    /// </summary>
    public class TrustToColorConverter : IValueConverter
    {
        /// <inheritdoc/>
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            double rating = value switch
            {
                double d => d,
                float f => f,
                int i => i,
                _ => 0.5
            };

            rating = Math.Clamp(rating, 0.0, 1.0);

            byte r = (byte)(255 * (1.0 - rating));
            byte g = (byte)(200 * rating);
            byte b = (byte)(50 + 100 * rating);

            return new SolidColorBrush(Color.FromRgb(r, g, b));
        }

        /// <inheritdoc/>
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
