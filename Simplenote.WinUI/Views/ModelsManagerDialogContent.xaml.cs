using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Simplenote.Core.Models;
using Simplenote.WinUI.Models;
using Simplenote.WinUI.Services;
using Simplenote.WinUI.ViewModels;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Simplenote.WinUI.Views
{
    /// <summary>A heading in the models list, with the models under it.</summary>
    public sealed class ModelGroup(string title, IEnumerable<WritingModelItemViewModel> models) : ObservableCollection<WritingModelItemViewModel>(models)
    {
        public string Title { get; } = title;
    }

    /// <summary>
    /// The models the writing tools can use, under "On this PC" (the one in use first) and "Available to download"
    /// (smallest first), found by name or publisher and narrowed down to a device.
    /// </summary>
    public sealed partial class ModelsManagerDialogContent : UserControl
    {
        private static string AnyDevice => App.Localizer[LocalizationKeys.Models.AnyDevice];

        private readonly IWritingTools _writingTools = App.Services.GetRequiredService<IWritingTools>();
        private readonly ISettingsService _settings = App.Services.GetRequiredService<ISettingsService>();
        private readonly List<WritingModelItemViewModel> _models = [];
        private readonly ObservableCollection<ModelGroup> _groups = [];
        private bool _isRegroupQueued;

        public ModelsManagerDialogContent()
        {
            InitializeComponent();

            Controls.ScreenReader.AnnounceWhenOpened(ErrorBar);
            ((CollectionViewSource)Resources["GroupedModels"]).Source = _groups;
            Loaded += async (_, _) => await LoadModelsAsync();
        }

        public static async Task ShowAsync(XamlRoot root, ElementTheme theme)
        {
            ContentDialog dialog = new()
            {
                XamlRoot = root,
                RequestedTheme = theme,
                Title = App.Localizer[LocalizationKeys.Models.Title],
                Content = new ModelsManagerDialogContent(),
                CloseButtonText = App.Localizer[LocalizationKeys.Common.Close],
                DefaultButton = ContentDialogButton.Close,
            };
            _ = await dialog.ShowAsync();
        }

        // The first time, this starts Foundry Local and fetches its catalog, which takes a while
        private async Task LoadModelsAsync()
        {
            try
            {
                foreach (WritingModel model in await _writingTools.ListModelsAsync())
                {
                    WritingModelItemViewModel item = new(model, _writingTools, _settings);
                    item.Chosen += OnModelChosen;
                    item.PropertyChanged += OnModelChanged;
                    _models.Add(item);
                }

                List<string> devices = [.. _models.Select(item => item.Model.Device).OfType<string>().Distinct().Order()];
                DeviceBox.ItemsSource = (List<string>)[AnyDevice, .. devices];
                DeviceBox.SelectedIndex = 0;
                DeviceBox.Visibility = devices.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

                FiltersPanel.Visibility = Visibility.Visible;
                Regroup();
            }
            catch (Exception e)
            {
                ErrorBar.Message = e.Message;
                ErrorBar.IsOpen = true;
            }
            finally
            {
                LoadingPanel.Visibility = Visibility.Collapsed;
            }
        }

        private void Regroup()
        {
            _isRegroupQueued = false;
            string? device = DeviceBox.SelectedIndex > 0 && DeviceBox.SelectedItem is string chosen ? chosen : null;
            List<WritingModelItemViewModel> shown = [.. CommandSearch.Filter(_models, item => $"{item.Model.DisplayName} {item.Model.Publisher}", SearchBox.Text)
                .Where(item => device is null || item.Model.Device == device)];

            _groups.Clear();
            AddGroup(App.Localizer[LocalizationKeys.Models.Group.OnThisPc], shown.Where(item => item.Model.IsDownloaded)
                .OrderByDescending(item => item.IsInUse)
                .ThenBy(item => item.Model.DisplayName, StringComparer.CurrentCultureIgnoreCase));
            AddGroup(App.Localizer[LocalizationKeys.Models.Group.Available], shown.Where(item => !item.Model.IsDownloaded)
                .OrderBy(item => item.Model.SizeBytes ?? long.MaxValue)
                .ThenBy(item => item.Model.DisplayName, StringComparer.CurrentCultureIgnoreCase));

            ModelsListView.Visibility = _groups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            NoMatchText.Visibility = _groups.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void AddGroup(string title, IEnumerable<WritingModelItemViewModel> models)
        {
            ModelGroup group = new(title, models);
            if (group.Count > 0)
            {
                _groups.Add(group);
            }
        }

        private void OnFiltersChanged(object sender, object e)
        {
            if (_models.Count > 0)
            {
                Regroup();
            }
        }

        // A model downloaded, deleted or chosen moves; several changes at once (choosing one changes them all) regroup once
        private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(WritingModelItemViewModel.Model) or nameof(WritingModelItemViewModel.IsInUse) && !_isRegroupQueued)
            {
                _isRegroupQueued = true;
                _ = DispatcherQueue.TryEnqueue(Regroup);
            }
        }

        private void OnModelChosen(object? sender, EventArgs e)
        {
            foreach (WritingModelItemViewModel item in _models)
            {
                item.IsInUse = item == sender;
            }
        }
    }
}
