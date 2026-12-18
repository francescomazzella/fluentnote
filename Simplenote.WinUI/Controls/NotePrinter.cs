using CommunityToolkit.WinUI.Controls;
using Markdig.Extensions.EmphasisExtras;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Printing;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Graphics.Printing;
using Windows.UI;

namespace Simplenote.WinUI.Controls
{
    /// <summary>
    /// Prints a note through Windows' print dialog, with its preview: Markdown notes as the native preview draws them,
    /// others like the editor shows them, in black on white.
    /// </summary>
    /// <remarks>
    /// The pages are XAML laid out in <c>canvas</c> (invisible, but in the tree, or they'd have no layout): the first
    /// holds the note's RichTextBlock, and each next one a RichTextBlockOverflow taking what didn't fit.
    /// </remarks>
    internal sealed class NotePrinter
    {
        private const double TextSize = 14;

        // Space inside the printable area of the paper, which can be close to its edge
        private const double PageMargin = 48;

        private static readonly Color _link = Color.FromArgb(0xFF, 0x00, 0x5F, 0xB8);

        private readonly nint _window;
        private readonly Panel _canvas;
        private readonly List<FrameworkElement> _pages = [];
        private PrintDocument? _document;
        private IPrintDocumentSource? _source;
        private PrintedNote? _note;

        // A window has one PrintManager, which takes one PrintTaskRequested handler.
        private NotePrinter(nint window, Panel canvas)
        {
            _window = window;
            _canvas = canvas;
            PrintManagerInterop.GetForWindow(window).PrintTaskRequested += OnPrintTaskRequested;
        }

        private static NotePrinter? Instance { get; set; }

        /// <summary>Shows the print dialog for a note; false if it couldn't be shown (another is open, or printing isn't available).</summary>
        public static async Task<bool> PrintAsync(Window window, Panel canvas, string title, string content, bool markdown, bool extendedMarkdown)
        {
            Instance ??= new NotePrinter(WinRT.Interop.WindowNative.GetWindowHandle(window), canvas);
            return await Instance.ShowAsync(new PrintedNote(title, content, markdown, extendedMarkdown));
        }

        private async Task<bool> ShowAsync(PrintedNote note)
        {
            if (_note is not null)
            {
                return false;
            }

            _note = note;
            _document = new PrintDocument();
            _source = _document.DocumentSource;
            _document.Paginate += OnPaginate;
            _document.GetPreviewPage += OnGetPreviewPage;
            _document.AddPages += OnAddPages;

            try
            {
                if (await PrintManagerInterop.ShowPrintUIForWindowAsync(_window))
                {
                    return true;
                }
            }
            catch (COMException)
            {
            }

            Reset();
            return false;
        }

        private void OnPrintTaskRequested(PrintManager sender, PrintTaskRequestedEventArgs args)
        {
            if (_note is not { } note || _source is not { } source)
            {
                return;
            }

            PrintTask task = args.Request.CreatePrintTask(note.Title, request => request.SetSource(source));
            task.Completed += (_, _) => _canvas.DispatcherQueue.TryEnqueue(Reset);
        }

        private void Reset()
        {
            _pages.Clear();
            _canvas.Children.Clear();
            _note = null;
            _document = null;
            _source = null;
        }

        private void OnPaginate(object sender, PaginateEventArgs e)
        {
            if (_note is not { } note || _document is null)
            {
                return;
            }

            // Called again when the paper or orientation changes
            PrintPageDescription page = e.PrintTaskOptions.GetPageDescription(0);
            _pages.Clear();
            _canvas.Children.Clear();

            RichTextBlock text;
            FrameworkElement content;
            if (note.IsMarkdown)
            {
                MarkdownTextBlock markdown = new()
                {
                    Config = new MarkdownConfig { Themes = NativeMarkdownTheme.Create(TextSize, isDark: false, _link) },
                    FontSize = TextSize,
                    RequestedTheme = ElementTheme.Light,
                    UseEmphasisExtras = true,
                    EmphasisExtras = note.ExtendedMarkdown ? EmphasisExtraOptions.Default : EmphasisExtraOptions.Strikethrough,
                    UsePipeTables = true,
                    UseListExtras = note.ExtendedMarkdown,
                    UseTaskLists = true,
                    UseAutoLinks = true,
                    UseFootnotes = note.ExtendedMarkdown,
                    UseSoftlineBreakAsHardlineBreak = true,
                    DisableHtml = true,
                };
                content = markdown;
                AddPage(page, content);
                markdown.Text = note.Content;
                text = markdown.RenderedText;
            }
            else
            {
                text = new RichTextBlock { FontSize = TextSize, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Colors.Black) };
                NoteVersionText.Show(text, note.Content, markdown: false);
                content = text;
                AddPage(page, content);
            }

            _canvas.UpdateLayout();
            RichTextBlockOverflow? last = null;
            while (last is null ? text.HasOverflowContent : last.HasOverflowContent)
            {
                RichTextBlockOverflow next = new();
                if (last is null)
                {
                    text.OverflowContentTarget = next;
                }
                else
                {
                    last.OverflowContentTarget = next;
                }

                AddPage(page, next);
                _canvas.UpdateLayout();
                last = next;
            }

            if (content is MarkdownTextBlock rendered)
            {
                rendered.RefreshHighlights();
                _canvas.UpdateLayout();
            }

            _document.SetPreviewPageCount(_pages.Count, PreviewPageCountType.Final);
        }

        private void AddPage(PrintPageDescription description, FrameworkElement content)
        {
            Rect printable = description.ImageableRect;
            content.Margin = new Thickness(PageMargin);
            content.VerticalAlignment = VerticalAlignment.Stretch;
            Grid page = new()
            {
                Width = description.PageSize.Width,
                Height = description.PageSize.Height,
                Background = new SolidColorBrush(Colors.White),
                RequestedTheme = ElementTheme.Light,
                Padding = new Thickness(printable.Left, printable.Top,
                    Math.Max(0, description.PageSize.Width - printable.Right), Math.Max(0, description.PageSize.Height - printable.Bottom)),
            };

            page.Children.Add(content);
            _pages.Add(page);
            _canvas.Children.Add(page);
        }

        private void OnGetPreviewPage(object sender, GetPreviewPageEventArgs e)
        {
            if (e.PageNumber >= 1 && e.PageNumber <= _pages.Count)
            {
                _document?.SetPreviewPage(e.PageNumber, _pages[e.PageNumber - 1]);
            }
        }

        private void OnAddPages(object sender, AddPagesEventArgs e)
        {
            foreach (FrameworkElement page in _pages)
            {
                _document?.AddPage(page);
            }

            _document?.AddPagesComplete();
        }

        private sealed record PrintedNote(string Title, string Content, bool IsMarkdown, bool ExtendedMarkdown);
    }
}
