using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.System;
using Microsoft.UI.Windowing;
using LocalizationKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Simplenote.Core.Models;
using Simplenote.WinUI.Models;
using Simplenote.WinUI.Services;
using Simplenote.WinUI.ViewModels;
using Simplenote.WinUI.Views;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace Simplenote.WinUI
{
    public sealed partial class MainWindow : Window
    {
        private readonly ISettingsService _settings = App.Services.GetRequiredService<ISettingsService>();
        private readonly ThemeSettings _themeSettings;
        private bool _isClosing;

        public MainWindow()
        {
            InitializeComponent();
            _themeSettings = ThemeSettings.CreateForWindowId(AppWindow.Id);

            Controls.ScreenReader.AnnounceWhenOpened(VerificationBar);
            Controls.SpellCheck.TurnOffIn(SearchBox);

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(MainTitleBar);

            // The caption buttons are 32px tall by default; the TitleBar control is 48px.
            AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

            ApplyTheme();
            ColorCaptionButtons();
            RootGrid.ActualThemeChanged += (_, _) => ColorCaptionButtons();
            _themeSettings.Changed += (_, _) => ColorCaptionButtons();

            _settings.SettingChanged += OnSettingChanged;
            AppWindow.Closing += OnClosing;

            // Seen before the focused control, so the editor's own Ctrl shortcuts don't take these.
            RootGrid.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnShortcutKeyDown), handledEventsToo: true);

            Navigation.Initialize(RootFrame);

            if (App.Services.GetRequiredService<ICredentialService>().Load() is null)
            {
                Navigation.ShowLogin();
            }
            else
            {
                Navigation.ShowShell();
            }

            RootGrid.Loaded += async (_, _) => await CrashDialog.ShowIfCrashedAsync(RootGrid.XamlRoot, RootGrid.ActualTheme);
            WritingModel.LoadIfAsked();
        }

        public NavigationService Navigation { get; } = App.Services.GetRequiredService<NavigationService>();

        public SyncService Sync { get; } = App.Services.GetRequiredService<SyncService>();

        public IWritingTools WritingTools { get; } = App.Services.GetRequiredService<IWritingTools>();

        public WritingModelLoader WritingModel { get; } = App.Services.GetRequiredService<WritingModelLoader>();

        private void OnDismissWritingModelProblemClick(object _, RoutedEventArgs __)
        {
            WritingModelFlyout.Hide();
            WritingModel.DismissProblem();
        }

        private MainViewModel MainViewModel { get; } = App.Services.GetRequiredService<MainViewModel>();

        private static bool IsKeyDown(VirtualKey key)
        {
            return InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        }

        // The app's keyboard shortcuts, as listed in ShortcutsDialog. Keys by position for / = - , so they also work
        // on layouts where those characters need Shift.
        private void OnShortcutKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (!e.Handled && !IsKeyDown(VirtualKey.Menu) && RunShortcut(e.Key, IsKeyDown(VirtualKey.Control), IsKeyDown(VirtualKey.Shift)))
            {
                e.Handled = true;
            }
        }

        /// <summary>Runs the shortcut for <paramref name="key"/>, if it is one; also for keys pressed in the HTML preview.</summary>
        public bool RunShortcut(VirtualKey key, bool control, bool shift)
        {
            if (!Navigation.IsShellShown)
            {
                return false;
            }

            MainPage? notes = Navigation.CurrentPage as MainPage;
            Action? action = (control, shift, (int)key) switch
            {
                (false, false, (int)VirtualKey.F1) or (true, false, ShortcutsDialog.SlashKey) => () => _ = ShortcutsDialog.ShowAsync(RootGrid.XamlRoot, RootGrid.ActualTheme),
                (true, false, (int)VirtualKey.K) => () => _ = ShowCommandPaletteAsync(),
                (true, true, (int)VirtualKey.F) => Navigation.ToggleFocusMode,
                (true, true, (int)VirtualKey.S) => () => SearchBox.Focus(FocusState.Keyboard),
                (true, _, (int)VirtualKey.G) => () => notes?.SelectSearchMatch(forward: !shift),
                (true, false, (int)VirtualKey.F) => () => notes?.OpenFind(replace: false),
                (true, false, (int)VirtualKey.H) => () => notes?.OpenFind(replace: true),
                (false, _, (int)VirtualKey.F3) => () => notes?.FindNext(forward: !shift),
                (true, false, ShortcutsDialog.PlusKey or (int)VirtualKey.Add) => () => MainViewModel.ChangeTextSize(1),
                (true, false, ShortcutsDialog.MinusKey or (int)VirtualKey.Subtract) => () => MainViewModel.ChangeTextSize(-1),
                (true, false, (int)VirtualKey.Number0 or (int)VirtualKey.NumberPad0) => () => MainViewModel.ChangeTextSize(null),
                (true, false, ShortcutsDialog.CommaKey) => Navigation.ShowSettings,
                (true, true, (int)VirtualKey.U) => () => Navigation.ToggleNavigationPaneCommand.Execute(null),
                (true, true, (int)VirtualKey.L) => () => Navigation.ToggleNotesPaneCommand.Execute(null),
                (true, true, (int)VirtualKey.K) => () => ShowNotesThen(() => MainViewModel.SelectAdjacentNote(-1)),
                (true, true, (int)VirtualKey.J) => () => ShowNotesThen(() => MainViewModel.SelectAdjacentNote(1)),
                (true, true, (int)VirtualKey.Y) => () => notes?.ToggleTagsFocus(),
                (true, true, (int)VirtualKey.P) => () => notes?.TogglePreview(),
                (true, false, (int)VirtualKey.P) => () => notes?.PrintNote(),
                (true, true, (int)VirtualKey.C) => () => notes?.InsertChecklist(),
                (true, true, (int)VirtualKey.H) => () => notes?.ToggleHistory(),
                (true, true, (int)VirtualKey.M) => () => notes?.ShowMetrics(),
                (true, true, (int)VirtualKey.W) => () => notes?.ShowWritingTools(),
                (true, true, (int)VirtualKey.I) => () => ShowNotesThen(() => MainViewModel.NewNoteCommand.Execute(null)),
                _ => null,
            };

            action?.Invoke();
            return action is not null;
        }

        // The palette offers what the shortcuts and menus do, with the note's own actions only while one is open.
        private async Task ShowCommandPaletteAsync()
        {
            MainViewModel notes = MainViewModel;
            MainPage? page = Navigation.CurrentPage as MainPage;
            ILocalizer localizer = App.Localizer;

            // The labels are resources; the shortcut strings next to them are not. A key name is
            // not prose, and ShortcutsDialog builds the same ones from the same helpers.
            List<PaletteItem> actions = [];
            void add(string name, string glyph, string? keys, Action run, bool when = true)
            {
                if (when)
                {
                    actions.Add(new PaletteItem(name, glyph, run, keys));
                }
            }

            add(localizer[LocalizationKeys.Palette.NewNote], "", ShortcutsDialog.Shortcut("N"), () => ShowNotesThen(() => notes.NewNoteCommand.Execute(null)));
            if (page is { } open && notes.IsSingleNoteOpen && notes.SelectedNote?.Note is { } note)
            {
                add(localizer[LocalizationKeys.Palette.FindInNote], "", ShortcutsDialog.Shortcut("F"), () => open.OpenFind(replace: false));
                add(localizer[LocalizationKeys.Palette.FindAndReplace], "", ShortcutsDialog.Shortcut("H"), () => open.OpenFind(replace: true));
                add(localizer[LocalizationKeys.Palette.MarkdownPreview], "", ShortcutsDialog.Shortcut("P", shift: true), open.TogglePreview, notes.IsSelectedNoteMarkdown);
                add(localizer[LocalizationKeys.Palette.Checkboxes], "", ShortcutsDialog.Shortcut("C", shift: true), open.InsertChecklist);
                add(localizer[LocalizationKeys.Palette.NoteHistory], "", ShortcutsDialog.Shortcut("H", shift: true), open.ToggleHistory);
                add(localizer[LocalizationKeys.Palette.NoteDetails], "", ShortcutsDialog.Shortcut("M", shift: true), open.ShowMetrics);
                add(localizer[LocalizationKeys.Palette.PrintNote], "", ShortcutsDialog.Shortcut("P"), open.PrintNote);
                foreach (WritingTool tool in (WritingTool[])[WritingTool.Write, WritingTool.Rewrite, WritingTool.Summarize, WritingTool.MakeShorter, WritingTool.MakeLonger])
                {
                    // One resource with the tool name substituted, rather than a label built by
                    // joining two strings: a language that puts the tool first can.
                    string label = localizer.Format(
                        LocalizationKeys.Palette.WritingToolAction,
                        new Dictionary<string, object?> { ["tool"] = WritingToolNames.Name(tool) });

                    add(label, "", null, () => _ = open.RunWritingToolAsync(tool), notes.IsWritingToolsEnabled);
                }

                add(localizer[note.IsPinned ? LocalizationKeys.Palette.Unpin : LocalizationKeys.Palette.Pin], "", null, () => notes.IsSelectedNotePinned = !note.IsPinned);
                add(localizer[note.IsMarkdown ? LocalizationKeys.Palette.MarkdownOff : LocalizationKeys.Palette.MarkdownOn], "", null, () => notes.IsSelectedNoteMarkdown = !note.IsMarkdown);
                add(localizer[note.IsPublished ? LocalizationKeys.Palette.Unpublish : LocalizationKeys.Palette.Publish], "", null,
                    () => notes.IsSelectedNotePublished = !note.IsPublished, notes.CanPublish);
                add(localizer[LocalizationKeys.Palette.CopyPublicLink], "", null, () => CopyText(notes.SelectedNotePublicLink), notes.HasSelectedNotePublicLink);
                add(localizer[LocalizationKeys.Palette.MoveToTrash], "", null, () => notes.DeleteNoteCommand.Execute(null), !note.IsTrashed);
            }

            add(localizer[LocalizationKeys.Palette.AllNotes], "", ShortcutsDialog.Shortcut("A", shift: true), () => ShowFilter(NoteFilter.All));
            add(localizer[LocalizationKeys.Palette.Trash], "", ShortcutsDialog.Shortcut("T", shift: true), () => ShowFilter(NoteFilter.Trash));
            add(localizer[LocalizationKeys.Palette.SearchNotes], "", ShortcutsDialog.Shortcut("S", shift: true), () => SearchBox.Focus(FocusState.Keyboard));
            add(localizer[LocalizationKeys.Palette.FocusMode], "", ShortcutsDialog.Shortcut("F", shift: true), Navigation.ToggleFocusMode);
            add(localizer[LocalizationKeys.Palette.ToggleSidebar], "", ShortcutsDialog.Shortcut("U", shift: true), () => Navigation.ToggleNavigationPaneCommand.Execute(null));
            add(localizer[LocalizationKeys.Palette.ToggleNoteList], "", ShortcutsDialog.Shortcut("L", shift: true), () => Navigation.ToggleNotesPaneCommand.Execute(null));
            add(localizer[LocalizationKeys.Palette.LargerText], "", ShortcutsDialog.Shortcut(ShortcutsDialog.KeyLabel(ShortcutsDialog.PlusKey, '=')), () => notes.ChangeTextSize(1));
            add(localizer[LocalizationKeys.Palette.SmallerText], "", ShortcutsDialog.Shortcut(ShortcutsDialog.KeyLabel(ShortcutsDialog.MinusKey, '-')), () => notes.ChangeTextSize(-1));
            add(localizer[LocalizationKeys.Palette.DefaultTextSize], "", ShortcutsDialog.Shortcut("0"), () => notes.ChangeTextSize(null));
            add(localizer[LocalizationKeys.Palette.Settings], "", ShortcutsDialog.Shortcut(ShortcutsDialog.KeyLabel(ShortcutsDialog.CommaKey, ',')), Navigation.ShowSettings);
            add(localizer[LocalizationKeys.Palette.KeyboardShortcuts], "", ShortcutsDialog.Shortcut(ShortcutsDialog.KeyLabel(ShortcutsDialog.SlashKey, '/')),
                () => _ = ShortcutsDialog.ShowAsync(RootGrid.XamlRoot, RootGrid.ActualTheme));
            foreach (string tag in notes.Tags)
            {
                add(
                    localizer.Format(LocalizationKeys.Palette.Tag, new Dictionary<string, object?> { ["tag"] = tag }),
                    "",
                    null,
                    () => ShowFilter(new TagFilter(tag)));
            }

            List<PaletteItem> noteItems = [.. notes.NoteTitles().Select(item =>
                new PaletteItem(item.Title, "", () => ShowNotesThen(() => notes.OpenNote(item.Id))))];

            await CommandPalette.ShowAsync(RootGrid.XamlRoot, RootGrid.ActualTheme, actions, noteItems);
        }

        private void ShowFilter(NoteFilter filter)
        {
            Navigation.ShowNotes();
            MainViewModel.Filter = filter;
        }

        private static void CopyText(string? text)
        {
            if (text is not null)
            {
                DataPackage package = new();
                package.SetText(text);
                Clipboard.SetContent(package);
            }
        }

        public static string VerificationActionLabel(bool pending)
        {
            // Static because x:Bind calls it, so the localizer comes from App rather than a field.
            return App.Localizer[pending
                ? LocalizationKeys.Window.Verify.Resend
                : LocalizationKeys.Window.Verify.Confirm];
        }

        public static Visibility Not(bool value)
        {
            return value ? Visibility.Collapsed : Visibility.Visible;
        }

        // The same page sends the link, and resends it
        private void OnVerifyEmailClick(object sender, RoutedEventArgs e)
        {
            _ = Launcher.LaunchUriAsync(Sync.VerifyEmailUri);
        }

        private void ShowNotesThen(Action action)
        {
            Navigation.ShowNotes();
            action();
        }

        // Sync writes to SQLite from its own thread; ending the process in the middle of that crashes in native code.
        private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            if (_isClosing)
            {
                return;
            }

            args.Cancel = true;
            _isClosing = true;

            // Stopping sync can take up to the two seconds below, and until it finishes the
            // window sits there looking as though the click did nothing. Dim it and stop taking
            // input, so closing reads as closing.
            //
            // Dimmed rather than hidden: the app is single-instanced, so a relaunch while this
            // one is still shutting down redirects into a process that is about to exit. A window
            // that is visibly finishing is one nobody tries to reopen.
            RootGrid.IsHitTestVisible = false;
            RootGrid.Opacity = 0.4;
            await Task.WhenAll(Sync.StopAsync(), WritingTools.ShutdownAsync()).WaitAsync(TimeSpan.FromSeconds(2))
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            Close();
        }

        private void OnSettingChanged(object? sender, string name)
        {
            if (name == nameof(ISettingsService.Theme))
            {
                ApplyTheme();
            }
        }

        private void ApplyTheme()
        {
            RootGrid.RequestedTheme = _settings.Theme;
            AppWindow.TitleBar.PreferredTheme = _settings.Theme switch
            {
                ElementTheme.Light => TitleBarTheme.Light,
                ElementTheme.Dark => TitleBarTheme.Dark,
                _ => TitleBarTheme.UseDefaultAppMode,
            };
        }

        // With "Show accent color on title bars" on, Windows picks the buttons' colour for an accent-coloured bar, which
        // can't be seen on this window's own background.
        private void ColorCaptionButtons()
        {
            bool isDark = RootGrid.ActualTheme == ElementTheme.Dark;
            Color? text = _themeSettings.HighContrast ? null : isDark ? Colors.White : Colors.Black;
            Color? inactive = _themeSettings.HighContrast ? null : isDark ? Color.FromArgb(255, 160, 160, 160) : Color.FromArgb(255, 110, 110, 110);

            AppWindowTitleBar bar = AppWindow.TitleBar;
            bar.ButtonForegroundColor = text;
            bar.ButtonHoverForegroundColor = text;
            bar.ButtonPressedForegroundColor = text;
            bar.ButtonInactiveForegroundColor = inactive;
            bar.ButtonHoverBackgroundColor = WithOpacity(text, 20);
            bar.ButtonPressedBackgroundColor = WithOpacity(text, 12);
        }

        private static Color? WithOpacity(Color? color, byte opacity)
        {
            return color is { } value ? Color.FromArgb(opacity, value.R, value.G, value.B) : null;
        }

        private static TextBox? FindTextBox(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if ((child as TextBox ?? FindTextBox(child)) is { } found)
                {
                    return found;
                }
            }

            return null;
        }

        // Typing "tag:" (or the start of a tag's name) offers the matching tags.
        private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                sender.ItemsSource = SearchQuery.SuggestTags(sender.Text, MainViewModel.Tags);
            }
        }

        // A chosen tag replaces only the word being typed, and typing carries on after it.
        private void OnSearchQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            if (args.ChosenSuggestion is not string tag)
            {
                return;
            }

            MainViewModel.SearchText = SearchQuery.ApplySuggestion(sender.Text, tag);
            sender.ItemsSource = null;
            if (FindTextBox(sender) is { } box)
            {
                box.Focus(FocusState.Programmatic);
                box.SelectionStart = box.Text.Length;
            }
        }

        private void OnPaneToggleRequested(TitleBar _, object __)
        {
            Navigation.CycleNavigationPanes();
        }

        private void OnRetrySyncClick(object _, RoutedEventArgs __)
        {
            SyncStatusFlyout.Hide();
            Sync.RetryNow();
        }

        private void OnCopySyncDetailsClick(object _, RoutedEventArgs __)
        {
            DataPackage package = new();
            package.SetText(Sync.ProblemDetails);
            Clipboard.SetContent(package);
        }

        private void OnUnsyncedChangeClick(object sender, RoutedEventArgs _)
        {
            if (sender is FrameworkElement { Tag: string id })
            {
                SyncStatusFlyout.Hide();
                Navigation.ShowNotes();
                MainViewModel.OpenNote(id);
            }
        }
    }
}
