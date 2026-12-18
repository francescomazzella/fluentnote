using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LocalizationKit;
using Microsoft.UI.Xaml;
using Simplenote.Sync.Auth;
using Simplenote.WinUI.Models;
using Simplenote.WinUI.Services;
using System.Globalization;
using Windows.System;
using Windows.System.UserProfile;

namespace Simplenote.WinUI.ViewModels
{
    public sealed partial class SettingsViewModel(
        ICredentialService credentials,
        SyncService sync,
        ISettingsService settings,
        SimplenoteAccountClient accountClient,
        ILocalizationContext localization,
        ILocalizer localizer) : ObservableObject
    {
        // Index 0 follows Windows; the rest line up with the ComboBox items in SettingsPage.xaml.
        private static readonly string[] _languageCultures = ["", "en-US", "it-IT", "es-ES"];

        public string Email => credentials.Load()?.Email ?? string.Empty;

        public bool IsCustomServer => settings.ServerAddress.Length > 0;

        // Changing the password and deleting the account are done on Simplenote's site
        public bool IsSimplenoteServer => !IsCustomServer;

        public string AccountDescription => IsCustomServer
            ? localizer.Format(
                LocalizationKeys.Settings.Account.CustomServerDescription,
                new Dictionary<string, object?> { ["server"] = settings.ServerAddress })
            : localizer["Settings.Account.SimplenoteDescription"];

        public int LanguageIndex
        {
            get
            {
                int index = Array.FindIndex(
                    _languageCultures,
                    culture => string.Equals(culture, settings.Language, StringComparison.OrdinalIgnoreCase));

                return index < 0 ? 0 : index;
            }

            set
            {
                if (value < 0 || value >= _languageCultures.Length || value == LanguageIndex)
                {
                    return;
                }

                settings.Language = _languageCultures[value];
                _ = ApplyLanguageAsync(_languageCultures[value]);
            }
        }

        /// <summary>
        /// Switches the language. An empty culture means "follow Windows", and a Windows language
        /// the app has no translations for lands on the default culture rather than failing.
        /// </summary>
        private async Task ApplyLanguageAsync(string culture)
        {
            CultureInfo requested = culture.Length == 0
                ? WindowsCulture()
                : CultureInfo.GetCultureInfo(culture);

            try
            {
                await localization.SetCultureAsync(requested);
            }
            catch (Exception ex) when (ex is CultureNotSupportedException or CultureNotFoundException)
            {
                await localization.SetCultureAsync(localization.DefaultCulture);
            }

            // WinUI's and the Toolkit's own strings come from MRT rather than from this engine, and
            // they follow this override. Controls already on screen keep what they loaded.
            App.ApplyFrameworkLanguage(culture);

            // Anything built from a translation in code, rather than resolved in XAML, re-reads here.
            OnPropertyChanged(nameof(AccountDescription));
        }

        // Not InstalledUICulture or CurrentUICulture: in a packaged app those report the language the
        // app itself resolved to, which PrimaryLanguageOverride has already had its say in, so
        // following Windows would only ever return the language the app was started in.
        private CultureInfo WindowsCulture()
        {
            foreach (string language in GlobalizationPreferences.Languages)
            {
                if (localization.NegotiateCulture(language) is { } supported)
                {
                    return supported;
                }
            }

            return localization.DefaultCulture;
        }

        public int NoteListDisplayIndex
        {
            get => (int)settings.NoteListDisplay;
            set => SetIndex(value, index => settings.NoteListDisplay = (NoteListDisplay)index);
        }

        public int LineLengthIndex
        {
            get => (int)settings.LineLength;
            set => SetIndex(value, index => settings.LineLength = (LineLength)index);
        }

        public int SortOrderIndex
        {
            get => (int)settings.SortOrder;
            set => SetIndex(value, index => settings.SortOrder = (NoteSortOrder)index);
        }

        /// <summary>Which of the offered sizes the editor uses, as an index into them.</summary>
        /// <remarks>
        /// The slider works in steps rather than points, so what it binds to is the index. A setting
        /// saved before this scale existed lands on the nearest step.
        /// </remarks>
        public int TextSizeIndex
        {
            get => TextSizes.IndexOf(settings.TextSize);
            set => settings.TextSize = TextSizes.At(value);
        }

        public double TextSize
        {
            get => settings.TextSize;
            set => settings.TextSize = value;
        }

        public int ThemeIndex
        {
            get => (int)settings.Theme;
            set => SetIndex(value, index => settings.Theme = (ElementTheme)index);
        }

        public bool UseWebViewPreview
        {
            get => settings.UseWebViewPreview;
            set => settings.UseWebViewPreview = value;
        }

        public bool SortTagsAlphabetically
        {
            get => settings.SortTagsAlphabetically;
            set => settings.SortTagsAlphabetically = value;
        }

        public bool UseExtendedMarkdown
        {
            get => settings.UseExtendedMarkdown;
            set => settings.UseExtendedMarkdown = value;
        }

        public bool CheckSpelling
        {
            get => settings.CheckSpelling;
            set => settings.CheckSpelling = value;
        }

        public bool IsWritingToolsEnabled
        {
            get => settings.IsWritingToolsEnabled;
            set => settings.IsWritingToolsEnabled = value;
        }

        public bool LoadWritingModelAtStart
        {
            get => settings.LoadWritingModelAtStart;
            set => settings.LoadWritingModelAtStart = value;
        }

        public async Task<bool> RequestAccountDeletionAsync()
        {
            if (credentials.Load() is not { } session)
            {
                return false;
            }

            try
            {
                await accountClient.RequestAccountDeletionAsync(session);
                return true;
            }
            catch (Exception ex) when (ex is SimplenoteAccountException or HttpRequestException)
            {
                return false;
            }
        }

        private static void SetIndex(int index, Action<int> setValue)
        {
            if (index >= 0)
            {
                setValue(index);
            }
        }

        [RelayCommand]
        private async Task LogOutAsync()
        {
            await sync.SignOutAsync();
        }

        [RelayCommand]
        private async Task ChangePasswordAsync()
        {
            await Launcher.LaunchUriAsync(SimplenoteAccountClient.GetResetPasswordUri(Email));
        }
    }
}
