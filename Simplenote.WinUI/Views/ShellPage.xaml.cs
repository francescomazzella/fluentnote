using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using LocalizationKit;
using LocalizationKit.WinUI;
using Simplenote.Core.Models;
using Simplenote.WinUI.Services;
using Simplenote.WinUI.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using System.Numerics;

namespace Simplenote.WinUI.Views
{
    public sealed partial class ShellPage : Page
    {
        private const string TagFormat = "Simplenote.Tag";
        private const double TagDragThreshold = 4;

        private bool _isRebuilding;

        private NavigationViewItem? _pressedTagItem;
        private Point _tagPressPoint;

        private readonly DispatcherQueueTimer _dropInfoTimer;
        private string? _droppedTag;
        private List<string> _droppedNoteIds = [];

        public ShellPage()
        {
            InitializeComponent();

            Controls.ScreenReader.AnnounceWhenOpened(DropInfoBar);

            App.Services.GetRequiredService<SyncService>().Start();
            NavigationService.SetContentFrame(ContentFrame);

            ContentNavigationView.SelectionChanged += OnNavigationSelectionChanged;
            ContentFrame.Navigated += OnContentFrameNavigated;
            foreach (Controls.PaneCommandItem item in new[] { NewNoteItem, AllNotesItem, TrashItem })
            {
                item.AddHandler(TappedEvent, new TappedEventHandler(OnFixedItemTapped), handledEventsToo: true);
                item.AddHandler(KeyDownEvent, new KeyEventHandler(OnFixedItemKeyDown), handledEventsToo: true);
                item.Invoked += OnFixedItemInvoked;
            }

            // The selection indicator and the framework's settings item exist once the items are loaded.
            Loaded += (_, _) =>
            {
                SelectFilterItem();
                LocalizeSettingsItem();
            };
            ContentNavigationView.RegisterPropertyChangedCallback(NavigationView.IsPaneOpenProperty, OnNavigationPaneOpenChanged);
            ContentNavigationView.DisplayModeChanged += OnNavigationDisplayModeChanged;
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;

            AllNotesItem.Tag = NoteFilter.All;
            TrashItem.Tag = NoteFilter.Trash;

            RebuildTagItems();

            _dropInfoTimer = DispatcherQueue.CreateTimer();
            _dropInfoTimer.Interval = TimeSpan.FromSeconds(4);
            _dropInfoTimer.IsRepeating = false;
            _dropInfoTimer.Tick += (_, _) => DropInfoBar.IsOpen = false;

            ContentFrame.Navigate(typeof(MainPage));
        }

        private NavigationService NavigationService { get; } = App.Services.GetRequiredService<NavigationService>();

        private MainViewModel ViewModel { get; } = App.Services.GetRequiredService<MainViewModel>();

        private ILocalizer Localizer { get; } = App.Services.GetRequiredService<ILocalizer>();

        // WinUI builds the settings item and reads its label from its own resources once, so a
        // language change is the one thing that never reaches it. The tooltip stays WinUI's, which
        // rewrites it whenever the pane opens or closes.
        private void LocalizeSettingsItem()
        {
            if (ContentNavigationView.SettingsItem is not NavigationViewItem item)
            {
                return;
            }

            Loc.SetContent(item, LocalizationKeys.Shell.Settings);
            AutomationProperties.SetName(item, Localizer[LocalizationKeys.Shell.Settings]);
            LocalizationKitXaml.Track(item, "Name", LocalizationKeys.Shell.Settings, typeof(AutomationProperties));
        }

        private async void OnEmptyTrashClick(object _, RoutedEventArgs __)
        {
            int count = ViewModel.TrashCount;
            if (await ConfirmAsync(
                Localizer[LocalizationKeys.Shell.Dialog.EmptyTrash.Title],
                Localizer.Plural(LocalizationKeys.Shell.Dialog.EmptyTrash.Message, count),
                Localizer[LocalizationKeys.Shell.Dialog.EmptyTrash.Confirm]))
            {
                ViewModel.EmptyTrash();
            }
        }

        private async Task<bool> ConfirmAsync(string title, string message, string primaryButtonText)
        {
            ContentDialog dialog = new()
            {
                XamlRoot = XamlRoot,
                Title = title,
                Content = message,
                PrimaryButtonText = primaryButtonText,
                CloseButtonText = Localizer[LocalizationKeys.Common.Cancel],
                DefaultButton = ContentDialogButton.Close,
                RequestedTheme = ActualTheme,
            };

            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }

        private static void Pulse(UIElement element)
        {
            Visual visual = ElementCompositionPreview.GetElementVisual(element);
            visual.CenterPoint = new Vector3(element.ActualSize.X / 2, element.ActualSize.Y / 2, 0);

            Vector3KeyFrameAnimation bump = visual.Compositor.CreateVector3KeyFrameAnimation();
            bump.InsertKeyFrame(0.35f, new Vector3(1.4f, 1.4f, 1f));
            bump.InsertKeyFrame(1f, Vector3.One);
            bump.Duration = TimeSpan.FromMilliseconds(350);
            visual.StartAnimation(nameof(Visual.Scale), bump);
        }

        // The selection indicator of an item outside the NavigationView's own lists isn't shown for us.
        private static void ShowSelected(NavigationViewItem item, bool selected)
        {
            item.IsSelected = selected;
            if (FindDescendant(item, "SelectionIndicator") is { } indicator)
            {
                indicator.Opacity = selected ? 1 : 0;
            }
        }

        private static FrameworkElement? FindDescendant(DependencyObject parent, string name)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is FrameworkElement element && element.Name == name)
                {
                    return element;
                }

                if (FindDescendant(child, name) is { } found)
                {
                    return found;
                }
            }

            return null;
        }

        private void OnNavigationSelectionChanged(NavigationView _, NavigationViewSelectionChangedEventArgs args)
        {
            if (_isRebuilding)
            {
                return;
            }

            if (args.IsSettingsSelected)
            {
                ShowFixedSelection(null);
                if (ContentFrame.Content is not SettingsPage)
                {
                    ContentFrame.Navigate(typeof(SettingsPage));
                }

                return;
            }

            if (args.SelectedItemContainer?.Tag is NoteFilter filter)
            {
                ShowFilter(filter);
            }
        }

        // New Note, All Notes and Trash aren't in the NavigationView's lists (see ShellPage.xaml), so they're
        // invoked here: by a click or tap, Enter or Space, or their shortcut.
        private void OnFixedItemTapped(object sender, TappedRoutedEventArgs e)
        {
            InvokeFixedItem((NavigationViewItem)sender);
        }

        private void OnFixedItemInvoked(Controls.PaneCommandItem sender, object? _)
        {
            InvokeFixedItem(sender);
        }

        private void OnFixedItemKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space)
            {
                InvokeFixedItem((NavigationViewItem)sender);
                e.Handled = true;
            }
        }

        private void OnFixedItemAcceleratorInvoked(KeyboardAccelerator _, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (args.Element is NavigationViewItem item)
            {
                InvokeFixedItem(item);
                args.Handled = true;
            }
        }

        private void InvokeFixedItem(NavigationViewItem item)
        {
            if (item == NewNoteItem)
            {
                // A new note goes in the tag being shown, otherwise in All Notes.
                if (ContentFrame.Content is not MainPage || ViewModel.Filter is not TagFilter)
                {
                    ShowFilter(NoteFilter.All);
                }

                ViewModel.NewNoteCommand.Execute(null);
            }
            else if (item.Tag is NoteFilter filter)
            {
                ShowFilter(filter);
            }
        }

        private void ShowFilter(NoteFilter filter)
        {
            if (ContentFrame.Content is not MainPage)
            {
                ContentFrame.Navigate(typeof(MainPage));
            }

            ViewModel.Filter = filter;
            SelectFilterItem();
        }

        private void ShowFixedSelection(NavigationViewItem? selected)
        {
            ShowSelected(AllNotesItem, selected == AllNotesItem);
            ShowSelected(TrashItem, selected == TrashItem);
        }

        private void OnContentFrameNavigated(object sender, NavigationEventArgs e)
        {
            // There's no back navigation; the sidebar is how to get around.
            ContentFrame.BackStack.Clear();

            if (e.Content is MainPage && ContentNavigationView.SelectedItem == ContentNavigationView.SettingsItem)
            {
                ContentNavigationView.SelectedItem = null;
                SelectFilterItem();
            }
            else if (e.Content is SettingsPage && ContentNavigationView.SelectedItem != ContentNavigationView.SettingsItem)
            {
                // Opened with Ctrl+, rather than from the sidebar.
                _isRebuilding = true;
                ContentNavigationView.SelectedItem = ContentNavigationView.SettingsItem;
                _isRebuilding = false;
                ShowFixedSelection(null);
            }
        }

        private void OnNavigationDisplayModeChanged(NavigationView _, NavigationViewDisplayModeChangedEventArgs args)
        {
            NavigationService.IsNavigationPaneOverlay = args.DisplayMode != NavigationViewDisplayMode.Expanded;
        }

        private void OnNavigationPaneOpenChanged(DependencyObject _, DependencyProperty __)
        {
            NavigationService.IsNavigationPaneOpen = ContentNavigationView.IsPaneOpen;
        }

        private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(MainViewModel.Tags) or nameof(MainViewModel.CanReorderTags))
            {
                RebuildTagItems();
            }
            else if (e.PropertyName == nameof(MainViewModel.Filter))
            {
                SelectFilterItem();
            }
        }

        private void RebuildTagItems()
        {
            _isRebuilding = true;

            try
            {
                IList<object> items = ContentNavigationView.MenuItems;
                int headerIndex = items.IndexOf(TagsHeader);

                while (items.Count > headerIndex + 1)
                {
                    items.RemoveAt(headerIndex + 1);
                }

                foreach (string name in ViewModel.Tags)
                {
                    NavigationViewItem item = new() { Content = name, Tag = new TagFilter(name), Icon = new SymbolIcon(Symbol.Tag), AllowDrop = true };
                    item.AddHandler(PointerPressedEvent, new PointerEventHandler(OnTagItemPointerPressed), handledEventsToo: true);
                    item.AddHandler(PointerMovedEvent, new PointerEventHandler(OnTagItemPointerMoved), handledEventsToo: true);
                    item.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnTagItemPointerReleased), handledEventsToo: true);
                    item.DragStarting += OnTagItemDragStarting;
                    item.DragOver += OnTagItemDragOver;
                    item.Drop += OnTagItemDrop;
                    item.ContextFlyout = CreateTagMenu(name);
                    items.Add(item);
                }

                TagsHeader.Visibility = ViewModel.Tags.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

                SelectFilterItem();
            }
            finally
            {
                _isRebuilding = false;
            }
        }

        private MenuFlyout CreateTagMenu(string name)
        {
            MenuFlyoutItem rename = new() { Text = Localizer[LocalizationKeys.Shell.TagMenu.Rename], Icon = new SymbolIcon(Symbol.Rename) };
            rename.Click += async (_, _) => await RenameTagAsync(name);

            MenuFlyoutItem delete = new() { Text = Localizer[LocalizationKeys.Shell.TagMenu.Delete], Icon = new SymbolIcon(Symbol.Delete) };
            delete.Click += async (_, _) => await DeleteTagAsync(name);

            IReadOnlyList<string> tags = ViewModel.Tags;
            int index = tags.ToList().IndexOf(name);

            MenuFlyoutItem moveUp = new() { Text = Localizer[LocalizationKeys.Shell.TagMenu.MoveUp], Icon = new FontIcon { Glyph = "\uE74A" }, IsEnabled = ViewModel.CanReorderTags && index > 0 };
            moveUp.Click += (_, _) => ViewModel.MoveTag(name, tags[index - 1], after: false);

            MenuFlyoutItem moveDown = new() { Text = Localizer[LocalizationKeys.Shell.TagMenu.MoveDown], Icon = new FontIcon { Glyph = "\uE74B" }, IsEnabled = ViewModel.CanReorderTags && index >= 0 && index < tags.Count - 1 };
            moveDown.Click += (_, _) => ViewModel.MoveTag(name, tags[index + 1], after: true);

            MenuFlyout menu = new();
            menu.Items.Add(rename);
            menu.Items.Add(delete);
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(moveUp);
            menu.Items.Add(moveDown);
            return menu;
        }

        private async Task RenameTagAsync(string name)
        {
            TextBox box = new()
            {
                Text = name,
                PlaceholderText = Localizer[LocalizationKeys.Shell.Dialog.RenameTag.Placeholder],
                IsSpellCheckEnabled = false,
            };
            box.SelectAll();

            ContentDialog dialog = new()
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = Localizer[LocalizationKeys.Shell.Dialog.RenameTag.Title],
                Content = box,
                PrimaryButtonText = Localizer[LocalizationKeys.Shell.Dialog.RenameTag.Confirm],
                CloseButtonText = Localizer[LocalizationKeys.Common.Cancel],
                DefaultButton = ContentDialogButton.Primary,
            };

            box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled =
                box.Text.Trim() is { Length: > 0 } text && !text.Contains(' ') && !text.Contains(',');

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                ViewModel.RenameTag(name, box.Text);
            }
        }

        private async Task DeleteTagAsync(string name)
        {
            ContentDialog dialog = new()
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = Localizer.Format(
                    LocalizationKeys.Shell.Dialog.DeleteTag.Title,
                    new Dictionary<string, object?> { ["tag"] = name }),
                Content = Localizer[LocalizationKeys.Shell.Dialog.DeleteTag.Message],
                PrimaryButtonText = Localizer[LocalizationKeys.Shell.Dialog.DeleteTag.Confirm],
                CloseButtonText = Localizer[LocalizationKeys.Common.Cancel],
                DefaultButton = ContentDialogButton.Close,
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                ViewModel.DeleteTag(name);
            }
        }

        // NavigationViewItem captures the pointer when pressed, so the system drag gesture (CanDrag) never starts:
        // the drag is started here once the mouse or pen has moved a little with the button down.
        private void OnTagItemPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (sender is NavigationViewItem item && ViewModel.CanReorderTags
                && e.Pointer.PointerDeviceType != PointerDeviceType.Touch
                && e.GetCurrentPoint(item).Properties.IsLeftButtonPressed)
            {
                _pressedTagItem = item;
                _tagPressPoint = e.GetCurrentPoint(item).Position;
            }
        }

        private void OnTagItemPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (_pressedTagItem is not { } item || !ReferenceEquals(sender, item))
            {
                return;
            }

            PointerPoint point = e.GetCurrentPoint(item);
            if (!point.Properties.IsLeftButtonPressed)
            {
                _pressedTagItem = null;
                return;
            }

            if (Math.Abs(point.Position.X - _tagPressPoint.X) < TagDragThreshold && Math.Abs(point.Position.Y - _tagPressPoint.Y) < TagDragThreshold)
            {
                return;
            }

            _pressedTagItem = null;
            _ = item.StartDragAsync(point);
        }

        private void OnTagItemPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            _pressedTagItem = null;
        }

        private void OnTagItemDragStarting(UIElement sender, DragStartingEventArgs args)
        {
            if (sender is NavigationViewItem { Tag: TagFilter tag })
            {
                args.Data.Properties[TagFormat] = tag.Name;
                args.Data.RequestedOperation = DataPackageOperation.Move;
            }
        }

        // Dropped on the top half of a tag the dragged one goes before it, on the bottom half after it.
        private static bool IsAfter(NavigationViewItem item, DragEventArgs e)
        {
            return e.GetPosition(item).Y > item.ActualHeight / 2;
        }

        private void OnTagItemDragOver(object sender, DragEventArgs e)
        {
            if (sender is NavigationViewItem { Tag: TagFilter target } targetItem
                && e.DataView.Properties.TryGetValue(TagFormat, out object? dragged) && dragged is string name)
            {
                if (name != target.Name)
                {
                    e.AcceptedOperation = DataPackageOperation.Move;
                    e.DragUIOverride.Caption = Localizer.Format(
                        IsAfter(targetItem, e)
                            ? LocalizationKeys.Shell.Drop.MoveAfter
                            : LocalizationKeys.Shell.Drop.MoveBefore,
                        new Dictionary<string, object?> { ["tag"] = target.Name });
                }

                return;
            }

            if (sender is NavigationViewItem { Tag: TagFilter tag } && e.DataView.Properties.ContainsKey(MainPage.NoteIdsFormat))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.DragUIOverride.Caption = Localizer.Format(
                    LocalizationKeys.Shell.Drop.AddTag,
                    new Dictionary<string, object?> { ["tag"] = tag.Name });
            }
        }

        private void OnTagItemDrop(object sender, DragEventArgs e)
        {
            if (sender is NavigationViewItem { Tag: TagFilter target } targetItem
                && e.DataView.Properties.TryGetValue(TagFormat, out object? dragged) && dragged is string name)
            {
                ViewModel.MoveTag(name, target.Name, IsAfter(targetItem, e));
                return;
            }

            if (sender is not NavigationViewItem { Tag: TagFilter tag } item
                || !e.DataView.Properties.TryGetValue(MainPage.NoteIdsFormat, out object? value)
                || value is not string ids)
            {
                return;
            }

            string[] dropped = ids.Split(',');
            List<string> added = [.. dropped.Where(id => ViewModel.AddTag(id, tag.Name))];

            if (item.Icon is { } icon)
            {
                Pulse(icon);
            }

            _droppedTag = tag.Name;
            _droppedNoteIds = added;
            ShowDropInfo(
                Localizer.Format(
                    LocalizationKeys.Shell.Drop.Result,
                    new Dictionary<string, object?>
                    {
                        ["count"] = added.Count,
                        ["total"] = dropped.Length,
                        ["tag"] = tag.Name,
                    }),
                canUndo: added.Count > 0);
        }

        private void OnDropUndoClick(object sender, RoutedEventArgs e)
        {
            if (_droppedTag is { } tag)
            {
                foreach (string id in _droppedNoteIds)
                {
                    ViewModel.RemoveTag(id, tag);
                }
            }

            _droppedTag = null;
            DropInfoBar.IsOpen = false;
        }

        private void ShowDropInfo(string message, bool canUndo)
        {
            DropInfoBar.Message = message;
            DropInfoBar.Severity = canUndo ? InfoBarSeverity.Success : InfoBarSeverity.Informational;
            DropUndoButton.Visibility = canUndo ? Visibility.Visible : Visibility.Collapsed;
            DropInfoBar.IsOpen = true;
            _dropInfoTimer.Stop();
            _dropInfoTimer.Start();
        }

        private void SelectFilterItem()
        {
            if (ContentNavigationView.SelectedItem == ContentNavigationView.SettingsItem)
            {
                return;
            }

            NavigationViewItem? tagItem = ContentNavigationView.MenuItems
                .OfType<NavigationViewItem>()
                .FirstOrDefault(item => Equals(item.Tag, ViewModel.Filter));

            bool wasRebuilding = _isRebuilding;
            _isRebuilding = true;
            ContentNavigationView.SelectedItem = tagItem;
            _isRebuilding = wasRebuilding;

            ShowFixedSelection(tagItem is not null ? null : Equals(ViewModel.Filter, TrashItem.Tag) ? TrashItem : AllNotesItem);
        }
    }
}
