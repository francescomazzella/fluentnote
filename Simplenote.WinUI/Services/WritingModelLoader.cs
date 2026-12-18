using CommunityToolkit.Mvvm.ComponentModel;

namespace Simplenote.WinUI.Services
{
    /// <summary>
    /// Loads the writing tools' model when the app starts, if Settings asks, so the first tool used doesn't wait. The
    /// title bar shows how it's going.
    /// </summary>
    public sealed partial class WritingModelLoader : ObservableObject
    {
        private readonly ISettingsService _settings;
        private readonly IWritingTools _tools;

        public WritingModelLoader(ISettingsService settings, IWritingTools tools)
        {
            _settings = settings;
            _tools = tools;
            _settings.SettingChanged += OnSettingChanged;
        }

        [ObservableProperty]
        public partial bool IsLoading { get; private set; }

        /// <summary>What it's doing, such as downloading GPU support first.</summary>
        [ObservableProperty]
        public partial string Status { get; private set; } = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasProblem))]
        public partial string Problem { get; private set; } = string.Empty;

        public bool HasProblem => Problem.Length > 0;

        public void LoadIfAsked()
        {
            if (_settings.LoadWritingModelAtStart && _settings.IsWritingToolsEnabled && _settings.WritingModelId is { Length: > 0 } id)
            {
                _ = LoadAsync(id);
            }
        }

        public void DismissProblem()
        {
            Problem = string.Empty;
        }

        // Turning it on, or choosing another model while it's on, loads it now
        private void OnSettingChanged(object? _, string name)
        {
            if (name is nameof(ISettingsService.LoadWritingModelAtStart) or nameof(ISettingsService.WritingModelId))
            {
                LoadIfAsked();
            }
        }

        private async Task LoadAsync(string id)
        {
            if (IsLoading)
            {
                return;
            }

            IsLoading = true;
            Problem = string.Empty;
            Status = App.Localizer[LocalizationKeys.WritingTools.LoadingWritingModel];
            Progress<string> progress = new(message => Status = message);
            try
            {
                // Starting Foundry Local takes a while, and not all of it is asynchronous
                await Task.Run(() => _tools.LoadAsync(id, progress));
            }
            catch (Exception e)
            {
                Problem = e.Message;
            }
            finally
            {
                IsLoading = false;
            }
        }
    }
}
