using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Simplenote.WinUI.Controls
{
    internal static class NativeMarkdownTheme
    {
        public static MarkdownThemes Create(double fontSize, bool isDark, Color accent)
        {
            SolidColorBrush text = new(isDark ? Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xE4, 0x00, 0x00, 0x00));
            SolidColorBrush secondary = new(isDark ? Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x9E, 0x00, 0x00, 0x00));
            SolidColorBrush subtle = new(isDark ? Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0D, 0x00, 0x00, 0x00));
            SolidColorBrush border = new(isDark ? Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1F, 0x00, 0x00, 0x00));
            SolidColorBrush link = new(accent);

            return new MarkdownThemes
            {
                H1FontSize = fontSize * 1.75,
                H2FontSize = fontSize * 1.4,
                H3FontSize = fontSize * 1.2,
                H4FontSize = fontSize,
                H5FontSize = fontSize,
                H6FontSize = fontSize,
                H1Foreground = text,
                H2Foreground = text,
                H3Foreground = text,
                H4Foreground = text,
                H5Foreground = text,
                H6Foreground = text,
                InlineCodeFontSize = fontSize * 0.9,
                InlineCodeBackground = subtle,
                InlineCodeForeground = text,
                InlineCodeBorderBrush = border,
                CodeBlockBackground = subtle,
                CodeBlockBorderBrush = border,
                CodeBlockForeground = text,
                CodeBlockFontFamily = new FontFamily("Cascadia Mono, Consolas"),
                BorderBrush = border,
                TableBorderBrush = border,
                TableHeadingBackground = subtle,
                HorizontalRuleBrush = border,
                LinkForeground = link,
                QuoteBorderBrush = border,
                QuoteForeground = secondary,
                YamlBorderBrush = border,
                ImageMaxWidth = 0,
                ParagraphMargin = new Thickness(0, 0, 0, fontSize * 0.75),
            };
        }
    }
}
