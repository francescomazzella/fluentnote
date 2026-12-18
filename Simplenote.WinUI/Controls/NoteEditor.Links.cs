using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Simplenote.Core.Editing;
using Simplenote.Core.Models;
using Windows.Foundation;
using Windows.System;

namespace Simplenote.WinUI.Controls
{
    /// <summary>Typing "[" and part of a note's title suggests notes to link to; the focus stays in the text.</summary>
    public sealed partial class NoteEditor
    {
        private const double LinkListWidth = 320;

        private FlyoutPresenter? _linkPanel;
        private ListView? _linkList;
        private IReadOnlyList<(string Id, string Title)> _links = [];

        // The "[" whose suggestions were closed with Escape, so typing on doesn't bring them back
        private int _dismissedLink = -1;

        /// <summary>Where the suggestions are drawn, over the editor.</summary>
        public Canvas? LinkSuggestionsHost { get; set; }

        /// <summary>The notes to suggest for what's typed after "[", best first.</summary>
        public Func<string, IReadOnlyList<(string Id, string Title)>>? FindNotesToLink { get; set; }

        private bool IsSuggestingLinks => _linkPanel?.Visibility == Visibility.Visible;

        private void SuggestLinks()
        {
            (string note, int caret, int length) = ReadSelection();
            (int Start, string Query)? typed = length == 0 ? NoteLinks.QueryAt(note, caret) : null;
            if (typed is not { } link)
            {
                _dismissedLink = -1;
                CloseLinks();
                return;
            }

            if (link.Start == _dismissedLink || FindNotesToLink?.Invoke(link.Query) is not { Count: > 0 } found)
            {
                CloseLinks();
                return;
            }

            ShowLinks(found, link.Start);
        }

        private void ShowLinks(IReadOnlyList<(string Id, string Title)> found, int bracket)
        {
            if (LinkSuggestionsHost is not { } host)
            {
                return;
            }

            if (_linkPanel is null || _linkList is null)
            {
                _linkList = new ListView
                {
                    SelectionMode = ListViewSelectionMode.Single,
                    IsItemClickEnabled = true,
                    IsTabStop = false,
                    AllowFocusOnInteraction = false,
                    Width = LinkListWidth,
                    MaxHeight = 240,
                };
                Style item = new(typeof(ListViewItem)) { BasedOn = (Style)Application.Current.Resources["DefaultListViewItemStyle"] };
                item.Setters.Add(new Setter(AllowFocusOnInteractionProperty, false));
                item.Setters.Add(new Setter(IsTabStopProperty, false));
                _linkList.ItemContainerStyle = item;
                _linkList.ItemClick += (_, e) => InsertLink(_linkList.Items.IndexOf(e.ClickedItem));

                // A FlyoutPresenter for its background and border, which follow the app's theme
                _linkPanel = new FlyoutPresenter { Content = _linkList, Padding = new Thickness(0), IsTabStop = false };
                host.Children.Add(_linkPanel);
                LostFocus += (_, _) => CloseLinks();
            }

            AutomationProperties.SetName(_linkList, App.Localizer[LocalizationKeys.Main.Editor.LinkSuggestions]);
            _links = found;
            _linkList.Items.Clear();
            foreach ((_, string title) in found)
            {
                _linkList.Items.Add(new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
            }

            _linkPanel.Visibility = Visibility.Visible;
            PlaceLinks(host, _linkPanel, bracket);
            SelectLink(0);
        }

        // Under the "[", or above its line when there's no room below.
        private void PlaceLinks(Canvas host, FlyoutPresenter panel, int bracket)
        {
            if (_content is not { } content)
            {
                return;
            }

            int index = EditorDisplay.ToDisplayIndex(NoteText, Math.Min(bracket, NoteText.Length), _checkboxes);
            Document.GetRange(index, index).GetRect(PointOptions.ClientCoordinates, out Rect line, out _);
            Point corner = content.TransformToVisual(host).TransformPoint(new Point(
                line.X + content.Padding.Left - content.HorizontalOffset,
                line.Bottom + content.Padding.Top - content.VerticalOffset));

            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size size = panel.DesiredSize;
            bool fitsBelow = corner.Y + size.Height <= host.ActualHeight;
            Canvas.SetLeft(panel, Math.Max(0, Math.Min(corner.X, host.ActualWidth - size.Width)));
            Canvas.SetTop(panel, fitsBelow ? corner.Y : Math.Max(0, corner.Y - line.Height - size.Height));
        }

        private void SelectLink(int index)
        {
            if (_linkList is { } list)
            {
                list.SelectedIndex = index;
                list.ScrollIntoView(list.SelectedItem);
                ScreenReader.Announce(this, _links[index].Title, "Simplenote.LinkSuggestions");
            }
        }

        private void CloseLinks()
        {
            if (_linkPanel is { } panel)
            {
                panel.Visibility = Visibility.Collapsed;
            }
        }

        // True for a key that acted on the suggestions rather than on the text.
        private bool HandleLinkKey(VirtualKey key)
        {
            if (!IsSuggestingLinks || _linkList is not { } list)
            {
                return false;
            }

            switch (key)
            {
                case VirtualKey.Down or VirtualKey.Up:
                    int step = key == VirtualKey.Down ? 1 : -1;
                    SelectLink((list.SelectedIndex + step + _links.Count) % _links.Count);
                    return true;
                case VirtualKey.Enter or VirtualKey.Tab:
                    InsertLink(list.SelectedIndex);
                    return true;
                case VirtualKey.Escape:
                    (string note, int caret, _) = ReadSelection();
                    _dismissedLink = NoteLinks.QueryAt(note, caret)?.Start ?? -1;
                    CloseLinks();
                    return true;
                default:
                    return false;
            }
        }

        private void InsertLink(int index)
        {
            (string note, int caret, _) = ReadSelection();
            if (index < 0 || index >= _links.Count || NoteLinks.QueryAt(note, caret) is not { } typed)
            {
                return;
            }

            string link = NoteLinks.ToMarkdown(_links[index].Id, _links[index].Title);
            int end = caret < note.Length && note[caret] == ']' ? caret + 1 : caret;
            CloseLinks();
            ApplyEdit(note, new TextEdit(typed.Start, end - typed.Start, link, typed.Start + link.Length));
        }
    }
}
