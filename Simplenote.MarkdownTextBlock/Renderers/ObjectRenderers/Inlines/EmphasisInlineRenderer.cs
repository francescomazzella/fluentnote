// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Markdig.Syntax.Inlines;
using CommunityToolkit.WinUI.Controls.TextElements;

namespace CommunityToolkit.WinUI.Controls.Renderers.ObjectRenderers.Inlines;

internal class EmphasisInlineRenderer : UWPObjectRenderer<EmphasisInline>
{
    protected override void Write(WinUIRenderer renderer, EmphasisInline obj)
    {
        if (renderer == null) throw new ArgumentNullException(nameof(renderer));
        if (obj == null) throw new ArgumentNullException(nameof(obj));

        MyEmphasisInline? span = null;

        switch (obj.DelimiterChar)
        {
            case '*':
            case '_':
                span = new MyEmphasisInline(obj);
                if (obj.DelimiterCount == 2) { span.SetBold(renderer.Config.Themes.BoldFontWeight); } else { span.SetItalic(); }
                break;
            case '~':
                span = new MyEmphasisInline(obj);
                if (obj.DelimiterCount == 2) { span.SetStrikeThrough(); } else { span.SetSubscript(renderer); }
                break;
            case '^':
                span = new MyEmphasisInline(obj);
                span.SetSuperscript(renderer);
                break;
            case '+' when obj.DelimiterCount == 2:
                span = new MyEmphasisInline(obj);
                span.SetUnderline();
                break;
            case '=' when obj.DelimiterCount == 2:
                span = new MyEmphasisInline(obj);
                renderer.MarkedSpans.Add((Span)span.TextElement);
                break;
        }

        if (span != null)
        {
            renderer.Push(span);
            renderer.WriteChildren(obj);
            renderer.Pop();
        }
        else
        {
            renderer.WriteChildren(obj);
        }
    }
}
