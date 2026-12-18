using Microsoft.Extensions.DependencyInjection;
using LocalizationKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Simplenote.Core.Transfer;
using Simplenote.WinUI.Services;
using Simplenote.WinUI.ViewModels;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Simplenote.WinUI.Views
{
    public sealed partial class SettingsPage : Page
    {
        public SettingsPage()
        {
            InitializeComponent();
        }

        private ILocalizer Localizer { get; } = App.Services.GetRequiredService<ILocalizer>();

        public SettingsViewModel ViewModel { get; } = App.Services.GetRequiredService<SettingsViewModel>();

        private NoteTransferService Transfer { get; } = App.Services.GetRequiredService<NoteTransferService>();

        private async void OnImportClick(object _, RoutedEventArgs __)
        {
            FileOpenPicker picker = new() { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(".zip");
            picker.FileTypeFilter.Add(".json");
            picker.FileTypeFilter.Add(".txt");
            picker.FileTypeFilter.Add(".md");
            picker.FileTypeFilter.Add(".enex");

            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Window));
            IReadOnlyList<StorageFile> files = await picker.PickMultipleFilesAsync();
            if (files.Count == 0)
            {
                return;
            }

            ImportBatch batch = await NoteTransferService.ReadAsync([.. files.Select(file => file.Path)]);
            string problems = batch.Problems.Count == 0 ? string.Empty
                : Localizer.Format(
                    LocalizationKeys.Settings.Import.Problems,
                    new Dictionary<string, object?> { ["problems"] = string.Join("\n", batch.Problems) });
            if (batch.Notes.Count == 0)
            {
                _ = await ShowDialogAsync(
                    Localizer[LocalizationKeys.Settings.Import.NothingTitle],
                    problems.Length > 0 ? problems : Localizer[LocalizationKeys.Settings.Import.NothingMessage],
                    null,
                    Localizer[LocalizationKeys.Common.Ok]);
                return;
            }

            CheckBox markdown = new()
            {
                Content = Localizer[LocalizationKeys.Settings.Import.MarkdownForAll],
                IsChecked = files.All(file => file.FileType.Equals(".md", StringComparison.OrdinalIgnoreCase)),
            };
            StackPanel content = new() { Spacing = 12 };
            if (problems.Length > 0)
            {
                content.Children.Add(new TextBlock { Text = problems, TextWrapping = TextWrapping.Wrap });
            }
            content.Children.Add(markdown);

            ContentDialog dialog = new()
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = Localizer.Plural(LocalizationKeys.Settings.Import.Title, batch.Notes.Count),
                Content = content,
                PrimaryButtonText = Localizer[LocalizationKeys.Settings.Import.Confirm],
                CloseButtonText = Localizer[LocalizationKeys.Common.Cancel],
                DefaultButton = ContentDialogButton.Primary,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            Transfer.Import(batch.Notes, markdown.IsChecked == true);
            ImportCard.Description = Localizer.Plural(LocalizationKeys.Settings.Import.Done, batch.Notes.Count);
        }

        private async void OnExportClick(object _, RoutedEventArgs __)
        {
            FileSavePicker picker = new()
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = "notes",
            };
            picker.FileTypeChoices.Add(Localizer[LocalizationKeys.Settings.Export.ZipChoice], [".zip"]);

            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Window));
            if (await picker.PickSaveFileAsync() is not { } file)
            {
                return;
            }

            try
            {
                await Transfer.ExportAsync(file.Path);
                ExportCard.Description = Localizer.Format(
                    LocalizationKeys.Settings.Export.Done,
                    new Dictionary<string, object?> { ["path"] = file.Path });
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _ = await ShowDialogAsync(
                    Localizer[LocalizationKeys.Settings.Export.FailedTitle],
                    exception.Message,
                    null,
                    Localizer[LocalizationKeys.Common.Ok]);
            }
        }

        private async void OnLogOutClick(object _, RoutedEventArgs __)
        {
            if (await ShowDialogAsync(
                Localizer[LocalizationKeys.Settings.LogOut.Title],
                Localizer[LocalizationKeys.Settings.LogOut.Message],
                Localizer[LocalizationKeys.Settings.LogOut.Confirm],
                Localizer[LocalizationKeys.Common.Cancel]))
            {
                await ViewModel.LogOutCommand.ExecuteAsync(null);
            }
        }

        private async void OnShowShortcutsClick(object _, RoutedEventArgs __)
        {
            await ShortcutsDialog.ShowAsync(XamlRoot, ActualTheme);
        }

        private void OnSourceCodeClick(object _, RoutedEventArgs __)
        {
            _ = Windows.System.Launcher.LaunchUriAsync(new Uri(AppInfo.SourceUrl));
        }

        private void OnReportProblemClick(object _, RoutedEventArgs __)
        {
            _ = Windows.System.Launcher.LaunchUriAsync(new Uri(AppInfo.IssuesUrl));
        }

        // The notices ship with the app (THIRD-PARTY-NOTICES.txt at the repository's root), as their licenses ask.
        private async void OnLicensesClick(object _, RoutedEventArgs __)
        {
            StorageFile file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///ThirdPartyNotices.txt"));
            ContentDialog dialog = new()
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = Localizer[LocalizationKeys.Settings.Licenses.Title],
                Content = new ScrollViewer
                {
                    Content = new TextBlock
                    {
                        Text = await FileIO.ReadTextAsync(file),
                        FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
                        FontSize = 12,
                        IsTextSelectionEnabled = true,
                    },
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    MaxHeight = 480,
                },
                CloseButtonText = Localizer[LocalizationKeys.Common.Close],
                DefaultButton = ContentDialogButton.Close,
            };
            _ = await dialog.ShowAsync();
        }

        private async void OnManageModelsClick(object _, RoutedEventArgs __)
        {
            await ModelsManagerDialogContent.ShowAsync(XamlRoot, ActualTheme);
        }

        private async void OnDeleteAccountClick(object _, RoutedEventArgs __)
        {
            if (!await ShowDialogAsync(
                Localizer[LocalizationKeys.Settings.DeleteAccount.Title],
                Localizer.Format(
                    LocalizationKeys.Settings.DeleteAccount.Message,
                    new Dictionary<string, object?> { ["email"] = ViewModel.Email }),
                Localizer[LocalizationKeys.Settings.DeleteAccount.Confirm],
                Localizer[LocalizationKeys.Common.Cancel]))
            {
                return;
            }

            bool sent = await ViewModel.RequestAccountDeletionAsync();
            await ShowDialogAsync(
                Localizer[sent
                    ? LocalizationKeys.Settings.DeleteAccount.SentTitle
                    : LocalizationKeys.Settings.DeleteAccount.FailedTitle],
                sent
                    ? Localizer.Format(
                        LocalizationKeys.Settings.DeleteAccount.SentMessage,
                        new Dictionary<string, object?> { ["email"] = ViewModel.Email })
                    : Localizer[LocalizationKeys.Settings.DeleteAccount.FailedMessage],
                null,
                Localizer[LocalizationKeys.Common.Ok]);
        }

        private async Task<bool> ShowDialogAsync(string title, string message, string? primaryButtonText, string closeButtonText)
        {
            ContentDialog dialog = new()
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = title,
                Content = message,
                PrimaryButtonText = primaryButtonText ?? string.Empty,
                CloseButtonText = closeButtonText,
                DefaultButton = ContentDialogButton.Close,
            };

            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
    }
}
