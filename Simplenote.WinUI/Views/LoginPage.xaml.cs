using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using LocalizationKit.WinUI;
using Simplenote.WinUI.Controls;
using Simplenote.WinUI.ViewModels;
using System.ComponentModel;
using Windows.System;

namespace Simplenote.WinUI.Views
{
    public sealed partial class LoginPage : Page
    {
        public LoginPage()
        {
            InitializeComponent();

            ScreenReader.AnnounceWhenOpened(ErrorBar);
            ScreenReader.AnnounceWhenOpened(SignupBar);

            // The link in each of these sentences only becomes a link if its command is already set
            // when the inlines are built, which happens on the dispatcher right after this: x:Bind
            // would have supplied the command later, when the page loads, and the link would be text.
            Loc.SetLinkCommand(EmailHintText, ViewModel.LogInManuallyCommand);
            Loc.SetLinkCommand(LogInWithEmailText, ViewModel.LogInWithEmailCommand);
            Loc.SetLinkCommand(SignUpPromptText, ViewModel.StartSignUpCommand);
            Loc.SetLinkCommand(LogInPromptText, ViewModel.StartLogInCommand);

            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            Unloaded += (_, _) => ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            Loaded += (_, _) => FocusFirstEmptyField();
        }

        public LoginViewModel ViewModel { get; } = App.Services.GetRequiredService<LoginViewModel>();

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is string message)
            {
                ViewModel.ErrorMessage = message;
            }
        }

        // Text and password boxes keep Enter to themselves, so the Log in button's Enter shortcut doesn't get it from them
        private void OnFieldPreviewKeyDown(object _, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter && ViewModel.IsNotBusy && ViewModel.SubmitCommand.CanExecute(null))
            {
                e.Handled = true;
                ViewModel.SubmitCommand.Execute(null);
            }
        }

        // A box that was collapsed cannot take focus in the same pass that reveals it.
        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            Control? revealed = e.PropertyName switch
            {
                nameof(LoginViewModel.IsCodeVisible) when ViewModel.IsCodeVisible => CodeBox,
                nameof(LoginViewModel.IsPasswordVisible) when ViewModel.IsPasswordVisible => PasswordBox,
                _ => null
            };

            if (revealed is not null)
            {
                // The box that appeared is the second thing to fill in: an email still missing comes first.
                Control target = ViewModel.Username.Length == 0 ? EmailBox : revealed;
                _ = DispatcherQueue.TryEnqueue(() => target.Focus(FocusState.Programmatic));
            }
        }

        private void FocusFirstEmptyField()
        {
            Control field = ViewModel.Username.Length == 0 || !ViewModel.IsPasswordVisible
                ? EmailBox
                : PasswordBox;

            _ = field.Focus(FocusState.Programmatic);
        }
    }
}
