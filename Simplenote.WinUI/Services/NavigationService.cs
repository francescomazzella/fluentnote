using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Simplenote.WinUI.Views;

namespace Simplenote.WinUI.Services
{
    public sealed partial class NavigationService : ObservableObject, INavigationService
    {
        private Frame? _rootFrame;
        private Frame? _contentFrame;

        [ObservableProperty]
        public partial bool IsShellShown { get; private set; }

        [ObservableProperty]
        public partial bool IsNavigationPaneOpen { get; set; } = true;

        [ObservableProperty]
        public partial bool IsNotesPaneOpen { get; set; } = true;

        public bool IsNavigationPaneOverlay { get; set; }

        /// <summary>The page shown in the shell (notes or settings), if the shell is shown.</summary>
        public object? CurrentPage => _contentFrame?.Content;

        public void Initialize(Frame rootFrame)
        {
            _rootFrame = rootFrame;
        }

        public void SetContentFrame(Frame? contentFrame)
        {
            _contentFrame = contentFrame;
        }

        public void ShowLogin(string? message = null)
        {
            Navigate(typeof(LoginPage), message);
            IsShellShown = false;
        }

        public void ShowShell()
        {
            Navigate(typeof(ShellPage));
            IsShellShown = true;
        }

        public void ShowNotes()
        {
            if (!IsShellShown)
            {
                ShowShell();
            }
            else if (_contentFrame is { Content: not MainPage })
            {
                _contentFrame.Navigate(typeof(MainPage));
            }
        }

        public void ShowSettings()
        {
            if (IsShellShown && _contentFrame is { Content: not SettingsPage })
            {
                _contentFrame.Navigate(typeof(SettingsPage));
            }
        }

        /// <summary>Hides the sidebar and the note list, leaving the note; again shows them both.</summary>
        public void ToggleFocusMode()
        {
            bool focused = !IsNavigationPaneOpen && !IsNotesPaneOpen;
            IsNavigationPaneOpen = focused;
            IsNotesPaneOpen = focused;
        }

        // On a page with no note list, such as settings, the sidebar is the only pane to cycle:
        // the other two steps would land on a pane nobody can see.
        public void CycleNavigationPanes()
        {
            if (IsNavigationPaneOverlay || CurrentPage is not MainPage)
            {
                IsNavigationPaneOpen = !IsNavigationPaneOpen;
            }
            else if (IsNavigationPaneOpen && IsNotesPaneOpen)
            {
                IsNavigationPaneOpen = false;
            }
            else if (IsNotesPaneOpen && !IsNavigationPaneOpen)
            {
                IsNotesPaneOpen = false;
            }
            else
            {
                IsNavigationPaneOpen = true;
                IsNotesPaneOpen = true;
            }
        }

        [RelayCommand]
        private void ToggleNotesPane()
        {
            IsNotesPaneOpen = !IsNotesPaneOpen;
        }

        [RelayCommand]
        private void ToggleNavigationPane()
        {
            IsNavigationPaneOpen = !IsNavigationPaneOpen;
        }

        private void Navigate(Type pageType, object? parameter = null)
        {
            Frame frame = _rootFrame ?? throw new InvalidOperationException("NavigationService.Initialize wasn't called.");

            SetContentFrame(null);

            frame.Navigate(pageType, parameter, new DrillInNavigationTransitionInfo());

            frame.BackStack.Clear();
        }
    }
}
