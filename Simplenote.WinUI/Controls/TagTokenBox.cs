using CommunityToolkit.WinUI.Automation.Peers;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;

namespace Simplenote.WinUI.Controls
{
    /// <summary>The box holding a note's tags, read out by the name it is given rather than by its field name.</summary>
    public sealed partial class TagTokenBox : TokenizingTextBox
    {
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new TagTokenBoxAutomationPeer(this);
        }
    }

    public sealed class TagTokenBoxAutomationPeer(TagTokenBox owner) : TokenizingTextBoxAutomationPeer(owner)
    {
        // TokenizingTextBox's own peer answers with the control's x:Name before anything else, so a
        // screen reader reads the field name ("TagBox") instead of the name set in the markup. What the
        // markup says comes first here; without one, the base keeps its own fallbacks.
        protected override string GetNameCore()
        {
            string name = AutomationProperties.GetName(owner);
            return string.IsNullOrWhiteSpace(name) ? base.GetNameCore() : name;
        }
    }
}
