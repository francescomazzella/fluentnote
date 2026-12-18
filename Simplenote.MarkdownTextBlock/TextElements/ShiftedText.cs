// Licensed under the MIT license

using CommunityToolkit.WinUI.Controls.Renderers;

namespace CommunityToolkit.WinUI.Controls.TextElements;

/// <summary>
/// Sub- and superscript: smaller text moved off the baseline. RichTextBlock can't move a run vertically,
/// and Typography.Variants only works with fonts that have sub/sup glyphs (Segoe UI doesn't),
/// so the text goes into its own TextBlock that inherits the surrounding style.
/// </summary>
internal static class ShiftedText
{
    /// <summary>Vertical shift in multiples of the surrounding font size (negative is up).</summary>
    public const double Superscript = -0.4;
    public const double Subscript = 0.2;

    private const double SizeRatio = 0.75;

    public static InlineUIContainer Create(WinUIRenderer renderer, Inline content, double shift)
    {
        double fontSize = renderer.FindLocalValue(TextElement.FontSizeProperty) as double? ?? renderer.MarkdownTextBlock.FontSize;
        var text = new TextBlock
        {
            FontSize = fontSize * SizeRatio,
            RenderTransform = new TranslateTransform { Y = fontSize * shift },
        };

        // Inside a heading or bold text, look like it.
        if (renderer.FindLocalValue(TextElement.FontWeightProperty) is Windows.UI.Text.FontWeight weight) text.FontWeight = weight;
        if (renderer.FindLocalValue(TextElement.FontStyleProperty) is Windows.UI.Text.FontStyle style) text.FontStyle = style;
        if (renderer.FindLocalValue(TextElement.FontFamilyProperty) is FontFamily family) text.FontFamily = family;
        if (renderer.FindLocalValue(TextElement.ForegroundProperty) is Brush foreground) text.Foreground = foreground;

        text.Inlines.Add(content);
        return new InlineUIContainer { Child = text };
    }
}
