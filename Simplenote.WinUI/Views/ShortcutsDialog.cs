using LocalizationKit;
using Simplenote.WinUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;

namespace Simplenote.WinUI.Views
{
    /// <summary>The list of keyboard shortcuts (Ctrl+/ or F1), the same as the other Simplenote apps where they overlap.</summary>
    public static partial class ShortcutsDialog
    {
        // Keys that shortcuts use by position (the US layout's / = - ,), whatever they type on the current layout.
        public const int SlashKey = 0xBF;
        public const int PlusKey = 0xBB;
        public const int MinusKey = 0xBD;
        public const int CommaKey = 0xBC;

        private const uint VirtualKeyToChar = 2;

        private static bool _isOpen;

        // Built when shown, so the keys used by position show what they type on the keyboard layout in
        // use. The second element of each pair is a resource key, not a label: several of these say
        // exactly what a command in the palette says, and they share its key rather than being
        // translated twice.
        private static (string SectionKey, (string Keys, string ActionKey)[] Shortcuts)[] Sections()
        {
            return
            [
                (LocalizationKeys.Shortcuts.Section.View,
                [
                    (Shortcut(KeyLabel(SlashKey, '/')), LocalizationKeys.Shortcuts.ShowShortcuts),
                    (Shortcut("K"), LocalizationKeys.Shortcuts.CommandPalette),
                    (Shortcut("F", shift: true), LocalizationKeys.Shortcuts.FocusMode),
                    (Shortcut("S", shift: true), LocalizationKeys.Palette.SearchNotes),
                    (Shortcut("F"), LocalizationKeys.Palette.FindInNote),
                    (Shortcut("H"), LocalizationKeys.Palette.FindAndReplace),
                    (KeyNames.Either("F3", KeyNames.Combo(KeyNames.Shift, "F3")), LocalizationKeys.Shortcuts.NextOrPreviousMatch),
                    (Shortcut("G"), LocalizationKeys.Shortcuts.NextMatch),
                    (Shortcut("G", shift: true), LocalizationKeys.Shortcuts.PreviousMatch),
                    (KeyNames.Either(Shortcut(KeyLabel(PlusKey, '=')), Shortcut(KeyLabel(MinusKey, '-'))), LocalizationKeys.Shortcuts.TextSize),
                    (Shortcut("0"), LocalizationKeys.Palette.DefaultTextSize),
                ]),
                (LocalizationKeys.Shortcuts.Section.Navigation,
                [
                    (Shortcut(KeyLabel(CommaKey, ',')), LocalizationKeys.Palette.Settings),
                    (Shortcut("U", shift: true), LocalizationKeys.Palette.ToggleSidebar),
                    (Shortcut("L", shift: true), LocalizationKeys.Palette.ToggleNoteList),
                    (Shortcut("K", shift: true), LocalizationKeys.Shortcuts.NoteAbove),
                    (Shortcut("J", shift: true), LocalizationKeys.Shortcuts.NoteBelow),
                    (Shortcut("Y", shift: true), LocalizationKeys.Shortcuts.NoteOrTags),
                    (Shortcut("A", shift: true), LocalizationKeys.Palette.AllNotes),
                    (Shortcut("T", shift: true), LocalizationKeys.Palette.Trash),
                ]),
                (LocalizationKeys.Shortcuts.Section.Notes,
                [
                    (KeyNames.Or(Shortcut("N"), Shortcut("I", shift: true)), LocalizationKeys.Palette.NewNote),
                    (Shortcut("P", shift: true), LocalizationKeys.Palette.MarkdownPreview),
                    (Shortcut("P"), LocalizationKeys.Palette.PrintNote),
                    (SelectSeveralKeys(), LocalizationKeys.Shortcuts.SelectSeveral),
                    (KeyNames.Delete, LocalizationKeys.Shortcuts.TrashSelected),
                    (Shortcut("C", shift: true), LocalizationKeys.Palette.Checkboxes),
                    (Shortcut("M", shift: true), LocalizationKeys.Palette.NoteDetails),
                    (Shortcut("W", shift: true), LocalizationKeys.Palette.WritingTools),
                    (WritingToolKeys(), LocalizationKeys.Shortcuts.WritingToolActions),
                    (Shortcut("H", shift: true), LocalizationKeys.Shortcuts.NoteHistory),
                    (Shortcut("V", shift: true), LocalizationKeys.Shortcuts.PastePlainText),
                    (KeyNames.Enter, LocalizationKeys.Shortcuts.ContinueList),
                    (KeyNames.Either(KeyNames.Tab, KeyNames.Combo(KeyNames.Shift, KeyNames.Tab)), LocalizationKeys.Shortcuts.IndentList),
                ]),
            ];
        }

        /// <summary>A Ctrl shortcut, written the way the language in use writes it.</summary>
        /// <param name="key">The key pressed with the modifiers.</param>
        /// <param name="shift">Whether shift is held too.</param>
        /// <returns>The shortcut.</returns>
        /// <remarks>Public because the command palette shows the same shortcuts beside its commands.</remarks>
        public static string Shortcut(string key, bool shift = false)
        {
            return shift
                ? KeyNames.Combo(KeyNames.Ctrl, KeyNames.Shift, key)
                : KeyNames.Combo(KeyNames.Ctrl, key);
        }

        /// <summary>A Ctrl shortcut for a key given as a character.</summary>
        /// <param name="key">The key pressed with the modifiers.</param>
        /// <param name="shift">Whether shift is held too.</param>
        /// <returns>The shortcut.</returns>
        public static string Shortcut(char key, bool shift = false)
        {
            return Shortcut(key.ToString(), shift);
        }

        /// <summary>
        /// One resource rather than a composition, because it is a phrase with two key names in it
        /// and the order and punctuation differ by language.
        /// </summary>
        /// <returns>The keys for selecting several notes.</returns>
        private static string SelectSeveralKeys()
        {
            return App.Localizer.Format(
                LocalizationKeys.Shortcuts.SelectSeveralKeys,
                new Dictionary<string, object?> { ["ctrl"] = KeyNames.Ctrl, ["shift"] = KeyNames.Shift });
        }

        /// <summary>The three writing-tool shortcuts, as one entry: Ctrl + Q / Ctrl + D / Ctrl + M.</summary>
        /// <returns>The three shortcuts, separated the way the language separates alternatives.</returns>
        private static string WritingToolKeys()
        {
            return KeyNames.Either(KeyNames.Either(Shortcut("Q"), Shortcut("D")), Shortcut("M"));
        }

        public static async Task ShowAsync(XamlRoot root, ElementTheme theme)
        {
            if (_isOpen)
            {
                return;
            }

            StackPanel content = new() { Spacing = 4 };
            ILocalizer localizer = App.Localizer;

            foreach ((string sectionKey, (string Keys, string ActionKey)[] shortcuts) in Sections())
            {
                content.Children.Add(new TextBlock
                {
                    Text = localizer[sectionKey],
                    Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
                    Margin = new Thickness(0, content.Children.Count == 0 ? 0 : 16, 0, 4),
                });

                foreach ((string keys, string actionKey) in shortcuts)
                {
                    Grid row = new() { ColumnSpacing = 16 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    TextBlock description = new() { Text = localizer[actionKey], TextWrapping = TextWrapping.Wrap };
                    // Dimmed rather than given a secondary brush, which would follow the system theme, not the app's.
                    TextBlock shortcut = new() { Text = keys, Opacity = 0.7 };
                    Grid.SetColumn(shortcut, 1);
                    row.Children.Add(description);
                    row.Children.Add(shortcut);
                    content.Children.Add(row);
                }
            }

            ContentDialog dialog = new()
            {
                XamlRoot = root,
                Title = localizer[LocalizationKeys.Palette.KeyboardShortcuts],
                Content = new ScrollViewer { Content = content, Padding = new Thickness(0, 0, 16, 0) },
                CloseButtonText = localizer[LocalizationKeys.Common.Close],
                DefaultButton = ContentDialogButton.Close,
                RequestedTheme = theme,
            };

            _isOpen = true;
            try
            {
                _ = await dialog.ShowAsync();
            }
            finally
            {
                _isOpen = false;
            }
        }

        // What the key types (without Shift) on the current keyboard layout, or the US one if Windows can't say.
        internal static string KeyLabel(int virtualKey, char fallback)
        {
            // Dead keys (accents typed before a letter) have the top bit set.
            uint character = MapVirtualKeyW((uint)virtualKey, VirtualKeyToChar) & 0x7FFFFFFF;
            return character is 0 ? fallback.ToString() : char.ToUpperInvariant((char)character).ToString();
        }

        [LibraryImport("user32.dll")]
        private static partial uint MapVirtualKeyW(uint code, uint mapType);
    }
}
