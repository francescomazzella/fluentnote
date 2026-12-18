// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.WinUI.Controls.Renderers;
using Markdig.Syntax.Inlines;
using Windows.UI.Text;
#if !WINAPPSDK
using FontWeight = Windows.UI.Text.FontWeight;
using FontWeights = Windows.UI.Text.FontWeights;
#else
using FontWeight = Windows.UI.Text.FontWeight;
using FontWeights = Microsoft.UI.Text.FontWeights;
#endif

namespace CommunityToolkit.WinUI.Controls.TextElements;

internal class MyEmphasisInline : IAddChild
{
    private Span _span;
    private EmphasisInline _markdownObject;

    // Set for sub- and superscript, which are hosted outside the text flow (see ShiftedText).
    private InlineUIContainer? _shifted;

    public TextElement TextElement
    {
        get => _shifted ?? (TextElement)_span;
    }

    public MyEmphasisInline(EmphasisInline emphasisInline)
    {
        _span = new Span();
        _markdownObject = emphasisInline;
    }

    public void AddChild(IAddChild child)
    {
        // Keep every kind of inline (links, inline code, line breaks, footnote references), not only plain text.
        // Nested formatting needs no copying up: an inner span inherits from this one.
        if (child.TextElement is not Microsoft.UI.Xaml.Documents.Inline inline)
        {
            return;
        }

        // Sub- and superscript live in a TextBlock, which can't host another embedded element.
        if (_shifted != null && inline is InlineUIContainer)
        {
            return;
        }

        _span.Inlines.Add(inline);
    }

    public void SetBold(FontWeight? fontWeight = null)
    {
        _span.FontWeight = fontWeight ?? FontWeights.Bold;
    }

    public void SetItalic()
    {
        _span.FontStyle = FontStyle.Italic;
    }

    public void SetStrikeThrough()
    {
        #if WINUI3
        _span.TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough;
        #elif WINUI2
        _span.TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough;
        #endif
    }

    public void SetSubscript(WinUIRenderer renderer)
    {
        _shifted = ShiftedText.Create(renderer, _span, ShiftedText.Subscript);
    }

    public void SetSuperscript(WinUIRenderer renderer)
    {
        _shifted = ShiftedText.Create(renderer, _span, ShiftedText.Superscript);
    }

    public void SetUnderline()
    {
        _span.TextDecorations = Windows.UI.Text.TextDecorations.Underline;
    }
}
