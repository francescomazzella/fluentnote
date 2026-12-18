// Licensed under the MIT license

using System.Globalization;
using CommunityToolkit.WinUI.Controls.TextElements;
using Markdig.Extensions.Footnotes;

namespace CommunityToolkit.WinUI.Controls.Renderers.ObjectRenderers.Extensions;

/// <summary>
/// A [^1] reference, shown as a superscript number that scrolls to the definition,
/// and the ↩ back links Markdig adds to each definition, which scroll back to their reference.
/// </summary>
internal class FootnoteLinkRenderer : UWPObjectRenderer<FootnoteLink>
{
    protected override void Write(WinUIRenderer renderer, FootnoteLink link)
    {
        var hyperlink = new Hyperlink
        {
            Foreground = renderer.Config.Themes.LinkForeground,
            UnderlineStyle = UnderlineStyle.None,
        };

        if (link.IsBackLink)
        {
            hyperlink.Inlines.Add(new Run { Text = "↩" });
            hyperlink.Click += (_, _) => renderer.MarkdownTextBlock.ScrollToFootnoteReference(link.Footnote, link.Index);
            renderer.WriteText(" ");
            renderer.WriteInline(new MyRenderedInline(hyperlink));
        }
        else
        {
            hyperlink.Inlines.Add(new Run { Text = link.Footnote.Order.ToString(CultureInfo.InvariantCulture) });
            hyperlink.Click += (_, _) => renderer.MarkdownTextBlock.ScrollToFootnote(link.Footnote);
            renderer.FootnoteReferences[(link.Footnote, link.Index)] = hyperlink;
            renderer.WriteInline(new MyRenderedInline(ShiftedText.Create(renderer, hyperlink, ShiftedText.Superscript)));
        }
    }
}

/// <summary>The definitions, which Markdig collects at the end: a rule, then a numbered entry each.</summary>
internal class FootnoteGroupRenderer : UWPObjectRenderer<FootnoteGroup>
{
    protected override void Write(WinUIRenderer renderer, FootnoteGroup group)
    {
        BlockCollection blocks = renderer.FlowDocument.RichTextBlock.Blocks;
        renderer.WriteBlock(new MyThematicBreak(null!, renderer.Config.Themes));
        foreach (Footnote footnote in group.OfType<Footnote>().OrderBy(footnote => footnote.Order))
        {
            int first = blocks.Count;
            renderer.PushListBullet($"{footnote.Order}. ");
            renderer.WriteChildren(footnote);
            renderer.PopListBullet();

            if (blocks.Count > first)
            {
                renderer.FootnoteDefinitions[footnote] = blocks[first];
            }
        }
    }
}
