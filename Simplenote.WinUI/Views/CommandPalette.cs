using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Simplenote.Core.Models;
using Windows.System;

namespace Simplenote.WinUI.Views
{
    public sealed record PaletteItem(string Name, string Glyph, Action Run, string? Detail = null);

    /// <summary>
    /// Ctrl+K: type part of an action's or a note's name, then Enter runs or opens the one selected (Up and Down move
    /// the selection). Actions come before notes.
    /// </summary>
    internal static class CommandPalette
    {
        // With nothing typed, only the most recent notes; typing finds any of them
        private const int RecentNotes = 8;
        private const int MaxNotes = 40;

        private static bool _isOpen;

        public static async Task ShowAsync(XamlRoot root, ElementTheme theme, IReadOnlyList<PaletteItem> actions, IReadOnlyList<PaletteItem> notes)
        {
            if (_isOpen)
            {
                return;
            }

            TextBox box = new()
            {
                PlaceholderText = App.Localizer[LocalizationKeys.Palette.SearchPlaceholder],
                IsSpellCheckEnabled = false,
            };
            AutomationProperties.SetName(box, App.Localizer[LocalizationKeys.Palette.AutomationName]);
            ListView list = new() { SelectionMode = ListViewSelectionMode.Single, IsItemClickEnabled = true, Height = 360, Margin = new Thickness(-12, 8, -12, 0) };
            StackPanel content = new() { Width = 480 };
            content.Children.Add(box);
            content.Children.Add(list);

            ContentDialog dialog = new() { XamlRoot = root, Content = content, RequestedTheme = theme };
            List<PaletteItem> shown = [];
            PaletteItem? chosen = null;

            void show()
            {
                string query = box.Text;
                shown = [.. CommandSearch.Filter(actions, item => item.Name, query),
                    .. CommandSearch.Filter(notes, item => item.Name, query).Take(query.Trim().Length == 0 ? RecentNotes : MaxNotes)];
                list.Items.Clear();
                foreach (PaletteItem item in shown)
                {
                    list.Items.Add(Row(item));
                }

                list.SelectedIndex = shown.Count > 0 ? 0 : -1;
            }

            void choose(int index)
            {
                if (index >= 0 && index < shown.Count)
                {
                    chosen = shown[index];
                    dialog.Hide();
                }
            }

            box.TextChanged += (_, _) => show();
            box.KeyDown += (_, e) =>
            {
                switch (e.Key)
                {
                    case VirtualKey.Down or VirtualKey.Up when shown.Count > 0:
                        int step = e.Key == VirtualKey.Down ? 1 : -1;
                        list.SelectedIndex = (list.SelectedIndex + step + shown.Count) % shown.Count;
                        list.ScrollIntoView(list.SelectedItem);
                        // The focus stays in the box, so moving the selection is a change a screen
                        // reader has nothing to report unless it is announced.
                        Controls.ScreenReader.Announce(box, shown[list.SelectedIndex].Name, "Simplenote.Palette");
                        e.Handled = true;
                        break;
                    case VirtualKey.Enter:
                        choose(list.SelectedIndex);
                        e.Handled = true;
                        break;
                    case VirtualKey.Escape:
                        dialog.Hide();
                        e.Handled = true;
                        break;
                    default:
                        break;
                }
            };
            list.ItemClick += (_, e) => choose(list.Items.IndexOf(e.ClickedItem));
            dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);
            show();

            _isOpen = true;
            try
            {
                _ = await dialog.ShowAsync();
            }
            finally
            {
                _isOpen = false;
            }

            // Once the dialog has gone, so the action can show its own (or move the focus)
            chosen?.Run();
        }

        private static Grid Row(PaletteItem item)
        {
            Grid row = new() { ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock name = new() { Text = item.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(name, 1);
            row.Children.Add(new FontIcon { Glyph = item.Glyph, FontSize = 16 });
            row.Children.Add(name);
            if (item.Detail is { } detail)
            {
                // Dimmed rather than given a secondary brush, which would follow the system theme, not the app's.
                TextBlock keys = new() { Text = detail, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(keys, 2);
                row.Children.Add(keys);
            }

            AutomationProperties.SetName(row, item.Detail is null ? item.Name : $"{item.Name}, {item.Detail}");
            return row;
        }
    }
}
