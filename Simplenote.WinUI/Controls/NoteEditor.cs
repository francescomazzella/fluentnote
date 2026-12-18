using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Simplenote.Core.Editing;
using Simplenote.Core.Html;
using Simplenote.Core.Models;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using System.Runtime.InteropServices;

namespace Simplenote.WinUI.Controls
{
    /// <summary>
    /// The note editor: plain text with the first line shown as a larger title and "- [ ]" / "- [x]" shown as
    /// checkboxes that can be clicked (see <see cref="EditorDisplay"/>). Enter continues lists and Tab indents them
    /// (see <see cref="ListEditing"/>).
    /// </summary>
    /// <remarks>
    /// Undo and redo are the editor's own (<see cref="EditHistory"/>): the RichEditBox's records every formatting
    /// change as a step, and a change from another device would be undone like one of the user's. The editor formats
    /// text only together with the edit that needs it, and sets the format of text about to be typed on the caret.
    /// </remarks>
    public sealed partial class NoteEditor : RichEditBox
    {
        public static readonly DependencyProperty IsMarkdownProperty = DependencyProperty.Register(
            nameof(IsMarkdown), typeof(bool), typeof(NoteEditor), new PropertyMetadata(false, (d, _) => ((NoteEditor)d).Restyle()));

        /// <summary>Space above the title, inside the scrolled text, so it scrolls away with it (padding would clip the text).</summary>
        public static readonly DependencyProperty TopSpacingProperty = DependencyProperty.Register(
            nameof(TopSpacing), typeof(double), typeof(NoteEditor), new PropertyMetadata(0.0, (d, _) => ((NoteEditor)d).Restyle()));

        public static readonly DependencyProperty SearchTermsProperty = DependencyProperty.Register(
            nameof(SearchTerms), typeof(object), typeof(NoteEditor), new PropertyMetadata(null, (d, _) => ((NoteEditor)d).QueueHighlights()));

        private const string CheckboxFont = "Segoe Fluent Icons";

        // The note's own text, beside the HTML made from it, so pasting into a note doesn't turn that back into Markdown
        private const string NoteTextFormat = "FluentNote.Text";

        // Sizes relative to the body text. The title also has space under it.
        private static readonly LineStyle _title = new(1.6, 600, SpaceAfter: 0.5);
        private static readonly LineStyle _body = new(1, 400);
        private static readonly LineStyle[] _headings = [new(1.4, 600), new(1.25, 600), new(1.15, 600), new(1.05, 600), new(1.05, 600), new(1.05, 600)];

        private bool _checkboxes = true;
        private string? _bodyFont;
        private ScrollViewer? _content;
        private Canvas? _highlights;
        private bool _isHighlightQueued;

        // Set by typing, pasting and deleting, so that the next change is tidied up (a typed "- [ ]" becomes a
        // checkbox, for example). Undo and Redo don't set it, or undoing that tidy-up would redo it straight away.
        private bool _isUserEdit;

        private readonly EditHistory _history = new();
        private bool _isUndoing;

        public NoteEditor()
        {
            Document.UndoLimit = 0;
            DisabledFormattingAccelerators = DisabledFormattingAccelerators.All;
            ClipboardCopyFormat = RichEditClipboardFormat.PlainText;

            TextChanged += OnTextChanged;
            SelectionChanged += OnSelectionChanged;
            PreviewKeyDown += OnPreviewKeyDown;

            // With link suggestions showing, the first press of Escape never arrives, only its release does.
            PreviewKeyUp += (_, e) => e.Handled = e.Key == VirtualKey.Escape && HandleLinkKey(e.Key);
            CharacterReceived += OnCharacterReceived;
            TextCompositionEnded += (_, _) => _isUserEdit = true;
            Paste += OnPaste;
            CopyingToClipboard += OnCopyingToClipboard;
            CuttingToClipboard += OnCuttingToClipboard;
            AddHandler(PointerPressedEvent, new PointerEventHandler(OnPointerPressed), handledEventsToo: true);
            AddHandler(PointerMovedEvent, new PointerEventHandler(OnPointerMoved), handledEventsToo: true);
            RegisterPropertyChangedCallback(FontSizeProperty, (_, _) => Restyle());
        }

        /// <summary>Raised when the user changes <see cref="NoteText"/>.</summary>
        public event EventHandler? NoteTextChanged;

        /// <summary>The note's Markdown as HTML, copied along with the text of a Markdown note.</summary>
        public Func<string, string>? ToHtml { get; set; }

        /// <summary>The note's text, with lines ending in "\n".</summary>
        public string NoteText { get; private set; } = string.Empty;

        /// <summary>Shows "#" headings bold and larger.</summary>
        public bool IsMarkdown
        {
            get => (bool)GetValue(IsMarkdownProperty);
            set => SetValue(IsMarkdownProperty, value);
        }

        public double TopSpacing
        {
            get => (double)GetValue(TopSpacingProperty);
            set => SetValue(TopSpacingProperty, value);
        }

        public IReadOnlyList<string>? SearchTerms
        {
            get => GetValue(SearchTermsProperty) as IReadOnlyList<string>;
            set => SetValue(SearchTermsProperty, value);
        }

        // Character sizes are in points.
        private double BodySize => FontSize * 0.75;

        /// <summary>
        /// Shows <paramref name="text"/>. With <paramref name="keepCaret"/> (the same note, changed elsewhere) the
        /// caret stays where it was relative to the text around it, and the change is merged into the undo history so
        /// undoing doesn't take it out; otherwise the caret goes to the start and the history is cleared.
        /// </summary>
        public void SetNoteText(string text, bool keepCaret)
        {
            if (text == NoteText && keepCaret)
            {
                return;
            }

            if (keepCaret)
            {
                _history.Rebase(NoteText, text);
            }
            else
            {
                _history.Clear();
            }

            CloseLinks();
            bool checkboxes = EditorDisplay.CanShowCheckboxes(text);
            if (!keepCaret || checkboxes != _checkboxes)
            {
                _checkboxes = checkboxes;
                NoteText = text;
                Reload();
                Document.Selection.SetRange(0, 0);
                return;
            }

            string display = ReadDisplay();
            string updated = EditorDisplay.ToDisplay(text, _checkboxes);
            ITextSelection selection = Document.Selection;
            int start = CaretPosition.Map(display, updated, selection.StartPosition);
            int end = CaretPosition.Map(display, updated, selection.EndPosition);
            ApplyDisplay(updated, start, end, raise: false);
        }

        public void Undo()
        {
            ApplyState(_history.Undo(NoteText));
        }

        public void Redo()
        {
            ApplyState(_history.Redo(NoteText));
        }

        public void ToggleChecklist()
        {
            (string note, int start, int length) = ReadSelection();
            ApplyEdit(note, ListEditing.ToggleChecklist(note, start, length));
        }

        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            _content = GetTemplateChild("ContentElement") as ScrollViewer;

            // Set by the style, so not there yet in the constructor
            if (ContextFlyout is TextCommandBarFlyout menu)
            {
                menu.Opening -= OnContextMenuOpening;
                menu.Opening += OnContextMenuOpening;
            }

            // Search matches are drawn over the text rather than formatted, so they never change the document.
            if (_content is { Parent: Grid grid } content)
            {
                _highlights = new Canvas { IsHitTestVisible = false, Margin = content.Margin };
                Grid.SetRow(_highlights, Grid.GetRow(content));
                Grid.SetColumn(_highlights, Grid.GetColumn(content));
                Grid.SetRowSpan(_highlights, Grid.GetRowSpan(content));
                Grid.SetColumnSpan(_highlights, Grid.GetColumnSpan(content));
                grid.Children.Add(_highlights);
                _highlights.SizeChanged += (sender, _) =>
                {
                    Canvas canvas = (Canvas)sender;
                    canvas.Clip = new RectangleGeometry { Rect = new Rect(0, 0, canvas.ActualWidth, canvas.ActualHeight) };
                    QueueHighlights();
                };
                content.ViewChanged += (_, _) => QueueHighlights();
            }

            // The template is applied when the editor is first shown, and the document then loses its character
            // formats (back to the control's font and size), so they're applied again once that's done.
            DispatcherQueue.TryEnqueue(Restyle);
        }

        /// <summary>
        /// Selects the first match of <see cref="SearchTerms"/> after the selection (or the last one before it), going
        /// round to the other end, and scrolls to it. False if there's none.
        /// </summary>
        public bool SelectMatch(bool forward)
        {
            if (SearchTerms is not { Count: > 0 } terms
                || new SearchQuery(terms, []).FindMatches(ReadDisplay()) is not { Count: > 0 } matches)
            {
                return false;
            }

            ITextSelection selection = Document.Selection;
            (int start, int length) = forward
                ? matches.FirstOrDefault(match => match.Start >= selection.EndPosition, matches[0])
                : matches.LastOrDefault(match => match.Start + match.Length <= selection.StartPosition, matches[^1]);
            _ = Focus(FocusState.Keyboard);
            selection.SetRange(start, start + length);
            selection.ScrollIntoView(PointOptions.None);
            return true;
        }

        /// <summary>The selection, as positions in <see cref="NoteText"/>.</summary>
        public (int Start, int Length) NoteSelection
        {
            get
            {
                (_, int start, int length) = ReadSelection();
                return (start, length);
            }
        }

        /// <summary>Selects part of <see cref="NoteText"/> and scrolls to it, leaving the focus where it is.</summary>
        public void SelectNoteRange(int start, int length)
        {
            string display = ReadDisplay();
            string note = EditorDisplay.ToNote(display, _checkboxes);
            int from = EditorDisplay.ToDisplayIndex(note, start, _checkboxes);
            int to = EditorDisplay.ToDisplayIndex(note, start + length, _checkboxes);
            Document.Selection.SetRange(from, to);
            Document.Selection.ScrollIntoView(PointOptions.None);
        }

        /// <summary>Replaces part of <see cref="NoteText"/>, as one undo step, and selects what replaced it.</summary>
        public void ReplaceNoteRange(int start, int length, string text)
        {
            (string note, _, _) = ReadSelection();
            ApplyEdit(note, new TextEdit(start, length, text, start, text.Length));
        }

        /// <summary>Replaces the whole of <see cref="NoteText"/> as one undo step (only what changed is touched).</summary>
        public void ReplaceNoteText(string text)
        {
            (string note, int start, _) = ReadSelection();
            ApplyEdit(note, new TextEdit(0, note.Length, text, Math.Min(start, text.Length)));
        }

        /// <summary>Scrolls the first match of <see cref="SearchTerms"/> into view, a third of the way down.</summary>
        public void ScrollToFirstMatch()
        {
            if (_content is not { } content || SearchTerms is not { Count: > 0 } terms
                || new SearchQuery(terms, []).FindMatches(ReadDisplay()) is not [var (start, _), ..])
            {
                return;
            }

            Document.GetRange(start, start).GetRect(PointOptions.ClientCoordinates, out Rect match, out _);
            double top = match.Top + content.Padding.Top;
            if (top < content.VerticalOffset || top + match.Height > content.VerticalOffset + content.ViewportHeight)
            {
                content.ChangeView(null, Math.Max(0, top - (content.ViewportHeight / 3)), null, disableAnimation: true);
            }
        }

        /// <summary>The position in <see cref="NoteText"/> of the first character in view.</summary>
        public int TopNotePosition()
        {
            if (_content is not { } content)
            {
                return 0;
            }

            Point top = new(0, Math.Max(0, content.VerticalOffset - content.Padding.Top) + 1);
            int index = Document.GetRangeFromPoint(top, PointOptions.ClientCoordinates).StartPosition;
            string display = ReadDisplay();
            return EditorDisplay.ToNoteIndex(display, Math.Min(index, display.Length), _checkboxes);
        }

        /// <summary>
        /// The line holding <paramref name="position"/> in <see cref="NoteText"/>, across the editor's width, relative
        /// to the editor; at its top or bottom edge when the line is scrolled out of view.
        /// </summary>
        public Rect NoteLineBounds(int position)
        {
            if (_content is not { } content)
            {
                return new Rect(0, 0, ActualWidth, 0);
            }

            int index = EditorDisplay.ToDisplayIndex(NoteText, Math.Clamp(position, 0, NoteText.Length), _checkboxes);
            Document.GetRange(index, index).GetRect(PointOptions.ClientCoordinates, out Rect line, out _);
            Point origin = content.TransformToVisual(this).TransformPoint(new Point(0, 0));
            double top = origin.Y + line.Top + content.Padding.Top - content.VerticalOffset;
            double bottom = origin.Y + content.ViewportHeight - line.Height;
            return new Rect(0, Math.Max(origin.Y, Math.Min(top, bottom)), ActualWidth, line.Height);
        }

        /// <summary>Whether the start of the selection is scrolled into view.</summary>
        public bool IsSelectionInView
        {
            get
            {
                if (_content is not { } content)
                {
                    return true;
                }

                int start = Document.Selection.StartPosition;
                Document.GetRange(start, start).GetRect(PointOptions.ClientCoordinates, out Rect caret, out _);
                double top = caret.Top + content.Padding.Top;
                return top >= content.VerticalOffset && top + caret.Height <= content.VerticalOffset + content.ViewportHeight;
            }
        }

        /// <summary>Selects part of <see cref="NoteText"/> without scrolling to it; clamped, as the text may have changed.</summary>
        public void RestoreSelection(int start, int length)
        {
            int from = Math.Min(start, NoteText.Length);
            int to = Math.Min(start + length, NoteText.Length);
            Document.Selection.SetRange(EditorDisplay.ToDisplayIndex(NoteText, from, _checkboxes), EditorDisplay.ToDisplayIndex(NoteText, to, _checkboxes));
        }

        /// <summary>Scrolls so that the line holding <paramref name="position"/> in <see cref="NoteText"/> is at the top.</summary>
        public void ScrollToNotePosition(int position)
        {
            if (_content is not { } content)
            {
                return;
            }

            int index = EditorDisplay.ToDisplayIndex(NoteText, Math.Clamp(position, 0, NoteText.Length), _checkboxes);
            Document.GetRange(index, index).GetRect(PointOptions.ClientCoordinates, out Rect line, out _);
            content.ChangeView(null, line.Top + content.Padding.Top, null, disableAnimation: true);
        }

        private static bool IsKeyDown(VirtualKey key)
        {
            return InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        }

        // Paragraphs end in "\r" in the display text, so these also apply to the "\n" of the note's text.
        private static int ParagraphStart(string display, int index)
        {
            return index == 0 ? 0 : display.LastIndexOf('\r', index - 1) + 1;
        }

        private static int ParagraphEnd(string display, int index)
        {
            int end = display.IndexOf('\r', index);
            return end < 0 ? display.Length : end;
        }

        // Builds the document from scratch, as when a note is opened.
        private void Reload()
        {
            string display = EditorDisplay.ToDisplay(NoteText, _checkboxes);
            Document.SetText(TextSetOptions.None, display);
            Format(display, 0, display.Length);
            SetCaretFormat();
            QueueHighlights();
        }

        private string ReadDisplay()
        {
            Document.GetText(TextGetOptions.None, out string text);
            return text.EndsWith('\r') ? text[..^1] : text;
        }

        private (string Note, int Start, int Length) ReadSelection()
        {
            string display = ReadDisplay();
            // Select all also takes in the document's final paragraph mark, which isn't part of the text.
            ITextSelection selection = Document.Selection;
            int start = EditorDisplay.ToNoteIndex(display, Math.Min(selection.StartPosition, display.Length), _checkboxes);
            int end = EditorDisplay.ToNoteIndex(display, Math.Min(selection.EndPosition, display.Length), _checkboxes);
            return (EditorDisplay.ToNote(display, _checkboxes), start, end - start);
        }

        // Applies an edit to the note's text as one undo step.
        private void ApplyEdit(string note, TextEdit edit)
        {
            string updated = string.Concat(note.AsSpan(0, edit.Start), edit.Text, note.AsSpan(edit.Start + edit.Length));
            int start = EditorDisplay.ToDisplayIndex(updated, edit.SelectionStart, _checkboxes);
            int end = EditorDisplay.ToDisplayIndex(updated, edit.SelectionStart + edit.SelectionLength, _checkboxes);

            ApplyDisplay(EditorDisplay.ToDisplay(updated, _checkboxes), start, end, raise: true);
        }

        private void ApplyState(EditHistory.EditState? state)
        {
            if (state is not { } target)
            {
                return;
            }

            int start = EditorDisplay.ToDisplayIndex(target.Text, target.SelectionStart, _checkboxes);
            int end = EditorDisplay.ToDisplayIndex(target.Text, target.SelectionStart + target.SelectionLength, _checkboxes);
            _isUndoing = true;
            try
            {
                ApplyDisplay(EditorDisplay.ToDisplay(target.Text, _checkboxes), start, end, raise: true);
            }
            finally
            {
                _isUndoing = false;
            }

            Document.Selection.ScrollIntoView(PointOptions.None);
        }

        // Replaces only the part of the document that differs from display, formats it and selects start to end.
        private void ApplyDisplay(string display, int start, int end, bool raise)
        {
            string current = ReadDisplay();
            (int prefix, int suffix) = CaretPosition.CommonEnds(current, display);
            if (current != display)
            {
                Document.GetRange(prefix, current.Length - suffix).Text = display[prefix..(display.Length - suffix)];
                Format(display, prefix, display.Length - suffix);
            }

            Document.Selection.SetRange(start, end);
            SetCaretFormat();
            UpdateText(display, raise);
        }

        private void UpdateText(string display, bool raise)
        {
            string note = EditorDisplay.ToNote(display, _checkboxes);
            if (note == NoteText)
            {
                return;
            }

            if (raise && !_isUndoing)
            {
                int caret = EditorDisplay.ToNoteIndex(display, Math.Min(Document.Selection.EndPosition, display.Length), _checkboxes);
                _history.Record(NoteText, note, caret);
            }

            NoteText = note;
            QueueHighlights();
            if (raise)
            {
                NoteTextChanged?.Invoke(this, EventArgs.Empty);
                if (!_isUndoing)
                {
                    SuggestLinks();
                }
            }
        }

        // Redraws the search highlights once, after the changes that are about to happen (typing, scrolling).
        private void QueueHighlights()
        {
            if (_isHighlightQueued || _highlights is null)
            {
                return;
            }

            _isHighlightQueued = true;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                _isHighlightQueued = false;
                DrawHighlights();
            });
        }

        // Only the matches in view get a box, positioned from the document's coordinates.
        private void DrawHighlights()
        {
            if (_highlights is not { } canvas || _content is not { } content)
            {
                return;
            }

            canvas.Children.Clear();
            if (SearchTerms is not { Count: > 0 } terms || Visibility != Visibility.Visible)
            {
                return;
            }

            double viewTop = content.VerticalOffset - content.Padding.Top;
            double viewBottom = viewTop + content.ViewportHeight;
            SolidColorBrush fill = new(SearchHighlight.HighlightColor);
            string display = ReadDisplay();
            foreach ((int start, int length) in new SearchQuery(terms, []).FindMatches(display))
            {
                Document.GetRange(start, start + length).GetRect(PointOptions.ClientCoordinates, out Rect match, out _);
                if (match.Bottom < viewTop || match.Top > viewBottom)
                {
                    continue;
                }

                // The last line of a paragraph with space under it (the title) measures with that space.
                double height = match.Height;
                LineStyle style = StyleOf(display, ParagraphStart(display, start));
                int end = ParagraphEnd(display, start);
                Document.GetRange(end, end).GetRect(PointOptions.ClientCoordinates, out Rect paragraphEnd, out _);
                if (style.SpaceAfter > 0 && Math.Abs(paragraphEnd.Bottom - match.Bottom) < 1)
                {
                    height -= FontSize * style.Scale * style.SpaceAfter;
                }

                // And the first line of the title measures with the space above it.
                double top = match.Y;
                if (SpaceBefore(style) > 0 && start < ParagraphEnd(display, 0))
                {
                    Document.GetRange(0, 0).GetRect(PointOptions.ClientCoordinates, out Rect titleStart, out _);
                    if (Math.Abs(titleStart.Top - match.Top) < 1)
                    {
                        top += TopSpacing;
                        height -= TopSpacing;
                    }
                }

                Rectangle box = new() { Width = match.Width, Height = Math.Max(1, height), Fill = fill, RadiusX = 2, RadiusY = 2 };
                Canvas.SetLeft(box, match.X + content.Padding.Left - content.HorizontalOffset);
                Canvas.SetTop(box, top - viewTop);
                canvas.Children.Add(box);
            }
        }

        // The first paragraph is the title; in Markdown notes a paragraph starting with up to three spaces, one to six
        // "#" and a space (or nothing more) is a heading.
        private LineStyle StyleOf(string display, int paragraphStart)
        {
            if (paragraphStart == 0)
            {
                return _title;
            }

            if (!IsMarkdown)
            {
                return _body;
            }

            int i = paragraphStart;
            while (i < display.Length && i - paragraphStart < 3 && display[i] == ' ')
            {
                i++;
            }

            int level = 0;
            while (i + level < display.Length && display[i + level] == '#')
            {
                level++;
            }

            int after = i + level;
            bool heading = level is >= 1 and <= 6 && (after == display.Length || display[after] is ' ' or '\t' or '\r');
            return heading ? _headings[level - 1] : _body;
        }

        // Formats the paragraphs from the one holding start to the one holding end, a run of paragraphs with the same
        // style at a time, then the checkboxes in them in the icon font.
        private void Format(string display, int start, int end)
        {
            _bodyFont ??= Document.GetDefaultCharacterFormat().Name;
            int from = ParagraphStart(display, start);
            int to = ParagraphEnd(display, end);

            int runStart = from;
            LineStyle runStyle = StyleOf(display, from);
            for (int paragraph = from; paragraph <= to;)
            {
                int next = ParagraphEnd(display, paragraph) + 1;
                LineStyle nextStyle = next <= to ? StyleOf(display, next) : runStyle;
                if (next > to || nextStyle != runStyle)
                {
                    SetFormat(Document.GetRange(runStart, Math.Min(next, display.Length + 1)), runStyle);
                    runStart = next;
                    runStyle = nextStyle;
                }

                paragraph = next;
            }

            for (int i = from; i < to; i++)
            {
                if (EditorDisplay.IsCheckbox(display[i]))
                {
                    Document.GetRange(i, i + 1).CharacterFormat.Name = CheckboxFont;
                }
            }
        }

        private void SetFormat(ITextRange range, LineStyle style)
        {
            ITextCharacterFormat format = range.CharacterFormat;
            format.Name = _bodyFont;
            format.Size = (float)(BodySize * style.Scale);
            format.Weight = style.Weight;
            range.ParagraphFormat.SpaceAfter = (float)(BodySize * style.SpaceAfter * style.Scale);
            range.ParagraphFormat.SpaceBefore = SpaceBefore(style);
        }

        // The top spacing, in points, before the title only
        private float SpaceBefore(LineStyle style)
        {
            return style == _title ? (float)(TopSpacing * 0.75) : 0;
        }

        // A range with mixed values reads as undefined, so this is false for it. The font is only checked when
        // asked to, since a checkbox in the range has a font of its own.
        private bool HasFormat(ITextRange range, LineStyle style, bool checkFont)
        {
            ITextCharacterFormat format = range.CharacterFormat;
            return (!checkFont || format.Name == _bodyFont)
                && Math.Abs(format.Size - (BodySize * style.Scale)) < 0.01
                && format.Weight == style.Weight
                && Math.Abs(range.ParagraphFormat.SpaceAfter - (BodySize * style.SpaceAfter * style.Scale)) < 0.01
                && Math.Abs(range.ParagraphFormat.SpaceBefore - SpaceBefore(style)) < 0.01;
        }

        private bool IsFormatted(string display, int index)
        {
            int start = ParagraphStart(display, index);
            int end = ParagraphEnd(display, index);
            return start == end || HasFormat(Document.GetRange(start, end), StyleOf(display, start), checkFont: false);
        }

        // Text typed at the caret takes the format of the text before it, so after a checkbox it would be in the icon
        // font, and on a new first line in the body size. Setting the caret's own format leaves the document as it is.
        private void SetCaretFormat()
        {
            ITextSelection selection = Document.Selection;
            if (selection.Length != 0 || _bodyFont is null)
            {
                return;
            }

            string display = ReadDisplay();
            LineStyle style = StyleOf(display, ParagraphStart(display, Math.Min(selection.StartPosition, display.Length)));
            if (!HasFormat(selection, style, checkFont: true))
            {
                ITextCharacterFormat format = selection.CharacterFormat;
                format.Name = _bodyFont;
                format.Size = (float)(BodySize * style.Scale);
                format.Weight = style.Weight;
            }
        }

        // Reformats everything after a change of text size or of Markdown, keeping the selection.
        private void Restyle()
        {
            ITextSelection selection = Document.Selection;
            (int start, int end) = (selection.StartPosition, selection.EndPosition);
            Reload();
            Document.Selection.SetRange(start, end);
        }

        private void OnSelectionChanged(object sender, RoutedEventArgs e)
        {
            SetCaretFormat();
            if (IsSuggestingLinks)
            {
                SuggestLinks();
            }
        }

        private void OnTextChanged(object sender, RoutedEventArgs e)
        {
            string display = ReadDisplay();
            bool tidy = _isUserEdit;
            _isUserEdit = false;
            if (EditorDisplay.ToNote(display, _checkboxes) == NoteText)
            {
                return;
            }

            if (tidy)
            {
                Tidy(display);
            }
            else
            {
                UpdateText(display, raise: true);
            }
        }

        // After typing, pasting or deleting: shows a typed "- [ ]" as a checkbox and a checkbox that's no longer at
        // the start of a line as text again, and fixes the format of text that moved into or out of the title.
        private void Tidy(string display)
        {
            string tidied = EditorDisplay.ToDisplay(EditorDisplay.ToNote(display, _checkboxes), _checkboxes);
            ITextSelection selection = Document.Selection;
            int start = CaretPosition.Map(display, tidied, selection.StartPosition);
            int end = CaretPosition.Map(display, tidied, selection.EndPosition);
            // Checked on the document as it is, before any checkbox changes: the title, and the paragraph with the caret
            // (which may have become a heading, or stopped being one).
            int caret = Math.Min(selection.StartPosition, display.Length);
            bool titleFormatted = IsFormatted(display, 0);
            bool caretFormatted = IsFormatted(display, caret);

            if (tidied == display && titleFormatted && caretFormatted)
            {
                UpdateText(display, raise: true);
                return;
            }

            ApplyDisplay(tidied, start, end, raise: true);
            if (!titleFormatted)
            {
                Format(tidied, 0, 0);
            }

            if (!caretFormatted)
            {
                Format(tidied, start, end);
            }
        }

        private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            bool control = IsKeyDown(VirtualKey.Control);
            bool shift = IsKeyDown(VirtualKey.Shift);
            if (!control && !shift && HandleLinkKey(e.Key))
            {
                e.Handled = true;
                return;
            }

            if (control && shift && e.Key == VirtualKey.V)
            {
                e.Handled = true;
                _ = PasteAsync(plain: true);
                return;
            }

            if (control && e.Key is VirtualKey.Z or VirtualKey.Y)
            {
                _isUserEdit = false;
                if (e.Key == VirtualKey.Y || shift)
                {
                    Redo();
                }
                else
                {
                    Undo();
                }

                e.Handled = true;
                return;
            }

            if (e.Key is VirtualKey.Back or VirtualKey.Delete)
            {
                _isUserEdit = true;
            }

            if (control || IsKeyDown(VirtualKey.Menu) || e.Key is not (VirtualKey.Enter or VirtualKey.Tab or VirtualKey.Back or VirtualKey.Delete))
            {
                return;
            }

            (string note, int start, int length) = ReadSelection();
            TextEdit? edit = e.Key switch
            {
                // Always handled, so the new line gets the body format in the same edit.
                VirtualKey.Enter => (length == 0 && !shift ? ListEditing.ContinueList(note, start, "\n") : null)
                    ?? new TextEdit(start, length, "\n", start + 1),
                VirtualKey.Tab when length == 0 => ListEditing.Indent(note, start, outdent: shift),
                // Joining the title and the next line changes the format of what moves, so it's done here too.
                VirtualKey.Back when length == 0 && start > 0 && note[start - 1] == '\n' => new TextEdit(start - 1, 1, string.Empty, start - 1),
                VirtualKey.Delete when length == 0 && start < note.Length && note[start] == '\n' => new TextEdit(start, 1, string.Empty, start),
                _ => null,
            };

            if (edit is { } change)
            {
                ApplyEdit(note, change);
                e.Handled = true;
            }
        }

        private void OnCharacterReceived(UIElement sender, CharacterReceivedRoutedEventArgs e)
        {
            if (e.Character is >= ' ' or '\t')
            {
                _isUserEdit = true;
            }
        }

        private async void OnPaste(object sender, TextControlPasteEventArgs e)
        {
            e.Handled = true;
            await PasteAsync(plain: false);
        }

        // Pastes text as one edit, so its checkboxes and formats are shown at once. In a Markdown note, formatted text
        // from other apps is turned into Markdown.
        private async Task PasteAsync(bool plain)
        {
            DataPackageView content = Clipboard.GetContent();
            string? text = null;
            try
            {
                if (IsMarkdown && !plain && !content.Contains(NoteTextFormat) && content.Contains(StandardDataFormats.Html))
                {
                    text = HtmlToMarkdown.Convert(HtmlFormatHelper.GetStaticFragment(await content.GetHtmlFormatAsync()));
                }

                if (text is null && content.Contains(StandardDataFormats.Text))
                {
                    text = await content.GetTextAsync();
                }
            }
            catch (COMException)
            {
                // Another app is holding the clipboard.
                return;
            }

            if (text is null)
            {
                return;
            }

            text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            (string note, int start, int length) = ReadSelection();
            ApplyEdit(note, new TextEdit(start, length, text, start + text.Length));
        }

        // The menu's own Undo and Redo only show for the RichEditBox's undo history, which is off.
        private void OnContextMenuOpening(object? sender, object e)
        {
            TextCommandBarFlyout menu = (TextCommandBarFlyout)sender!;
            foreach (ICommandBarElement item in menu.SecondaryCommands.Where(item => item is AppBarButton { Tag: nameof(EditHistory) }).ToList())
            {
                _ = menu.SecondaryCommands.Remove(item);
            }

            if (_history.CanRedo)
            {
                menu.SecondaryCommands.Insert(0, MenuButton(Symbol.Redo, "Redo", "Ctrl+Y", Redo));
            }

            if (_history.CanUndo)
            {
                menu.SecondaryCommands.Insert(0, MenuButton(Symbol.Undo, "Undo", "Ctrl+Z", Undo));
            }
        }

        private static AppBarButton MenuButton(Symbol icon, string label, string keys, Action action)
        {
            AppBarButton button = new() { Icon = new SymbolIcon(icon), Label = label, KeyboardAcceleratorTextOverride = keys, Tag = nameof(EditHistory) };
            button.Click += (_, _) => action();
            return button;
        }

        // Copies the note's text, with checkboxes as "- [ ]", and Windows line endings.
        private void OnCopyingToClipboard(RichEditBox sender, TextControlCopyingToClipboardEventArgs e)
        {
            e.Handled = CopySelection();
        }

        private void OnCuttingToClipboard(RichEditBox sender, TextControlCuttingToClipboardEventArgs e)
        {
            e.Handled = true;
            if (CopySelection())
            {
                (string note, int start, int length) = ReadSelection();
                ApplyEdit(note, new TextEdit(start, length, string.Empty, start));
            }
        }

        private bool CopySelection()
        {
            (string note, int start, int length) = ReadSelection();
            if (length == 0)
            {
                return false;
            }

            string text = note.Substring(start, length);
            DataPackage package = new();
            package.SetText(text.Replace("\n", "\r\n", StringComparison.Ordinal));
            if (IsMarkdown && ToHtml is { } toHtml)
            {
                package.SetHtmlFormat(HtmlFormatHelper.CreateHtmlFormat(toHtml(text)));
                package.SetData(NoteTextFormat, text);
            }

            Clipboard.SetContent(package);
            return true;
        }

        // A click on a checkbox ticks or unticks it.
        private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (_checkboxes && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && CheckboxAt(e) is { } index)
            {
                ToggleCheckbox(index);
                e.Handled = true;
            }
        }

        // Over a checkbox the pointer is a hand, as over a link, rather than the text cursor.
        private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            bool overCheckbox = _checkboxes && CheckboxAt(e) is not null;
            if (overCheckbox != (ProtectedCursor is not null))
            {
                ProtectedCursor = overCheckbox ? InputSystemCursor.Create(InputSystemCursorShape.Hand) : null;
            }
        }

        // The point in the document's coordinates: from the start of its text, inside the padding, and from the top of
        // the note rather than of what's scrolled into view.
        private Point DocumentPoint(PointerRoutedEventArgs e)
        {
            if (_content is not { } content)
            {
                Point point = e.GetCurrentPoint(this).Position;
                return new Point(point.X - Padding.Left, point.Y - Padding.Top);
            }

            Point inView = e.GetCurrentPoint(content).Position;
            return new Point(inView.X - content.Padding.Left + content.HorizontalOffset, inView.Y - content.Padding.Top + content.VerticalOffset);
        }

        private int? CheckboxAt(PointerRoutedEventArgs e)
        {
            Point point = DocumentPoint(e);
            int hit = Document.GetRangeFromPoint(point, PointOptions.ClientCoordinates).StartPosition;
            foreach (int index in new[] { hit, hit - 1 })
            {
                if (index < 0)
                {
                    continue;
                }

                ITextRange range = Document.GetRange(index, index + 1);
                if (!EditorDisplay.IsCheckbox(range.Character))
                {
                    continue;
                }

                range.GetRect(PointOptions.ClientCoordinates, out Rect bounds, out _);
                if (point.X >= bounds.Left && point.X <= bounds.Right && point.Y >= bounds.Top && point.Y <= bounds.Bottom)
                {
                    return index;
                }
            }

            return null;
        }

        private void ToggleCheckbox(int index)
        {
            (string note, int start, int length) = ReadSelection();
            int mark = EditorDisplay.ToNoteIndex(ReadDisplay(), index, _checkboxes) + 3;
            ApplyEdit(note, new TextEdit(mark, 1, note[mark] == ' ' ? "x" : " ", start, length));
        }

        /// <summary>How a paragraph looks: its size relative to body text, weight, and the space under it in ems.</summary>
        private readonly record struct LineStyle(double Scale, int Weight, double SpaceAfter = 0);
    }
}
