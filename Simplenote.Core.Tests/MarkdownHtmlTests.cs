using Simplenote.Core.Html;

namespace Simplenote.Core.Tests
{
    public sealed class MarkdownHtmlTests
    {
        private const string Sample = "==mark== H~2~O x^2^ ++under++ ~~strike~~ ref[^1]\n\na. lettered\nb. list\n\n| a |\n|---|\n| b |\n\n- [ ] task\n\n[^1]: note";

        private static readonly MarkdownStyle _style = new(15, double.PositiveInfinity, false, "#0000FF", "Task");

        [Theory]
        [InlineData("<mark>")]
        [InlineData("<sub>")]
        [InlineData("<sup>")]
        [InlineData("<ins>")]
        [InlineData("class=\"footnotes\"")]
        [InlineData("type=\"a\"")]
        public void ExtendedMarkdownAddsItsSyntax(string tag)
        {
            Assert.Contains(tag, MarkdownHtml.Render(Sample, _style, extended: true), StringComparison.Ordinal);
            Assert.DoesNotContain(tag, MarkdownHtml.Render(Sample, _style, extended: false), StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("<del>")]
        [InlineData("<table")]
        [InlineData("simplenote-task:")]
        public void StandardSyntaxWorksEitherWay(string tag)
        {
            Assert.Contains(tag, MarkdownHtml.Render(Sample, _style, extended: true), StringComparison.Ordinal);
            Assert.Contains(tag, MarkdownHtml.Render(Sample, _style, extended: false), StringComparison.Ordinal);
        }

        [Fact]
        public void MarksSearchMatchesInTheText()
        {
            string html = MarkdownHtml.Render("# Café\n\nThe **cafe** & more ![a cafe](https://example.com/c.png)", _style, extended: true, ["cafe"]);

            Assert.Contains("<mark class=\"search\">Café</mark>", html, StringComparison.Ordinal);
            Assert.Contains("<strong><mark class=\"search\">cafe</mark></strong> &amp; more", html, StringComparison.Ordinal);
            Assert.Contains("alt=\"a cafe\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("class=\"search\"", MarkdownHtml.Render("# Café", _style, extended: true, []), StringComparison.Ordinal);
        }

        [Fact]
        public void StandardMarkdownShowsHighlightSyntaxAsText()
        {
            Assert.Contains("==mark==", MarkdownHtml.Render(Sample, _style, extended: false), StringComparison.Ordinal);
        }

        [Fact]
        public void BlocksSayWhereTheyStartInTheNote()
        {
            string html = MarkdownHtml.Render("# Head\n\npara [link](https://a.b)\n\n- one\n- two", _style, extended: false);
            Assert.Contains("data-pos=\"0\"", html, StringComparison.Ordinal);
            Assert.Contains("data-pos=\"40\"", html, StringComparison.Ordinal);
        }

        [Fact]
        public void TaskCheckboxesAreNamedForAScreenReader()
        {
            string html = MarkdownHtml.Render("- [x] done\n- [ ] to do", _style with { TaskLabel = "Task \"x\"" }, extended: false);

            Assert.Contains("aria-checked=\"true\" aria-label=\"Task &quot;x&quot;\"", html, StringComparison.Ordinal);
            Assert.Contains("aria-checked=\"false\" aria-label=\"Task &quot;x&quot;\"", html, StringComparison.Ordinal);
        }

        [Fact]
        public void OnlyWebLinksGetATooltip()
        {
            string html = MarkdownHtml.Render("[other](simplenote://note/abc \"Other\") and [web](https://x.y)", _style, extended: false);
            Assert.DoesNotContain("href=\"simplenote://note/abc\" title", html, StringComparison.Ordinal);
            Assert.Contains("href=\"https://x.y\" title=\"https://x.y\"", html, StringComparison.Ordinal);
        }
    }
}
