using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Simplenote.Core.Models;
using Simplenote.WinUI.Models;
using Simplenote.WinUI.Services;

namespace Simplenote.WinUI.ViewModels
{
    public sealed partial class WritingModelItemViewModel(WritingModel model, IWritingTools writingTools, ISettingsService settings) : ObservableObject
    {
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanDownload), nameof(CanUse), nameof(CanDelete), nameof(Caption), nameof(Details), nameof(HasDetails),
            nameof(DownloadAutomationName), nameof(CancelAutomationName), nameof(UseAutomationName), nameof(DeleteAutomationName))]
        [NotifyCanExecuteChangedFor(nameof(DownloadCommand), nameof(UseCommand), nameof(DeleteCommand))]
        public partial WritingModel Model { get; set; } = model;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanUse))]
        [NotifyCanExecuteChangedFor(nameof(UseCommand))]
        public partial bool IsInUse { get; set; } = model.Id == settings.WritingModelId;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanDownload), nameof(Caption))]
        public partial bool IsDownloading { get; set; }

        /// <summary>From 0 to 1.</summary>
        [ObservableProperty]
        public partial double DownloadProgress { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Caption))]
        public partial string? Error { get; set; }

        /// <summary>What choosing it is doing, such as downloading GPU support, while it does.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Caption))]
        public partial string? Status { get; set; }

        /// <summary>Raised when this model is chosen, so the others stop showing as in use.</summary>
        public event EventHandler? Chosen;

        public bool CanDownload => !Model.IsDownloaded && !IsDownloading && Model.CantRunReason is null;

        public bool CanUse => Model.IsDownloaded && !IsInUse && Model.CantRunReason is null;

        public bool CanDelete => Model.IsManageable && Model.IsDownloaded;

        /// <summary>Its state, size, publisher and device, as "Downloaded · 2.4 GB · Microsoft · GPU · Thinks first, so slower".</summary>
        public string Caption => Error ?? Status ?? Model.CantRunReason ?? string.Join(" · ", new[]
        {
            IsDownloading ? App.Localizer[LocalizationKeys.Models.State.Downloading]
                : !Model.IsManageable ? App.Localizer[LocalizationKeys.Models.State.Foundry]
                : Model.IsDownloaded ? App.Localizer[LocalizationKeys.Models.State.Downloaded]
                : null,
            Size(Model.SizeBytes),
            Model.Publisher,
            Model.Device,

            // Those that can skip it are asked to, so don't think here
            Model.Reasoning == Reasoning.Always ? App.Localizer[LocalizationKeys.Models.Reasoning] : null,
        }.Where(part => !string.IsNullOrEmpty(part)));

        /// <summary>How much text it can take in at once, and its license.</summary>
        public string Details => string.Join(" · ", new[]
        {
            Model.ContextLength is { } tokens and > 0 ? Text(LocalizationKeys.Models.Context, "tokens", Tokens(tokens)) : null,
            Model.License is { Length: > 0 } license ? Text(LocalizationKeys.Models.License, "license", license) : null,
            Model.ProviderToDownload is { } provider ? Text(LocalizationKeys.Models.AlsoNeeds, "provider", provider) : null,
        }.Where(part => part is not null));

        public bool HasDetails => Details.Length > 0;

        public string DownloadAutomationName => Text(LocalizationKeys.Models.DownloadFor, "model", Model.DisplayName);

        public string CancelAutomationName => Text(LocalizationKeys.Models.CancelFor, "model", Model.DisplayName);

        public string UseAutomationName => Text(LocalizationKeys.Models.UseFor, "model", Model.DisplayName);

        public string DeleteAutomationName => Text(LocalizationKeys.Models.DeleteFor, "model", Model.DisplayName);

        /// <summary>One resource with one argument, which is most of what this view model says.</summary>
        /// <param name="key">The resource.</param>
        /// <param name="name">The argument's name in the message.</param>
        /// <param name="value">Its value.</param>
        /// <returns>The formatted text.</returns>
        private static string Text(string key, string name, object? value)
        {
            return App.Localizer.Format(key, new Dictionary<string, object?> { [name] = value });
        }

        private static string? Size(long? bytes)
        {
            return bytes switch
            {
                null or <= 0 => null,
                < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024.0):F0} MB",
                _ => $"{bytes / (1024.0 * 1024.0 * 1024.0):F1} GB",
            };
        }

        private static string Tokens(long tokens)
        {
            return tokens >= 1024 ? $"{tokens / 1024}K" : tokens.ToString(System.Globalization.CultureInfo.CurrentCulture);
        }

        [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanDownload))]
        private async Task DownloadAsync(CancellationToken cancellationToken)
        {
            Error = null;
            DownloadProgress = 0;
            IsDownloading = true;
            try
            {
                string? provider = await writingTools.DownloadAsync(Model.Id, new Progress<double>(progress => DownloadProgress = progress), cancellationToken);
                Model = Model with { IsDownloaded = true, ProviderToDownload = provider };
            }
            catch (OperationCanceledException)
            {
            }
            catch (ModelCantRunException e)
            {
                Model = Model with { CantRunReason = e.Message };
            }
            catch (Exception e)
            {
                Error = Text(LocalizationKeys.Models.DownloadFailed, "error", e.Message);
            }
            finally
            {
                IsDownloading = false;
            }
        }

        [RelayCommand(CanExecute = nameof(CanUse))]
        private async Task UseAsync()
        {
            Error = null;
            try
            {
                // Only one model at a time: they take a lot of memory
                if (settings.WritingModelId is { Length: > 0 } previous && previous != Model.Id)
                {
                    await writingTools.UnloadAsync(previous);
                }

                // Loaded now, so any GPU or NPU support it needs is downloaded while setting up, not on first use
                await writingTools.LoadAsync(Model.Id, new Progress<string>(status => Status = status));
                settings.WritingModelId = Model.Id;
                Model = Model with { IsLoaded = true, ProviderToDownload = null };
                IsInUse = true;
                Chosen?.Invoke(this, EventArgs.Empty);
            }
            catch (ModelCantRunException e)
            {
                Model = Model with { CantRunReason = e.Message, ProviderToDownload = null };
            }
            catch (Exception e)
            {
                Error = e.Message;
            }
            finally
            {
                Status = null;
            }
        }

        [RelayCommand(CanExecute = nameof(CanDelete))]
        private async Task DeleteAsync()
        {
            Error = null;
            try
            {
                await writingTools.RemoveAsync(Model);
                if (IsInUse)
                {
                    settings.WritingModelId = string.Empty;
                    IsInUse = false;
                }

                Model = Model with { IsDownloaded = false, IsLoaded = false };
            }
            catch (Exception e)
            {
                Error = Text(LocalizationKeys.Models.DeleteFailed, "error", e.Message);
            }
        }
    }
}
