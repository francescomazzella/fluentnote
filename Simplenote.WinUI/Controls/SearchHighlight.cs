using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Simplenote.Core.Models;
using Windows.UI;

namespace Simplenote.WinUI.Controls
{
    /// <summary>Highlights the words being searched for in a TextBlock (set <c>Terms</c> on it).</summary>
    public static class SearchHighlight
    {
        public static readonly DependencyProperty TermsProperty = DependencyProperty.RegisterAttached(
            "Terms", typeof(object), typeof(SearchHighlight), new PropertyMetadata(null, OnTermsChanged));

        // Remembers which TextBlocks already update when their text changes.
        private static readonly DependencyProperty _textCallbackProperty = DependencyProperty.RegisterAttached(
            "TextCallback", typeof(long?), typeof(SearchHighlight), new PropertyMetadata(null));

        /// <summary>The same yellow as ==marked== text in the preview.</summary>
        public static Color HighlightColor { get; } = Color.FromArgb(0x66, 0xFF, 0xD7, 0x00);

        public static IReadOnlyList<string>? GetTerms(TextBlock element)
        {
            return element.GetValue(TermsProperty) as IReadOnlyList<string>;
        }

        public static void SetTerms(TextBlock element, IReadOnlyList<string>? value)
        {
            element.SetValue(TermsProperty, value);
        }

        private static void OnTermsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not TextBlock text)
            {
                return;
            }

            if (text.GetValue(_textCallbackProperty) is null)
            {
                text.SetValue(_textCallbackProperty, text.RegisterPropertyChangedCallback(TextBlock.TextProperty, (sender, _) => Apply((TextBlock)sender)));
            }

            Apply(text);
        }

        private static void Apply(TextBlock text)
        {
            text.TextHighlighters.Clear();
            if (GetTerms(text) is not { Count: > 0 } terms || string.IsNullOrEmpty(text.Text))
            {
                return;
            }

            TextHighlighter highlighter = new() { Background = new SolidColorBrush(HighlightColor) };
            foreach ((int start, int length) in new SearchQuery(terms, []).FindMatches(text.Text))
            {
                highlighter.Ranges.Add(new TextRange { StartIndex = start, Length = length });
            }

            if (highlighter.Ranges.Count > 0)
            {
                text.TextHighlighters.Add(highlighter);
            }
        }
    }
}
