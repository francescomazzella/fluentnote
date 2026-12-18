// Licensed under the MIT license

namespace CommunityToolkit.WinUI.Controls;

/// <summary>
/// The text of a <see cref="RichTextBlock"/>'s selection, taking the text drawn inside embedded
/// elements with it.
/// </summary>
/// <remarks>
/// A RichTextBlock's own SelectedText, and the Ctrl+C it handles, cover its text flow only. Anything
/// in an InlineUIContainer is a UI element rather than text: the flow counts it as a position holding
/// no characters, so sub- and superscript, footnote numbers, inline code and tables come out of a copy
/// as nothing at all. Offsets here are TextPointer offsets, which count element edges as well as
/// characters, so they are read off the elements themselves rather than counted.
/// </remarks>
internal static class SelectedText
{
    public static string Of(RichTextBlock text)
    {
        if (text.SelectionStart is not { } from || text.SelectionEnd is not { } to)
        {
            return string.Empty;
        }

        int start = Math.Min(from.Offset, to.Offset);
        int end = Math.Max(from.Offset, to.Offset);
        if (end <= start)
        {
            return string.Empty;
        }

        StringBuilder all = new();
        StringBuilder paragraph = new();
        foreach (Block block in text.Blocks)
        {
            if (block is not Paragraph lines)
            {
                continue;
            }

            _ = paragraph.Clear();
            AppendSelected(paragraph, lines.Inlines, start, end);
            if (paragraph.Length == 0)
            {
                continue;
            }

            if (all.Length > 0)
            {
                _ = all.Append("\r\n");
            }

            _ = all.Append(paragraph);
        }

        return all.ToString();
    }

    private static void AppendSelected(StringBuilder builder, IEnumerable<Inline> inlines, int start, int end)
    {
        foreach (Inline inline in inlines)
        {
            switch (inline)
            {
                case Run run:
                    int at = run.ContentStart.Offset;
                    int first = Math.Clamp(start - at, 0, run.Text.Length);
                    int last = Math.Clamp(end - at, 0, run.Text.Length);
                    if (last > first)
                    {
                        _ = builder.Append(run.Text, first, last - first);
                    }

                    break;
                case LineBreak when IsSelected(inline, start, end):
                    _ = builder.Append("\r\n");
                    break;
                case InlineUIContainer container when IsSelected(inline, start, end):
                    AppendElement(builder, container.Child);
                    break;
                // Hyperlink, Bold, Italic and the spans the renderers build are all spans.
                case Span span:
                    AppendSelected(builder, span.Inlines, start, end);
                    break;
                default:
                    break;
            }
        }
    }

    private static bool IsSelected(TextElement element, int start, int end)
    {
        return element.ElementStart.Offset >= start && element.ElementEnd.Offset <= end;
    }

    // An embedded element is in or out whole, so all of its text goes in.
    private static void AppendElement(StringBuilder builder, UIElement? element)
    {
        switch (element)
        {
            case TextBlock text when text.Inlines.Count > 0:
                AppendAll(builder, text.Inlines);
                break;
            case TextBlock text:
                _ = builder.Append(text.Text);
                break;
            case RichTextBlock rich:
                foreach (Block block in rich.Blocks)
                {
                    if (block is Paragraph paragraph)
                    {
                        AppendAll(builder, paragraph.Inlines);
                    }
                }

                break;
            case Border border:
                AppendElement(builder, border.Child);
                break;
            case ContentPresenter presenter:
                AppendElement(builder, presenter.Content as UIElement);
                break;
            case ContentControl control:
                AppendElement(builder, control.Content as UIElement);
                break;
            // A table's cells, each its own element: a tab between them, as a copied table has.
            case Panel panel:
                bool isFirst = true;
                foreach (UIElement child in panel.Children)
                {
                    int before = builder.Length;
                    AppendElement(builder, child);
                    if (builder.Length == before)
                    {
                        continue;
                    }

                    if (!isFirst)
                    {
                        _ = builder.Insert(before, '\t');
                    }

                    isFirst = false;
                }

                break;
            default:
                break;
        }
    }

    private static void AppendAll(StringBuilder builder, IEnumerable<Inline> inlines)
    {
        foreach (Inline inline in inlines)
        {
            switch (inline)
            {
                case Run run:
                    _ = builder.Append(run.Text);
                    break;
                case LineBreak:
                    _ = builder.Append("\r\n");
                    break;
                case InlineUIContainer container:
                    AppendElement(builder, container.Child);
                    break;
                case Span span:
                    AppendAll(builder, span.Inlines);
                    break;
                default:
                    break;
            }
        }
    }
}
