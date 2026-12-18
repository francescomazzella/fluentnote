// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.WinUI.Controls.Renderers;
using CommunityToolkit.WinUI.Controls.Renderers.ObjectRenderers;
using CommunityToolkit.WinUI.Controls.Renderers.ObjectRenderers.Extensions;
using CommunityToolkit.WinUI.Controls.Renderers.ObjectRenderers.Inlines;
using CommunityToolkit.WinUI.Controls.TextElements;
using Markdig;
using Markdig.Syntax;
using Windows.ApplicationModel.DataTransfer;

namespace CommunityToolkit.WinUI.Controls;

[TemplatePart(Name = MarkdownContainerName, Type = typeof(Grid))]
public partial class MarkdownTextBlock : Control
{
    private const string MarkdownContainerName = "MarkdownContainer";
    private Grid? _container;
    private MarkdownPipeline _pipeline = null!;
    private MyFlowDocument _document;
    private WinUIRenderer? _renderer;

    public event EventHandler<LinkClickedEventArgs>? OnLinkClicked;

    public event EventHandler<int>? TaskListItemToggled;

    // A ticked task keeps the focus (as it had it, with or without the keyboard's focus rectangle) once the note has
    // been rendered again with it ticked.
    private (int Task, FocusState State)? _focusTask;

    internal void RaiseTaskListItemToggled(int sourceIndex, FocusState focus)
    {
        _focusTask = focus == FocusState.Unfocused ? null : (sourceIndex, focus);
        TaskListItemToggled?.Invoke(this, sourceIndex);
    }
    internal bool RaiseLinkClickedEvent(Uri uri)
    {
        if (OnLinkClicked == null)
        {
            return false;
        }
        var args = new LinkClickedEventArgs(uri);
        OnLinkClicked?.Invoke(this, args);
        return args.Handled;
    }

    private static void OnConfigChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarkdownTextBlock self && e.NewValue != null)
        {
            self.ApplyConfig(self.Config);
            self.ApplyText(true);
        }
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarkdownTextBlock self && e.NewValue != null)
        {
            self.ApplyText(true);
        }
    }

    private Func<string, IEnumerable<(int Start, int Length)>>? _searchMatches;

    /// <summary>
    /// Finds the search matches to highlight in a piece of text (each is searched on its own), or null for none.
    /// Setting it renders the text again.
    /// </summary>
    public Func<string, IEnumerable<(int Start, int Length)>>? SearchMatches
    {
        get => _searchMatches;
        set
        {
            _searchMatches = value;
            ApplyText(true);
        }
    }

    /// <summary>The text block the Markdown is rendered into, for flowing it on to RichTextBlockOverflow pages when printing.</summary>
    public RichTextBlock RenderedText => _document.RichTextBlock;

    public MarkdownTextBlock()
    {
        this.DefaultStyleKey = typeof(MarkdownTextBlock);

        // Simplenote: Tab goes to the text and the task boxes in it, not to the control around them
        IsTabStop = false;
        _document = new MyFlowDocument();

        // Simplenote: seen before the RichTextBlock's own Ctrl+C, which leaves out the text drawn
        // inside embedded elements (see SelectedText). PreviewKeyDown on the control around it, so
        // the copy works whatever inside the preview has the focus.
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>The selected text, with the text drawn inside embedded elements (see <see cref="SelectedText"/>).</summary>
    public string GetSelectedText()
    {
        // The flow's own selected text as a floor: whatever the walk makes of the document, a copy
        // never comes out with less in it than the framework would have given.
        string text = SelectedText.Of(_document.RichTextBlock);
        return text.Length > 0 ? text : _document.RichTextBlock.SelectedText;
    }

    /// <summary>Puts the selection on the clipboard, embedded text and all.</summary>
    public void CopySelection()
    {
        if (GetSelectedText() is { Length: > 0 } text)
        {
            DataPackage package = new();
            package.SetText(text);
            Clipboard.SetContent(package);
        }
    }

    private static bool IsKeyDown(Windows.System.VirtualKey key)
    {
        return Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.C
            && IsKeyDown(Windows.System.VirtualKey.Control)
            && !IsKeyDown(Windows.System.VirtualKey.Shift)
            && !IsKeyDown(Windows.System.VirtualKey.Menu)
            && GetSelectedText().Length > 0)
        {
            CopySelection();
            e.Handled = true;
        }
    }

    // Emphasis extras, list extras and footnotes can change after the control is shown (e.g. from a setting):
    // rebuild the pipeline and render again.
    private static void OnPipelineOptionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MarkdownTextBlock self && self._container != null)
        {
            self._pipeline = self.BuildPipeline();
            if (self._renderer != null)
            {
                self._pipeline.Setup(self._renderer);
            }

            self.ApplyText(true);
        }
    }

    private MarkdownPipeline BuildPipeline()
    {
        // Simplenote: precise locations, or inlines such as task boxes all say they start at 0 and can't be ticked
        var pipelineBuilder = new MarkdownPipelineBuilder().UsePreciseSourceLocation();

        // NOTE: Order matters here
        if (UseEmphasisExtras) pipelineBuilder = pipelineBuilder.UseEmphasisExtras(EmphasisExtras);
        if (UsePipeTables) pipelineBuilder = pipelineBuilder.UsePipeTables();
        if (UseListExtras) pipelineBuilder = pipelineBuilder.UseListExtras();
        if (UseTaskLists) pipelineBuilder = pipelineBuilder.UseTaskLists();
        if (UseAutoLinks) pipelineBuilder = pipelineBuilder.UseAutoLinks();
        if (UseFootnotes) pipelineBuilder = pipelineBuilder.UseFootnotes();
        if (UseSoftlineBreakAsHardlineBreak) pipelineBuilder = pipelineBuilder.UseSoftlineBreakAsHardlineBreak();
        if (DisableHtml) pipelineBuilder = pipelineBuilder.DisableHtml();

        return pipelineBuilder.Build();
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _pipeline = BuildPipeline();

        _container = (Grid)GetTemplateChild(MarkdownContainerName);
        _container.Children.Clear();
        _container.Children.Add(_document.RichTextBlock);
        Build();
    }

    private void ApplyConfig(MarkdownConfig config)
    {
        if (_renderer != null)
        {
            _renderer.Config = config;
        }
    }

    private void ApplyText(bool rerender)
    {
        if (_renderer != null)
        {
            if (rerender)
            {
                _renderer.ReloadDocument();
            }

            if (!string.IsNullOrEmpty(Text))
            {
                var parsedMarkdown = Markdown.Parse(Text, _pipeline);
                this.MarkdownDocument = parsedMarkdown;
                _renderer.Render(parsedMarkdown);
                ApplyMarkedHighlights();
                if (_focusTask is { } focus && _renderer.TaskBoxes.TryGetValue(focus.Task, out Button? box))
                {
                    _focusTask = null;
                    DispatcherQueue.TryEnqueue(() => box.Focus(focus.State));
                }
            }
        }
    }

    private void Build()
    {
        if (Config != null)
        {
            if (_renderer == null)
            {
                _renderer = new WinUIRenderer(_document, Config, this);

                // Default block renderers
                _renderer.ObjectRenderers.Add(new CodeBlockRenderer());
                _renderer.ObjectRenderers.Add(new ListRenderer());
                _renderer.ObjectRenderers.Add(new ListItemRenderer());
                _renderer.ObjectRenderers.Add(new HeadingRenderer());
                _renderer.ObjectRenderers.Add(new ParagraphRenderer());
                _renderer.ObjectRenderers.Add(new QuoteBlockRenderer());
                _renderer.ObjectRenderers.Add(new ThematicBreakRenderer());
                if (!DisableHtml) _renderer.ObjectRenderers.Add(new HtmlBlockRenderer());

                // Default inline renderers
                if (UseAutoLinks) _renderer.ObjectRenderers.Add(new AutoLinkInlineRenderer());
                _renderer.ObjectRenderers.Add(new CodeInlineRenderer());
                _renderer.ObjectRenderers.Add(new DelimiterInlineRenderer());
                _renderer.ObjectRenderers.Add(new EmphasisInlineRenderer());
                if (!DisableHtml) _renderer.ObjectRenderers.Add(new HtmlEntityInlineRenderer());
                _renderer.ObjectRenderers.Add(new LineBreakInlineRenderer());
                if (!DisableLinks) _renderer.ObjectRenderers.Add(new LinkInlineRenderer());
                _renderer.ObjectRenderers.Add(new LiteralInlineRenderer());
                if (!DisableLinks) _renderer.ObjectRenderers.Add(new ContainerInlineRenderer());

                // Extension renderers
                if (UsePipeTables) _renderer.ObjectRenderers.Add(new TableRenderer());
                if (UseTaskLists) _renderer.ObjectRenderers.Add(new TaskListRenderer());
                // Always registered: footnotes can be turned on later, and without them these never get anything to render.
                _renderer.ObjectRenderers.Add(new FootnoteGroupRenderer());
                _renderer.ObjectRenderers.Add(new FootnoteLinkRenderer());
                if (!DisableHtml) _renderer.ObjectRenderers.Add(new HtmlInlineRenderer());
            }
            _pipeline.Setup(_renderer);
            ApplyText(false);
        }
    }

    internal void ScrollToFootnote(Markdig.Extensions.Footnotes.Footnote footnote)
    {
        if (_renderer != null && _renderer.FootnoteDefinitions.TryGetValue(footnote, out Microsoft.UI.Xaml.Documents.Block? definition))
        {
            BringIntoView(definition.ContentStart, verticalAlignmentRatio: 0);
        }
    }

    internal void ScrollToFootnoteReference(Markdig.Extensions.Footnotes.Footnote footnote, int index)
    {
        if (_renderer != null && _renderer.FootnoteReferences.TryGetValue((footnote, index), out Hyperlink? reference))
        {
            BringIntoView(reference.ContentStart, verticalAlignmentRatio: 0.5);
        }
    }

    /// <summary>
    /// Where in the Markdown the block at <paramref name="y"/> (in this control's coordinates) comes from, or the
    /// last block above it.
    /// </summary>
    public int? SourcePositionAt(double y)
    {
        BlockCollection blocks = _document.RichTextBlock.Blocks;
        if (_renderer is null || blocks.Count == 0)
        {
            return null;
        }

        GeneralTransform toThis = _document.RichTextBlock.TransformToVisual(this);
        int? source = _renderer.SourceOfBlock(0);
        for (int i = 1; i < blocks.Count; i++)
        {
            double top = toThis.TransformPoint(new Point(0, blocks[i].ContentStart.GetCharacterRect(LogicalDirection.Forward).Top)).Y;
            // A little leeway, as the scroll offset and the layout may differ by a fraction.
            if (top > y + 2)
            {
                break;
            }

            source = _renderer.SourceOfBlock(i) ?? source;
        }

        return source;
    }

    /// <summary>
    /// The top (in this control's coordinates) of the last block that starts at or before <paramref name="position"/>
    /// in the Markdown.
    /// </summary>
    public double? TopOfSourcePosition(int position)
    {
        BlockCollection blocks = _document.RichTextBlock.Blocks;
        if (_renderer is null || blocks.Count == 0)
        {
            return null;
        }

        int found = 0;
        for (int i = 1; i < blocks.Count; i++)
        {
            if (_renderer.SourceOfBlock(i) is { } source && source > position)
            {
                break;
            }

            found = i;
        }

        double top = blocks[found].ContentStart.GetCharacterRect(LogicalDirection.Forward).Top;
        return _document.RichTextBlock.TransformToVisual(this).TransformPoint(new Point(0, top)).Y;
    }

    // Asks whatever scrolls this control (the app's ScrollViewer) to show the given text position.
    private static void BringIntoView(TextPointer position, double verticalAlignmentRatio)
    {
        if (position.VisualParent is { } host)
        {
            host.StartBringIntoView(new BringIntoViewOptions
            {
                TargetRect = position.GetCharacterRect(LogicalDirection.Forward),
                VerticalAlignmentRatio = verticalAlignmentRatio,
                AnimationDesired = true,
            });
        }
    }

    // ==marked== text and search matches are drawn with TextHighlighter, which needs the text block each span ended
    // up in. A span only knows that after layout, so the highlights are added on the first layout pass after rendering.
    private void ApplyMarkedHighlights()
    {
        _document.RichTextBlock.LayoutUpdated -= OnLayoutUpdatedForHighlights;
        if (_renderer != null && (_renderer.MarkedSpans.Count > 0 || _renderer.SearchRuns.Count > 0))
        {
            _document.RichTextBlock.LayoutUpdated += OnLayoutUpdatedForHighlights;
        }
    }

    /// <summary>Highlights ==marked== text and search matches again, after the text has been laid out anew (over pages, say).</summary>
    public void RefreshHighlights()
    {
        _document.RichTextBlock.TextHighlighters.Clear();
        OnLayoutUpdatedForHighlights(null, EventArgs.Empty);
    }

    private void OnLayoutUpdatedForHighlights(object? sender, object e)
    {
        _document.RichTextBlock.LayoutUpdated -= OnLayoutUpdatedForHighlights;
        if (_renderer == null)
        {
            return;
        }

        var highlights = _renderer.MarkedSpans.Select(span => ((Inline)span, Config.Themes.MarkBackground))
            .Concat(_renderer.SearchRuns.Select(run => ((Inline)run, Config.Themes.SearchBackground)));
        // Text that overflowed on to another page (when printing) is still the RichTextBlock's, and highlighted by it
        foreach (var group in highlights.GroupBy(highlight => highlight.Item1.ContentStart.VisualParent is RichTextBlockOverflow ? _document.RichTextBlock : highlight.Item1.ContentStart.VisualParent))
        {
            (IList<TextHighlighter>? highlighters, IEnumerable<Inline> inlines) = group.Key switch
            {
                RichTextBlock richTextBlock => (richTextBlock.TextHighlighters, richTextBlock.Blocks.OfType<Paragraph>().SelectMany(paragraph => paragraph.Inlines)),
                TextBlock textBlock => (textBlock.TextHighlighters, textBlock.Inlines),
                _ => (null, Enumerable.Empty<Inline>()),
            };
            if (highlighters == null)
            {
                continue;
            }

            HashSet<Inline> targets = group.Select(highlight => highlight.Item1).ToHashSet();
            if (group.Key is RichTextBlock host)
            {
                SeparateEmbeddedElements(host, targets);
            }

            var ranges = new Dictionary<Inline, TextRange>();
            int position = 0;
            MeasureTextRanges(inlines, targets, ranges, ref position);

            // Marked text first, so a search match inside it is drawn over it
            foreach (var kind in group.GroupBy(highlight => highlight.Item2))
            {
                var highlighter = new TextHighlighter { Background = kind.Key };
                foreach ((Inline inline, _) in kind)
                {
                    if (ranges.TryGetValue(inline, out TextRange range))
                    {
                        highlighter.Ranges.Add(range);
                    }
                }

                highlighters.Add(highlighter);
            }
        }
    }

    // A paragraph that starts with an embedded element (a table) shares its position with the end of the paragraph
    // before it, so a highlight ending that paragraph would cover the table too. A zero-width space keeps them apart.
    private static void SeparateEmbeddedElements(RichTextBlock richTextBlock, ISet<Inline> targets)
    {
        Paragraph? previous = null;
        foreach (Paragraph paragraph in richTextBlock.Blocks.OfType<Paragraph>())
        {
            if (previous != null && paragraph.Inlines.FirstOrDefault() is InlineUIContainer && EndsWithTarget(previous.Inlines, targets))
            {
                paragraph.Inlines.Insert(0, new Run { Text = "\u200B" });
            }

            previous = paragraph;
        }
    }

    private static bool EndsWithTarget(IList<Inline> inlines, ISet<Inline> targets)
    {
        Inline? last = inlines.LastOrDefault();
        return last != null && (targets.Contains(last) || (last is Span span && EndsWithTarget(span.Inlines, targets)));
    }

    // TextHighlighter positions count characters, not TextPointer.Offset units (which also count element edges).
    // Measured: runs count their text and a line break counts one; paragraph boundaries and embedded elements
    // (tables, inline code, sub/superscript) count nothing.
    private static void MeasureTextRanges(IEnumerable<Inline> inlines, ISet<Inline> targets, Dictionary<Inline, TextRange> ranges, ref int position)
    {
        foreach (Inline inline in inlines)
        {
            int start = position;
            switch (inline)
            {
                case Run run:
                    position += run.Text.Length;
                    break;
                case LineBreak:
                    position += 1;
                    break;
                case Span span:
                    MeasureTextRanges(span.Inlines, targets, ranges, ref position);
                    break;
            }

            if (targets.Contains(inline))
            {
                ranges[inline] = new TextRange { StartIndex = start, Length = position - start };
            }
        }
    }
}
