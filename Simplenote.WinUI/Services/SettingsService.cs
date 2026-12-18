using Microsoft.UI.Xaml;
using Simplenote.WinUI.Models;
using System.Runtime.CompilerServices;
using Windows.Foundation.Collections;
using Windows.Storage;

namespace Simplenote.WinUI.Services
{
    public sealed class SettingsService : ISettingsService
    {
        public const double DefaultTextSize = 15.0;

        private readonly IPropertySet _values = ApplicationData.Current.LocalSettings.Values;

        public event EventHandler<string>? SettingChanged;

        public NoteListDisplay NoteListDisplay
        {
            get => GetEnum(NoteListDisplay.TitleAndPreview);
            set => Set(value.ToString());
        }

        public LineLength LineLength
        {
            get => GetEnum(LineLength.Narrow);
            set => Set(value.ToString());
        }

        public NoteSortOrder SortOrder
        {
            get => GetEnum(NoteSortOrder.ModifiedNewest);
            set => Set(value.ToString());
        }

        public bool SortTagsAlphabetically
        {
            get => _values.TryGetValue(nameof(SortTagsAlphabetically), out object? value) && value is true;
            set => Set(value);
        }

        public double TextSize
        {
            get => _values.TryGetValue(nameof(TextSize), out object? value) && value is double size ? size : DefaultTextSize;
            set => Set(value);
        }

        public ElementTheme Theme
        {
            get => GetEnum(ElementTheme.Default);
            set => Set(value.ToString());
        }

        public bool UseWebViewPreview
        {
            get => _values.TryGetValue(nameof(UseWebViewPreview), out object? value) && value is true;
            set => Set(value);
        }

        // On unless turned off: notes keep rendering the way they did before the setting existed.
        public bool UseExtendedMarkdown
        {
            get => !_values.TryGetValue(nameof(UseExtendedMarkdown), out object? value) || value is not false;
            set => Set(value);
        }

        public bool CheckSpelling
        {
            get => !_values.TryGetValue(nameof(CheckSpelling), out object? value) || value is not false;
            set => Set(value);
        }

        public bool IsWritingToolsEnabled
        {
            get => !_values.TryGetValue(nameof(IsWritingToolsEnabled), out object? value) || value is not false;
            set => Set(value);
        }

        public string WritingModelId
        {
            get => _values.TryGetValue(nameof(WritingModelId), out object? value) && value is string id ? id : string.Empty;
            set => Set(value);
        }

        public bool LoadWritingModelAtStart
        {
            get => _values.TryGetValue(nameof(LoadWritingModelAtStart), out object? value) && value is true;
            set => Set(value);
        }

        public double NotesPaneWidth
        {
            get => _values.TryGetValue(nameof(NotesPaneWidth), out object? value) && value is double size ? size : 320.0;
            set => Set(value);
        }

        public string Language
        {
            get => _values.TryGetValue(nameof(Language), out object? value) && value is string language ? language : string.Empty;
            set => Set(value);
        }

        public string ServerAddress
        {
            get => _values.TryGetValue(nameof(ServerAddress), out object? value) && value is string address ? address : string.Empty;
            set => Set(value);
        }

        public string ServerAppId
        {
            get => _values.TryGetValue(nameof(ServerAppId), out object? value) && value is string appId ? appId : string.Empty;
            set => Set(value);
        }

        public string ServerApiKey
        {
            get => _values.TryGetValue(nameof(ServerApiKey), out object? value) && value is string apiKey ? apiKey : string.Empty;
            set => Set(value);
        }

        public string LastEmail
        {
            get => _values.TryGetValue(nameof(LastEmail), out object? value) && value is string email ? email : string.Empty;
            set => Set(value);
        }

        private T GetEnum<T>(T defaultValue, [CallerMemberName] string? propertyName = null) where T : struct, Enum
        {
            return _values.TryGetValue(propertyName, out object? value) && value is string stringValue && Enum.TryParse(stringValue, out T enumValue)
                ? enumValue
                : defaultValue;
        }

        private void Set(object value, [CallerMemberName] string? propertyName = null)
        {
            if (Equals(_values.TryGetValue(propertyName, out object? existingValue) ? existingValue : null, value))
            {
                return;
            }
            _values[propertyName] = value;
            SettingChanged?.Invoke(this, propertyName ?? string.Empty);
        }
    }
}
