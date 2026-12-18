// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.WinUI.Controls.TextElements;
using Markdig.Syntax.Inlines;

namespace CommunityToolkit.WinUI.Controls.Renderers.ObjectRenderers.Inlines;

internal class LiteralInlineRenderer : UWPObjectRenderer<LiteralInline>
{
    protected override void Write(WinUIRenderer renderer, LiteralInline obj)
    {
        if (renderer == null) throw new ArgumentNullException(nameof(renderer));
        if (obj == null) throw new ArgumentNullException(nameof(obj));

        if (obj.Content.IsEmpty)
            return;

        if (renderer.MarkdownTextBlock.SearchMatches is not { } find)
        {
            renderer.WriteText(ref obj.Content);
            return;
        }

        // Each match is a run of its own, highlighted once it has been laid out (see MarkdownTextBlock).
        string text = obj.Content.ToString();
        int position = 0;
        foreach ((int start, int length) in find(text))
        {
            if (start > position)
            {
                renderer.WriteText(text, position, start - position);
            }

            var match = new MyInlineText(text.Substring(start, length));
            renderer.SearchRuns.Add((Run)match.TextElement);
            renderer.WriteInline(match);
            position = start + length;
        }

        if (position < text.Length)
        {
            renderer.WriteText(text, position, text.Length - position);
        }
    }
}
