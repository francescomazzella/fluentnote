// Licensed under the MIT license

using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace CommunityToolkit.WinUI.Controls.TextElements;

/// <summary>
/// The box in front of a task in the preview: a button, so Tab reaches it and Space or Enter ticks it,
/// and a check box to UI Automation, so a screen reader reads it as one and says whether it is ticked
/// instead of reading a state spelt out in its name.
/// </summary>
internal sealed partial class TaskCheckBox : Button
{
    public bool IsDone { get; init; }

    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new TaskCheckBoxAutomationPeer(this);
    }
}

internal sealed class TaskCheckBoxAutomationPeer(TaskCheckBox owner) : ButtonAutomationPeer(owner), IToggleProvider
{
    public ToggleState ToggleState => owner.IsDone ? ToggleState.On : ToggleState.Off;

    protected override AutomationControlType GetAutomationControlTypeCore()
    {
        return AutomationControlType.CheckBox;
    }

    protected override string GetClassNameCore()
    {
        return nameof(CheckBox);
    }

    protected override object GetPatternCore(PatternInterface patternInterface)
    {
        if (patternInterface == PatternInterface.Toggle)
        {
            return this;
        }

        return base.GetPatternCore(patternInterface);
    }

    // UI Automation calls in on its own thread, and ticking the box edits the note and renders it again.
    public void Toggle()
    {
        _ = owner.DispatcherQueue.TryEnqueue(Invoke);
    }
}
