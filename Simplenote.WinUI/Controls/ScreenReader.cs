using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Simplenote.WinUI.Controls
{
    public static class ScreenReader
    {
        // An info bar that opens is new in the automation tree, not a change to text already in it, so a
        // live region would have nothing to report and a screen reader stays quiet: the announcement has
        // to be raised by hand. The notification is tied to the element only to reach the UI thread's
        // automation provider; what it says is the bar's own words.
        public static void AnnounceWhenOpened(InfoBar bar)
        {
            bar.RegisterPropertyChangedCallback(InfoBar.IsOpenProperty, (_, _) => AnnounceIfOpen(bar));
            bar.RegisterPropertyChangedCallback(InfoBar.MessageProperty, (_, _) => AnnounceIfOpen(bar));
            bar.RegisterPropertyChangedCallback(InfoBar.TitleProperty, (_, _) => AnnounceIfOpen(bar));
        }

        // The activity groups the announcements that supersede one another: a newer one of the same
        // activity replaces an earlier one still waiting to be read.
        public static void Announce(UIElement element, string message, string activity = "Simplenote.Announcement")
        {
            if (message.Length == 0)
            {
                return;
            }

            AutomationPeer? peer = FrameworkElementAutomationPeer.CreatePeerForElement(element);
            peer?.RaiseNotificationEvent(
                AutomationNotificationKind.Other,
                AutomationNotificationProcessing.ImportantMostRecent,
                message,
                activity);
        }

        private static void AnnounceIfOpen(InfoBar bar)
        {
            if (!bar.IsOpen)
            {
                return;
            }

            string title = bar.Title ?? string.Empty;
            string message = bar.Message ?? string.Empty;
            Announce(bar, title.Length > 0 && message.Length > 0 ? $"{title}. {message}" : title + message, "Simplenote.InfoBar");
        }
    }
}
