using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Simplenote.WinUI.Services;
using Simplenote.WinUI.Widgets;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.Activation;

namespace Simplenote.WinUI
{
    public static partial class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();

            if (args.Contains(WidgetServer.Argument))
            {
                WidgetServer.Run();
                return 0;
            }

            if (ReceiveShare() || RedirectToRunningInstance())
            {
                return 0;
            }

            Application.Start(callbackParams =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                _ = new App();
            });
            return 0;
        }

        // Returns true when this process was started to receive what another app shares. It's saved here, and the app is
        // then opened on it as any other copy of it would be.
        private static bool ReceiveShare()
        {
            AppActivationArguments args = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (args.Kind != ExtendedActivationKind.ShareTarget || args.Data is not IShareTargetActivatedEventArgs share)
            {
                return false;
            }

            WaitFor(async () =>
            {
                await ShareInbox.ReceiveAsync(share.ShareOperation);
                DeepLinkService.Launch("shared");
            });
            return true;
        }

        // Returns true when another copy is running and has been handed this activation (e.g. a clicked link).
        private static bool RedirectToRunningInstance()
        {
            AppInstance main = AppInstance.FindOrRegisterForKey("main");
            if (main.IsCurrent)
            {
                return false;
            }

            AppActivationArguments args = AppInstance.GetCurrent().GetActivatedEventArgs();

            WaitFor(() => main.RedirectActivationToAsync(args).AsTask());

            // This process was just started by the user, so it may hand the foreground to the running copy.
            _ = SetForegroundWindow(Process.GetProcessById((int)main.ProcessId).MainWindowHandle);
            return true;
        }

        // A plain blocking wait could deadlock this STA thread, so wait while letting COM calls through.
        private static void WaitFor(Func<Task> action)
        {
            using ManualResetEvent done = new(false);
            Task task = Task.Run(async () =>
            {
                try
                {
                    await action();
                }
                finally
                {
                    _ = done.Set();
                }
            });
            _ = CoWaitForMultipleObjects(0, uint.MaxValue, 1, [done.SafeWaitHandle.DangerousGetHandle()], out _);
            task.GetAwaiter().GetResult();
        }

        [LibraryImport("ole32.dll")]
        private static partial int CoWaitForMultipleObjects(uint dwFlags, uint dwMilliseconds, uint nHandles, IntPtr[] pHandles, out uint dwIndex);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetForegroundWindow(IntPtr hWnd);
    }
}
