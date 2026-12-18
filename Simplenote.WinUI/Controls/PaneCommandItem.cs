using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Simplenote.WinUI.Controls
{
    /// <summary>A pane item that is invoked rather than selected.</summary>
    public sealed partial class PaneCommandItem : NavigationViewItem
    {
        public event TypedEventHandler<PaneCommandItem, object?>? Invoked;

        internal void RaiseInvoked()
        {
            Invoked?.Invoke(this, null);
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new PaneCommandItemAutomationPeer(this);
        }
    }

    public sealed class PaneCommandItemAutomationPeer(PaneCommandItem owner)
        : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        // Not NavigationViewItemAutomationPeer: these items sit in PaneCustomContent, outside the
        // NavigationView's own item collections, so that peer's selection support has no set to place
        // them in and fails with E_BOUNDS. They are invoked, never selected, and a plain element peer
        // offers nothing they can't honour.
        protected override object GetPatternCore(PatternInterface patternInterface)
        {
            if (patternInterface == PatternInterface.Invoke)
            {
                return this;
            }

            return base.GetPatternCore(patternInterface);
        }

        protected override AutomationControlType GetAutomationControlTypeCore()
        {
            return AutomationControlType.Button;
        }

        protected override string GetClassNameCore()
        {
            return nameof(PaneCommandItem);
        }

        // UI Automation calls in on its own thread, and everything the invoke goes on to do touches XAML.
        public void Invoke()
        {
            owner.DispatcherQueue.TryEnqueue(owner.RaiseInvoked);
        }
    }
}
