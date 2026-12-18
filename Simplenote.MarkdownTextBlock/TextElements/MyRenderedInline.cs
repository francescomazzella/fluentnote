// Licensed under the MIT license

namespace CommunityToolkit.WinUI.Controls.TextElements;

/// <summary>An inline built directly by a renderer (e.g. a footnote link), with no children of its own.</summary>
internal sealed class MyRenderedInline(Inline inline) : IAddChild
{
    public TextElement TextElement => inline;

    public void AddChild(IAddChild child)
    {
    }
}
