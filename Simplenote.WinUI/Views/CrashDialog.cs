using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Simplenote.Core.Diagnostics;
using Simplenote.WinUI.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Simplenote.WinUI.Views
{
    /// <summary>
    /// After a crash, on the next start: what went wrong, to report on GitHub or copy. Nothing is sent unless the user
    /// does it, so no crash data leaves the PC on its own.
    /// </summary>
    internal static class CrashDialog
    {
        public static async Task ShowIfCrashedAsync(XamlRoot root, ElementTheme theme)
        {
            if (CrashLog.TakeReport() is not { } report)
            {
                return;
            }

            StackPanel content = new() { Spacing = 12 };
            content.Children.Add(new TextBlock
            {
                Text = App.Localizer[LocalizationKeys.Crash.Explanation],
                TextWrapping = TextWrapping.Wrap,
            });
            content.Children.Add(new TextBox
            {
                Text = report,
                IsReadOnly = true,
                IsSpellCheckEnabled = false,
                TextWrapping = TextWrapping.NoWrap,
                AcceptsReturn = true,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 12,
                Height = 220,
                Header = App.Localizer[LocalizationKeys.Crash.Details],
            });

            ContentDialog dialog = new()
            {
                XamlRoot = root,
                RequestedTheme = theme,
                Title = App.Localizer.Format(
                    LocalizationKeys.Crash.Title,
                    new Dictionary<string, object?> { ["app"] = AppInfo.Name }),
                Content = content,
                PrimaryButtonText = App.Localizer[LocalizationKeys.Crash.Report],
                SecondaryButtonText = App.Localizer[LocalizationKeys.Crash.CopyDetails],
                CloseButtonText = App.Localizer[LocalizationKeys.Crash.Close],
                DefaultButton = ContentDialogButton.Primary,
            };

            dialog.SecondaryButtonClick += (_, args) =>
            {
                // Copying keeps the dialog open, to report it as well
                args.Cancel = true;
                DataPackage package = new();
                package.SetText(report);
                Clipboard.SetContent(package);
                dialog.SecondaryButtonText = App.Localizer[LocalizationKeys.Crash.Copied];
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                _ = await Launcher.LaunchUriAsync(CrashReport.IssueUri(report));
            }
        }
    }
}
