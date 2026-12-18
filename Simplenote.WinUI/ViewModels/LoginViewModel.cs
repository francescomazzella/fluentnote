using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LocalizationKit;
using Simplenote.Sync.Auth;
using Simplenote.WinUI.Services;

namespace Simplenote.WinUI.ViewModels
{
    public sealed partial class LoginViewModel(
        SimperiumAuth simperiumAuth,
        SimplenoteAccountClient simplenoteAccountClient,
        ICredentialService credentialService,
        INavigationService navigationService,
        ISettingsService settings,
        ILocalizer localizer) : ObservableObject
    {
        private const int CodeLength = 6;

        // Kept in a field: the parameter itself only initializes properties, so it isn't captured as well
        private readonly ISettingsService _settings = settings;
        private readonly ILocalizer _localizer = localizer;
        private CancellationTokenSource? _resendCountdown;

        /// <summary>A self-hosted server's address; empty for Simplenote.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsCustomServer), nameof(IsSimplenoteServer), nameof(IsEmailHintVisible),
            nameof(IsSimplenotePasswordHelpVisible), nameof(IsSignUpLinkVisible))]
        public partial string ServerAddress { get; set; } = settings.ServerAddress;

        /// <summary>Whether the server fields are expanded; while collapsed, Simplenote is used and what was typed is kept.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsCustomServer), nameof(IsSimplenoteServer), nameof(IsEmailHintVisible),
            nameof(IsSimplenotePasswordHelpVisible), nameof(IsSignUpLinkVisible), nameof(ServerToggleGlyph))]
        public partial bool IsServerBoxVisible { get; set; } = settings.ServerAddress.Length > 0;

        public string ServerToggleGlyph => IsServerBoxVisible ? "\uE70E" : "\uE70D";

        /// <summary>The self-hosted server's own app ID and API key; empty for Simplenote's.</summary>
        [ObservableProperty]
        public partial string ServerAppId { get; set; } = settings.ServerAppId;

        [ObservableProperty]
        public partial string ServerApiKey { get; set; } = settings.ServerApiKey;

        public bool IsCustomServer => IsServerBoxVisible && ServerAddress.Trim().Length > 0;

        private string ChosenServerAddress => IsServerBoxVisible ? ServerAddress : string.Empty;

        public bool IsSimplenoteServer => !IsCustomServer;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsNotBusy), nameof(CanEditEmail))]
        [NotifyCanExecuteChangedFor(nameof(ResendCodeCommand))]
        public partial bool IsBusy { get; set; }

        public bool IsNotBusy => !IsBusy;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CodeSentText))]
        public partial string Username { get; set; } = settings.LastEmail;

        [ObservableProperty]
        public partial string Password { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string Code { get; set; } = string.Empty;

        // Codes are read off a screen and pasted with the spaces or dashes they were shown with, and
        // the sixth character is always the end of one: nothing is left to press.
        partial void OnCodeChanged(string value)
        {
            string entered = new([.. value.Where(char.IsLetterOrDigit).Take(CodeLength)]);
            if (entered != value)
            {
                Code = entered;
            }
            else if (entered.Length == CodeLength && IsAwaitingCode && IsNotBusy)
            {
                SubmitCommand.Execute(null);
            }
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        public partial string ErrorMessage { get; set; } = string.Empty;

        public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsLoggingInWithEmail), nameof(SubmitText), nameof(IsPasswordVisible), nameof(IsEmailHintVisible),
            nameof(IsSimplenotePasswordHelpVisible))]
        public partial bool IsLoggingInWithPassword { get; set; } = settings.ServerAddress.Length > 0;

        public bool IsLoggingInWithEmail => !IsLoggingInWithPassword;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SubmitText), nameof(IsCodeVisible), nameof(CanEditEmail))]
        public partial bool IsAwaitingCode { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(
            nameof(SubmitText),
            nameof(Title),
            nameof(IsLoggingIn),
            nameof(IsPasswordVisible),
            nameof(IsCodeVisible),
            nameof(IsEmailHintVisible),
            nameof(IsSimplenotePasswordHelpVisible),
            nameof(IsSignUpLinkVisible),
            nameof(CanEditEmail))]
        public partial bool IsSigningUp { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsAwaitingSignupLink))]
        public partial string SignupMessage { get; set; } = string.Empty;

        public bool IsAwaitingSignupLink => SignupMessage.Length > 0;

        public bool IsLoggingIn => !IsSigningUp;

        public string Title => _localizer[IsSigningUp ? "Login.Title.SignUp" : "Login.Title.LogIn"];

        public bool IsPasswordVisible => IsLoggingInWithPassword && (IsLoggingIn || IsCustomServer);

        public bool IsCodeVisible => IsLoggingIn && IsAwaitingCode;

        public bool IsEmailHintVisible => IsLoggingIn && IsLoggingInWithEmail && IsSimplenoteServer;

        // Logging in with an emailed code, signing up and resetting the password are Simplenote's own services
        public bool IsSimplenotePasswordHelpVisible => IsPasswordVisible && IsSimplenoteServer;

        public bool IsSignUpLinkVisible => IsLoggingIn;

        public bool CanEditEmail => IsNotBusy && !IsCodeVisible;

        public string SubmitText => _localizer[
            IsSigningUp ? "Login.Submit.SignUp"
            : IsLoggingInWithPassword || IsAwaitingCode ? "Login.Submit.LogIn"
            : "Login.Submit.LogInWithEmail"];

        public string CodeSentText =>
            _localizer.Format(
                LocalizationKeys.Login.CodeSent,
                new Dictionary<string, object?> { ["email"] = Username.Trim() });

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ResendText))]
        [NotifyCanExecuteChangedFor(nameof(ResendCodeCommand))]
        public partial int ResendSecondsLeft { get; set; }

        public string ResendText => ResendSecondsLeft > 0
            ? _localizer.Format(
                LocalizationKeys.Login.ResendCodeCountdown,
                new Dictionary<string, object?> { ["seconds"] = ResendSecondsLeft })
            : _localizer["Login.ResendCode"];

        partial void OnIsSigningUpChanged(bool value)
        {
            IsAwaitingCode = false;
            SignupMessage = string.Empty;
            ErrorMessage = string.Empty;
        }

        partial void OnIsLoggingInWithPasswordChanged(bool value)
        {
            IsAwaitingCode = false;
            ErrorMessage = string.Empty;
        }

        partial void OnServerAddressChanged(string value)
        {
            if (IsCustomServer)
            {
                // A self-hosted server has no emailed codes, for logging in or for signing up
                IsLoggingInWithPassword = true;
            }
        }

        partial void OnIsServerBoxVisibleChanged(bool value)
        {
            if (ServerAddress.Trim().Length > 0)
            {
                // Password login was only forced by the server; back on Simplenote, its default (emailed code) returns
                IsLoggingInWithPassword = value;
            }
        }

        [RelayCommand]
        private async Task SubmitAsync()
        {
            ErrorMessage = string.Empty;
            IsBusy = true;

            try
            {
                if (IsSigningUp && IsCustomServer)
                {
                    if (!SimperiumServer.TryParse(ServerAddress, ServerAppId, ServerApiKey, out SimperiumServer newServer))
                    {
                        ErrorMessage = _localizer["Login.Error.ServerAddressRequired"];
                        return;
                    }

                    Complete(await simperiumAuth.CreateAsync(Username.Trim().ToLowerInvariant(), Password, newServer), newServer);
                }
                else if (IsSigningUp)
                {
                    await simplenoteAccountClient.RequestSignupAsync(Username);
                    SignupMessage = _localizer.Format(
                        "Login.SignupSent",
                        new Dictionary<string, object?> { ["email"] = Username.Trim() });
                }
                else if (IsLoggingInWithPassword)
                {
                    if (!SimperiumServer.TryParse(ChosenServerAddress, ServerAppId, ServerApiKey, out SimperiumServer server))
                    {
                        ErrorMessage = _localizer["Login.Error.ServerAddressRequired"];
                        return;
                    }

                    Complete(await simperiumAuth.AuthorizeAsync(Username.Trim().ToLowerInvariant(), Password, server), server.IsSimplenote ? null : server);
                }
                else if (!IsAwaitingCode)
                {
                    await simplenoteAccountClient.RequestLoginAsync(Username.Trim().ToLowerInvariant());
                    IsAwaitingCode = true;
                    _ = RunResendCountdownAsync();
                }
                else
                {
                    Complete(await simplenoteAccountClient.CompleteLoginAsync(Username, Code), server: null);
                }
            }
            catch (SimperiumAuthException ex)
            {
                ErrorMessage = _localizer[ex.Reason switch
                {
                    AuthFailure.InvalidCredentials => "Login.Error.InvalidCredentials",
                    AuthFailure.CompromisedPassword => "Login.Error.CompromisedPassword",
                    AuthFailure.VerificationRequired => "Login.Error.VerificationRequired",
                    AuthFailure.TooManyRequests => "Login.Error.TooManyAttempts",
                    AuthFailure.SignupNotAllowed => "Login.Error.SignupNotAllowed",
                    AuthFailure.PasswordTooShort => "Login.Error.PasswordTooShort",
                    AuthFailure.AccountExists => "Login.Error.AccountExists",
                    _ => "Login.Error.Unknown"
                }];
            }
            catch (SimplenoteAccountException ex)
            {
                ErrorMessage = _localizer[
                    ex.IsRateLimited ? "Login.Error.TooManyAttempts"
                    : IsSigningUp ? "Login.Error.SignupFailed"
                    : IsAwaitingCode ? "Login.Error.InvalidCode"
                    : "Login.Error.LogInFailed"];
            }
            catch (ArgumentException)
            {
                ErrorMessage = _localizer[IsAwaitingCode ? "Login.Error.CodeFormat" : "Login.Error.EmailRequired"];
            }
            catch (HttpRequestException)
            {
                ErrorMessage = IsCustomServer
                    ? CustomServerUnreachable()
                    : _localizer["Login.Error.Unreachable"];
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand(CanExecute = nameof(CanResendCode))]
        private async Task ResendCodeAsync()
        {
            ErrorMessage = string.Empty;
            IsBusy = true;
            try
            {
                await simplenoteAccountClient.RequestLoginAsync(Username);
                _ = RunResendCountdownAsync();
            }
            catch (SimplenoteAccountException ex)
            {
                ErrorMessage = _localizer[ex.IsRateLimited
                    ? "Login.Error.TooManyCodeRequests"
                    : "Login.Error.ResendFailed"];
            }
            catch (ArgumentException)
            {
                ErrorMessage = _localizer["Login.Error.EmailRequired"];
            }
            catch (HttpRequestException)
            {
                ErrorMessage = _localizer["Login.Error.Unreachable"];
            }
            finally
            {
                IsBusy = false;
            }
        }

        private bool CanResendCode()
        {
            return ResendSecondsLeft == 0 && !IsBusy;
        }

        private async Task RunResendCountdownAsync()
        {
            _resendCountdown?.Cancel();
            using CancellationTokenSource cancellation = new();
            _resendCountdown = cancellation;
            try
            {
                for (ResendSecondsLeft = 60; ResendSecondsLeft > 0; ResendSecondsLeft--)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellation.Token);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                if (_resendCountdown == cancellation)
                {
                    _resendCountdown = null;
                }
            }
        }

        [RelayCommand]
        private void LogInManually()
        {
            IsLoggingInWithPassword = true;
        }

        [RelayCommand]
        private void LogInWithEmail()
        {
            IsLoggingInWithPassword = false;
        }

        [RelayCommand]
        private void StartSignUp()
        {
            IsSigningUp = true;
        }

        [RelayCommand]
        private void StartLogIn()
        {
            IsSigningUp = false;
        }

        [RelayCommand]
        private void UseDifferentEmail()
        {
            IsAwaitingCode = false;
            Code = string.Empty;
        }

        // Names the address tried, since a missing port or the wrong scheme is the usual cause
        private string CustomServerUnreachable()
        {
            string where = SimperiumServer.TryParse(ServerAddress, out SimperiumServer server)
                ? server.AuthUri.GetLeftPart(UriPartial.Authority)
                : ServerAddress.Trim();
            return _localizer.Format(
                LocalizationKeys.Login.Error.CustomServerUnreachable,
                new Dictionary<string, object?> { ["server"] = where });
        }

        [RelayCommand]
        private void ToggleServerBox()
        {
            IsServerBoxVisible = !IsServerBoxVisible;
        }

        private void Complete(AuthSession session, SimperiumServer? server)
        {
            _settings.ServerAddress = server is null ? string.Empty : ServerAddress.Trim();
            _settings.ServerAppId = server?.AppId ?? string.Empty;
            _settings.ServerApiKey = server?.ApiKey ?? string.Empty;
            _settings.LastEmail = session.Email;
            credentialService.Save(session);
            navigationService.ShowShell();
        }
    }
}
