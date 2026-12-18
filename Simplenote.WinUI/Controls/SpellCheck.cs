using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Simplenote.WinUI.Controls
{
    /// <summary>
    /// Turns the spell checker off in a box that holds a name or a search rather than prose, where the
    /// control has no <see cref="TextBox.IsSpellCheckEnabled"/> to set.
    /// </summary>
    internal static class SpellCheck
    {
        /// <summary>
        /// AutoSuggestBox, and the TokenizingTextBox built on one, keep the box being typed in inside
        /// their template, and only a style reaches it — one that would have to be based on a key the
        /// framework keeps to itself. It is found and turned off whenever the focus arrives instead:
        /// the template is built by then, and a TokenizingTextBox builds a new one each time its tokens
        /// change, which is why once is not enough.
        /// </summary>
        public static void TurnOffIn(FrameworkElement control)
        {
            control.GotFocus += (_, _) => TurnOffBelow(control);
        }

        private static void TurnOffBelow(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is TextBox box)
                {
                    box.IsSpellCheckEnabled = false;
                }
                else
                {
                    TurnOffBelow(child);
                }
            }
        }
    }
}
