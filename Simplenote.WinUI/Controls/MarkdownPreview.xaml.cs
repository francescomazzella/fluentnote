using CommunityToolkit.WinUI.Controls;
using Markdig.Extensions.EmphasisExtras;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Simplenote.Core.Html;
using Simplenote.Core.Models;
using Windows.System;
using Windows.UI;
using Windows.UI.ViewManagement;
using System.Globalization;
using System.Text.Json;

namespace Simplenote.WinUI.Controls
{
    public sealed record PreviewShortcut(VirtualKey Key, bool Control, bool Shift);

    public sealed partial class MarkdownPreview : UserControl
    {
        public static readonly DependencyProperty UseNativeRendererProperty = DependencyProperty.Register(
            nameof(UseNativeRenderer), typeof(bool), typeof(MarkdownPreview), new PropertyMetadata(false, OnRenderInputChanged));

        public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(
            nameof(Markdown), typeof(string), typeof(MarkdownPreview), new PropertyMetadata(string.Empty, OnMarkdownChanged));

        public static readonly DependencyProperty NoteIdProperty = DependencyProperty.Register(
            nameof(NoteId), typeof(string), typeof(MarkdownPreview), new PropertyMetadata(null, OnNoteIdChanged));

        public static readonly DependencyProperty TextSizeProperty = DependencyProperty.Register(
            nameof(TextSize), typeof(double), typeof(MarkdownPreview), new PropertyMetadata(15.0, OnRenderInputChanged));

        public static readonly DependencyProperty ContentMaxWidthProperty = DependencyProperty.Register(
            nameof(ContentMaxWidth), typeof(double), typeof(MarkdownPreview), new PropertyMetadata(double.PositiveInfinity, OnRenderInputChanged));

        public static readonly DependencyProperty ExtendedMarkdownProperty = DependencyProperty.Register(
            nameof(ExtendedMarkdown), typeof(bool), typeof(MarkdownPreview), new PropertyMetadata(true, OnRenderInputChanged));

        public static readonly DependencyProperty SearchTermsProperty = DependencyProperty.Register(
            nameof(SearchTerms), typeof(object), typeof(MarkdownPreview), new PropertyMetadata(null, OnSearchTermsChanged));

        private (double FontSize, bool IsDark, Color Accent)? _nativeTheme;
        private IReadOnlyList<string>? _nativeTerms;

        // Rendering the same note again (changed on another device, or with new search terms) keeps the preview where it
        // was, rather than going back to the top; another note starts at the top.
        private bool _keepScroll;
        private bool _noteChanged;
        private double? _scrollToOffset;

        // Changes made together (the note and its text, say) are rendered once, after all of them.
        private bool _isRenderQueued;

        private readonly UISettings _uISettings = new();
        private Task? _initialization;
        private bool _isStale = true;

        private bool? _renderedDark;

        private int? _scrollToTask;

        // Space left above the block the HTML preview is scrolled to.
        private const int ScrollMargin = 8;

        // Where in the Markdown to scroll to once the preview has been rendered.
        private int? _scrollToSource;

        public MarkdownPreview()
        {
            InitializeComponent();
            ActualThemeChanged += (_, _) => Invalidate();
            RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => Invalidate());
            NativeView.OnLinkClicked += OnNativeLinkClicked;
            NativeView.TaskListItemToggled += (_, position) => TaskToggled?.Invoke(this, position);
            NativeView.RenderedText.SelectionFlyout = CreateSelectionMenu();

            Loaded += (_, _) =>
            {
                if (_renderedDark is { } dark && dark != (ActualTheme == ElementTheme.Dark))
                {
                    Invalidate();
                }
            };
        }

        // The preview's own Copy, in place of the one the framework offers on a selection, which copies
        // the text flow and so leaves out sub- and superscript, footnote numbers, inline code and tables.
        // Its label is set as it opens, so a change of language reaches it.
        private MenuFlyout CreateSelectionMenu()
        {
            MenuFlyoutItem copy = new() { Icon = new SymbolIcon(Symbol.Copy) };
            copy.Click += (_, _) => NativeView.CopySelection();

            MenuFlyout menu = new();
            menu.Items.Add(copy);
            menu.Opening += (_, _) => copy.Text = App.Localizer[LocalizationKeys.Common.Copy];
            return menu;
        }

        public event EventHandler<string>? NoteLinkClicked;

        /// <summary>A task checkbox was clicked; the value is the position of its "[" in <see cref="Markdown"/>.</summary>
        public event EventHandler<int>? TaskToggled;

        /// <summary>A key with Ctrl, or a function key, was pressed while the HTML preview had focus.</summary>
        public event EventHandler<PreviewShortcut>? ShortcutPressed;

        public bool UseNativeRenderer
        {
            get => (bool)GetValue(UseNativeRendererProperty);
            set => SetValue(UseNativeRendererProperty, value);
        }

        /// <summary>The note shown, so that a change to its text can be told apart from another note.</summary>
        public string? NoteId
        {
            get => (string?)GetValue(NoteIdProperty);
            set => SetValue(NoteIdProperty, value);
        }

        public string Markdown
        {
            get => (string)GetValue(MarkdownProperty);
            set => SetValue(MarkdownProperty, value);
        }

        public double TextSize
        {
            get => (double)GetValue(TextSizeProperty);
            set => SetValue(TextSizeProperty, value);
        }

        public double ContentMaxWidth
        {
            get => (double)GetValue(ContentMaxWidthProperty);
            set => SetValue(ContentMaxWidthProperty, value);
        }

        /// <summary>
        /// Also render syntax the other Simplenote apps show as plain text: ==highlight==, ~sub~, ^sup^,
        /// ++underline++, footnotes and lettered or roman lists.
        /// </summary>
        public bool ExtendedMarkdown
        {
            get => (bool)GetValue(ExtendedMarkdownProperty);
            set => SetValue(ExtendedMarkdownProperty, value);
        }

        public IReadOnlyList<string>? SearchTerms
        {
            get => GetValue(SearchTermsProperty) as IReadOnlyList<string>;
            set => SetValue(SearchTermsProperty, value);
        }

        /// <summary>Where in <see cref="Markdown"/> the part at the top of the preview starts, or null if nothing is shown.</summary>
        public async Task<int?> GetTopSourcePositionAsync()
        {
            if (UseNativeRenderer)
            {
                return NativeScroll.Visibility == Visibility.Visible ? NativeView.SourcePositionAt(NativeScroll.VerticalOffset) : null;
            }

            if (WebView.CoreWebView2 is null || WebView.Visibility != Visibility.Visible)
            {
                return null;
            }

            // The top block is the last one (in document order, so also by position) that starts above the view, or
            // just below its top where ScrollToSourcePosition puts it.
            string result = await WebView.CoreWebView2.ExecuteScriptAsync(string.Create(CultureInfo.InvariantCulture, $$"""
                (() => {
                    let position = 0;
                    for (const block of document.querySelectorAll('[{{MarkdownHtml.PositionAttribute}}]')) {
                        if (block.getBoundingClientRect().top > {{ScrollMargin + 2}}) break;
                        position = Number(block.getAttribute('{{MarkdownHtml.PositionAttribute}}'));
                    }
                    return position;
                })()
                """));
            return int.TryParse(result, NumberStyles.Integer, CultureInfo.InvariantCulture, out int position) ? position : null;
        }

        /// <summary>Scrolls to the block holding <paramref name="position"/> in <see cref="Markdown"/>, once it's shown.</summary>
        public void ScrollToSourcePosition(int position)
        {
            _scrollToSource = position;
            if (!_isStale && Visibility == Visibility.Visible)
            {
                ApplySourceScroll();
            }
        }

        private void ApplySourceScroll()
        {
            if (_scrollToSource is null && _scrollToOffset is { } offset && !UseNativeRenderer)
            {
                _scrollToOffset = null;
                _ = WebView.CoreWebView2?.ExecuteScriptAsync(string.Create(CultureInfo.InvariantCulture, $"window.scrollTo(0, {offset})"));
            }

            if (_scrollToSource is not { } position)
            {
                return;
            }

            _scrollToSource = null;
            _scrollToOffset = null;
            if (UseNativeRenderer)
            {
                // After the text set by RenderNative has been laid out.
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    NativeScroll.UpdateLayout();
                    if (NativeView.TopOfSourcePosition(position) is { } top)
                    {
                        NativeScroll.ChangeView(null, top, null, disableAnimation: true);
                    }
                });
            }
            else if (WebView.CoreWebView2 is { } core)
            {
                _ = core.ExecuteScriptAsync(string.Create(CultureInfo.InvariantCulture, $$"""
                    (() => {
                        let target = null;
                        for (const block of document.querySelectorAll('[{{MarkdownHtml.PositionAttribute}}]')) {
                            if (Number(block.getAttribute('{{MarkdownHtml.PositionAttribute}}')) > {{position}}) break;
                            target = block;
                        }
                        window.scrollTo(0, target ? target.getBoundingClientRect().top + window.scrollY - {{ScrollMargin}} : 0);
                    })()
                    """));
            }
        }

        private static void OnRenderInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((MarkdownPreview)d).Invalidate();
        }

        private static void OnMarkdownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            MarkdownPreview preview = (MarkdownPreview)d;
            preview._keepScroll = true;
            preview.Invalidate();
        }

        private static void OnNoteIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            MarkdownPreview preview = (MarkdownPreview)d;
            preview._noteChanged = true;
            preview.Invalidate();
        }

        private static void OnSearchTermsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            MarkdownPreview preview = (MarkdownPreview)d;
            IReadOnlyList<string> oldTerms = e.OldValue as IReadOnlyList<string> ?? [];
            IReadOnlyList<string> newTerms = e.NewValue as IReadOnlyList<string> ?? [];
            if (oldTerms.SequenceEqual(newTerms))
            {
                return;
            }

            preview._keepScroll = true;
            preview.Invalidate();
        }

        private static string ToCss(Color color)
        {
            return string.Create(CultureInfo.InvariantCulture, $"#{color.R:X2}{color.G:X2}{color.B:X2}");
        }

        private void Invalidate()
        {
            _isStale = true;
            if (_isRenderQueued)
            {
                return;
            }

            _isRenderQueued = true;
            _ = DispatcherQueue.TryEnqueue(() =>
            {
                _isRenderQueued = false;
                if (Visibility == Visibility.Visible)
                {
                    _ = RenderAsync();
                }
            });
        }

        private async Task RenderAsync()
        {
            if (UseNativeRenderer)
            {
                RenderNative();
                return;
            }

            _initialization ??= InitializeWebViewAsync();
            await _initialization;

            if (!_isStale || Visibility != Visibility.Visible)
            {
                return;
            }

            bool keepScroll = _keepScroll && !_noteChanged && WebView.Visibility == Visibility.Visible;
            _keepScroll = false;
            _noteChanged = false;
            _isStale = false;
            if (keepScroll && double.TryParse(await WebView.CoreWebView2.ExecuteScriptAsync("window.scrollY"), NumberStyles.Float, CultureInfo.InvariantCulture, out double offset))
            {
                _scrollToOffset = offset;
            }

            NativeScroll.Visibility = Visibility.Collapsed;
            WebView.Visibility = Visibility.Visible;
            _renderedDark = ActualTheme == ElementTheme.Dark;
            MarkdownStyle style = new(
                TextSize,
                ContentMaxWidth,
                _renderedDark.Value,
                ToCss(AccentColor()),
                App.Localizer[LocalizationKeys.Main.Preview.TaskLabel]);
            string html = MarkdownHtml.Render(Markdown, style, ExtendedMarkdown, SearchTerms);

            if (_scrollToTask is { } task)
            {
                // The page runs no scripts of its own, so return to the toggled task by loading the page with its anchor
                _scrollToTask = null;
                string page = "data:text/html;charset=utf-8;base64," + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(html));
                WebView.CoreWebView2.Navigate(string.Create(CultureInfo.InvariantCulture, $"{page}#task-{task}"));
            }
            else
            {
                WebView.NavigateToString(html);
            }
        }

        private async Task InitializeWebViewAsync()
        {
            WebView.DefaultBackgroundColor = Colors.Transparent;
            await WebView.EnsureCoreWebView2Async();

            // The page's own scripts are blocked by its Content-Security-Policy. Scripts are on only for the key
            // listener below: with them off, Chromium doesn't call event listeners at all, even injected ones.
            CoreWebView2Settings settings = WebView.CoreWebView2.Settings;
            settings.IsScriptEnabled = true;
            settings.AreDevToolsEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.AreHostObjectsAllowed = false;
            settings.IsWebMessageEnabled = true;
            settings.AreDefaultContextMenusEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.IsZoomControlEnabled = false;

            // Keys pressed in the WebView never reach XAML's key events, so the app's shortcuts are sent from here
            _ = await WebView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("""
                document.addEventListener('keydown', e => {
                    if (e.ctrlKey || /^F\d+$/.test(e.key)) {
                        chrome.webview.postMessage({ key: e.keyCode, control: e.ctrlKey, shift: e.shiftKey, alt: e.altKey });
                    }
                }, true);
                """);
            WebView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            WebView.CoreWebView2.NavigationStarting += OnNavigationStarting;
            WebView.CoreWebView2.NavigationCompleted += (_, _) => ApplySourceScroll();
            WebView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;
        }

        private void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
        {
            if (args.Uri.StartsWith("data:", StringComparison.Ordinal) || args.Uri == "about:blank")
            {
                return;
            }
            args.Cancel = true;
            if (args.Uri.StartsWith(MarkdownHtml.TaskScheme + ":", StringComparison.Ordinal)
                && int.TryParse(args.Uri.AsSpan(MarkdownHtml.TaskScheme.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int position))
            {
                _scrollToTask = position;
                TaskToggled?.Invoke(this, position);
                return;
            }
            OpenLink(args.Uri);
        }

        private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            try
            {
                using JsonDocument message = JsonDocument.Parse(args.WebMessageAsJson);
                JsonElement root = message.RootElement;
                if (!root.GetProperty("alt").GetBoolean())
                {
                    ShortcutPressed?.Invoke(this, new PreviewShortcut(
                        (VirtualKey)root.GetProperty("key").GetInt32(), root.GetProperty("control").GetBoolean(), root.GetProperty("shift").GetBoolean()));
                }
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
            }
        }

        private void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
        {
            args.Handled = true;
            OpenLink(args.Uri);
        }

        private void RenderNative()
        {
            if (!_isStale || Visibility != Visibility.Visible)
            {
                return;
            }

            _isStale = false;
            _keepScroll = false;
            if (_noteChanged && _scrollToSource is null)
            {
                NativeScroll.ChangeView(null, 0, null, disableAnimation: true);
            }

            _noteChanged = false;
            WebView.Visibility = Visibility.Collapsed;
            NativeScroll.Visibility = Visibility.Visible;

            NativeView.FontSize = TextSize;
            NativeView.MaxWidth = ContentMaxWidth;
            NativeView.EmphasisExtras = ExtendedMarkdown ? EmphasisExtraOptions.Default : EmphasisExtraOptions.Strikethrough;
            NativeView.UseFootnotes = ExtendedMarkdown;
            NativeView.UseListExtras = ExtendedMarkdown;
            NativeView.RequestedTheme = ActualTheme;
            _renderedDark = ActualTheme == ElementTheme.Dark;

            (double, bool, Color) theme = (TextSize, ActualTheme == ElementTheme.Dark, AccentColor());
            if (_nativeTheme != theme)
            {
                _nativeTheme = theme;
                NativeView.Config = new MarkdownConfig { Themes = NativeMarkdownTheme.Create(theme.Item1, theme.Item2, theme.Item3) };
            }

            // Outside the theme check: the config is kept between renders, and the language can change on its own.
            NativeView.Config.TaskLabel = App.Localizer[LocalizationKeys.Main.Preview.TaskLabel];

            if (!ReferenceEquals(_nativeTerms, SearchTerms))
            {
                _nativeTerms = SearchTerms;
                NativeView.SearchMatches = SearchTerms is { Count: > 0 } terms ? new SearchQuery(terms, []).FindMatches : null;
            }

            NativeView.Text = Markdown;
            ApplySourceScroll();
        }

        private void OnNativeLinkClicked(object? sender, LinkClickedEventArgs e)
        {
            e.Handled = true;
            if (e.Uri is { } uri)
            {
                OpenLink(uri.OriginalString);
            }
        }

        private void OpenLink(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
            {
                return;
            }

            if (uri.Scheme == "simplenote" && uri.Host == "note")
            {
                // Opening the note renders it in this preview, which can't happen inside the WebView's navigation
                // event or the hyperlink's click (it crashes the app), so it's done once they've returned.
                string id = uri.AbsolutePath.Trim('/');
                DispatcherQueue.TryEnqueue(() => NoteLinkClicked?.Invoke(this, id));
                return;
            }
            else if (uri.Scheme is "http" or "https" or "mailto")
            {
                _ = Launcher.LaunchUriAsync(uri);
            }
        }

        private Color AccentColor()
        {
            return _uISettings.GetColorValue(ActualTheme == ElementTheme.Dark ? UIColorType.AccentLight2 : UIColorType.AccentDark1);
        }
    }
}
