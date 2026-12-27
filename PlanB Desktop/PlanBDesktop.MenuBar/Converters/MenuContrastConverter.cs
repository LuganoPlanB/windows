// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace PlanBDesktop.MenuBar.Converters
{
    public sealed class MenuContrastConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var preferred = values[1] as Brush ?? SystemColors.MenuTextBrush;
            if (SystemParameters.HighContrast) return SystemColors.WindowTextBrush;

            double darkest, lightest;
            if (values[0] is SolidColorBrush solid)
            {
                darkest = lightest = Luminance(solid.Color);
            }
            else if (values[0] is GradientBrush { GradientStops.Count: > 0 } gradient)
            {
                darkest = 1;
                lightest = 0;
                foreach (var stop in gradient.GradientStops)
                {
                    double luminance = Luminance(stop.Color);
                    darkest = Math.Min(darkest, luminance);
                    lightest = Math.Max(lightest, luminance);
                }
            }
            else
            {
                return preferred;
            }

            return ChooseForeground(preferred, darkest, lightest);
        }

        internal static Brush ChooseForeground(Brush preferred, double darkest, double lightest)
        {
            if (preferred is SolidColorBrush { Color.A: 255, Opacity: 1 } color &&
                Contrast(Luminance(color.Color), darkest, lightest) >= 4.5)
            {
                return preferred;
            }

            return Contrast(1, darkest, lightest) >= Contrast(0, darkest, lightest) ? Brushes.White : Brushes.Black;
        }

        private static double Luminance(Color color) => 0.2126 * color.ScR + 0.7152 * color.ScG + 0.0722 * color.ScB;

        private static double Contrast(double foreground, double darkest, double lightest)
        {
            double nearest = Math.Clamp(foreground, darkest, lightest);
            return (Math.Max(foreground, nearest) + 0.05) / (Math.Min(foreground, nearest) + 0.05);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
