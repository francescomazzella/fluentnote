using Simplenote.Core.Html;

namespace Simplenote.Core.Tests
{
    public sealed class HtmlToMarkdownTests
    {
        [Theory]
        [InlineData("<h2>Title</h2><p>Some <b>bold</b> and <i>slanted</i> text</p>", "## Title\n\nSome **bold** and *slanted* text")]
        [InlineData("<p>One<strong> two </strong>three</p>", "One **two** three")]
        [InlineData("<p>See <a href=\"https://example.com/a(b)\">the <b>site</b></a></p>", "See [the **site**](https://example.com/a%28b%29)")]
        [InlineData("<a href=\"https://example.com/\">https://example.com/</a>", "https://example.com/")]
        [InlineData("<p>a <a href=\"javascript:alert(1)\">bad</a> <b>link</b></p>", "a bad **link**")]
        [InlineData("<blockquote><p>One</p><p>Two</p></blockquote>", "> One\n>\n> Two")]
        [InlineData("<pre><code>if (a) {\n    b();\n}\n</code></pre>", "```\nif (a) {\n    b();\n}\n```")]
        [InlineData("<p>Run <code>a * b</code></p>", "Run `a * b`")]
        [InlineData("<p>2 * 3 in <b>snake_case</b></p>", "2 \\* 3 in **snake_case**")]
        [InlineData("<p># not a heading</p><p>1. not a list</p><hr>", "\\# not a heading\n\n1\\. not a list\n\n---")]
        [InlineData("<p>one<br>two <b>x</b></p>", "one\ntwo **x**")]
        [InlineData("<p>Logo <img src=\"https://example.com/a.png\" alt=\"Our logo\"><img src=\"data:image/png;base64,AA\"></p>", "Logo ![Our logo](https://example.com/a.png)")]
        public void TurnsFormattingIntoMarkdown(string html, string expected)
        {
            Assert.Equal(expected, HtmlToMarkdown.Convert(html));
        }

        [Theory]
        [InlineData("<ul><li>a<ul><li>b</li></ul></li><li>c</li></ul>", "- a\n  - b\n- c")]
        [InlineData("<ul><li>a</li><ul><li>b</li></ul><li>c</li></ul>", "- a\n  - b\n- c")]
        [InlineData("<ol start=\"3\"><li><p>a</p></li><li>b</li></ol>", "3. a\n4. b")]
        [InlineData("<ul><li><input type=\"checkbox\" checked> done</li><li><input type=\"checkbox\"> to do</li></ul>", "- [x] done\n- [ ] to do")]
        public void KeepsLists(string html, string expected)
        {
            Assert.Equal(expected, HtmlToMarkdown.Convert(html));
        }

        [Fact]
        public void KeepsTables()
        {
            Assert.Equal(
                "| Hotel | Price |\n| --- | --- |\n| Roma \\| Centro | 90 |\n| Milano |  |",
                HtmlToMarkdown.Convert("<table><thead><tr><th>Hotel</th><th>Price</th></tr></thead><tbody><tr><td>Roma | Centro</td><td>90</td></tr><tr><td>Milano</td></tr></tbody></table>"));
        }

        [Fact]
        public void ReadsWhatGoogleDocsCopies()
        {
            const string Html = """
                <meta charset="utf-8"><b style="font-weight:normal;" id="docs-internal-guid-1"><p><span style="font-weight:700;font-style:normal">Plan</span>
                <span style="font-weight:400;font-style:italic">draft</span></p></b>
                """;
            Assert.Equal("**Plan** *draft*", HtmlToMarkdown.Convert(Html));
        }

        [Theory]
        [InlineData("<p>Just text</p><p>and more</p>")]
        [InlineData("<div style=\"font-family: Consolas; white-space: pre;\"><div><span style=\"font-weight: bold\">var</span> x = 1;</div></div>")]
        [InlineData("<b> </b>")]
        [InlineData("")]
        public void LeavesPlainTextAndCodeToThePlainText(string html)
        {
            Assert.Null(HtmlToMarkdown.Convert(html));
        }

        [Fact]
        public void WhatIsCopiedAsHtmlReadsBackTheSame()
        {
            const string Markdown = "# Trip\n\nSome **bold** text\n\n- one\n  - two\n\n| a | b |\n| --- | --- |\n| 1 | 2 |";
            Assert.Equal(Markdown, HtmlToMarkdown.Convert(MarkdownHtml.Fragment(Markdown, extended: false)));
        }
    }
}
