using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Switcher
{
    /// <summary>The color roles from DESIGN.md, for the current Windows theme.</summary>
    internal static class Theme
    {
        private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        public static bool IsLight => Registry.GetValue(PersonalizeKey, "SystemUsesLightTheme", 0) is 1;

        public static ResourceDictionary Create(bool light, bool highContrast)
        {
            var styles = new ResourceDictionary
            {
                Source = new Uri("/GitHubAccountSwitcher;component/Styles.xaml", UriKind.Relative)
            };
            void Add(string role, string lightValue, string darkValue, Color system) => styles[role] = Brush(
                highContrast ? system : (Color)ColorConverter.ConvertFromString(light ? lightValue : darkValue));

            Add("Surface", "#F9F9F9", "#2C2C2C", SystemColors.WindowColor);
            Add("SurfaceHover", "#ECECEC", "#3A3A3A", SystemColors.HighlightColor);
            Add("TextHover", "#1A1A1A", "#FFFFFF", SystemColors.HighlightTextColor);
            Add("MutedHover", "#5A5A5A", "#C8C8C8", SystemColors.HighlightTextColor);
            Add("Field", "#FFFFFF", "#1F1F1F", SystemColors.WindowColor);
            Add("Text", "#1A1A1A", "#FFFFFF", SystemColors.WindowTextColor);
            Add("TextMuted", "#5A5A5A", "#C8C8C8", SystemColors.WindowTextColor);
            Add("Line", "#D6D6D6", "#454545", SystemColors.WindowTextColor);
            Add("ControlLine", "#767676", "#9A9A9A", SystemColors.WindowTextColor);
            Add("Accent", "#005FB8", "#60CDFF", SystemColors.HighlightColor);
            Add("OnAccent", "#FFFFFF", "#00263A", SystemColors.HighlightTextColor);
            Add("Focus", "#1A1A1A", "#FFFFFF", SystemColors.WindowTextColor);
            Add("Success", "#0F6B2F", "#8FE0A0", SystemColors.WindowTextColor);
            Add("Danger", "#B3261E", "#FFB0A8", SystemColors.WindowTextColor);
            return styles;
        }

        public static SolidColorBrush Brush(string color) => Brush((Color)ColorConverter.ConvertFromString(color));

        private static SolidColorBrush Brush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
