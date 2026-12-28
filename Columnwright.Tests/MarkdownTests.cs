namespace Columnwright;

/// <summary>Markdown shown as a page.</summary>
internal static class MarkdownTests
{
    public static void Run(Action<string, object?, object?> check)
    {
        string Html(string markdown) => MarkdownHtml.ToHtml(markdown).Replace("\r\n", "\n").TrimEnd('\n');

        check("markdown: heading with an anchor", Html("## The `SQL()` function"),
            "<h2 id=\"the-sql-function\">The <code>SQL()</code> function</h2>");
        check("markdown: lines of a paragraph are joined", Html("one\r\ntwo\n\nthree"), "<p>one two</p>\n<p>three</p>");
        check("markdown: bold, italic and a link", Html("**a** *b* [c](#d)"),
            "<p><strong>a</strong> <em>b</em> <a href=\"#d\">c</a></p>");
        check("markdown: HTML is shown, not obeyed", Html("<b> & `<i>`"), "<p>&lt;b&gt; &amp; <code>&lt;i&gt;</code></p>");
        check("markdown: nothing is formatted in code", Html("`**a**`"), "<p><code>**a**</code></p>");
        check("markdown: fenced code", Html("```\n# not a heading\n<x>\n```"),
            "<pre><code># not a heading\n&lt;x&gt;\n</code></pre>");
        check("markdown: lists", Html("- a\n- b\n\n1. c"), "<ul>\n<li>a</li>\n<li>b</li>\n</ul>\n<ol>\n<li>c</li>\n</ol>");
        check("markdown: table with an escaped bar", Html("| a | b |\n|---|---|\n| x \\| y | z |"),
            "<table>\n<thead><tr><th>a</th><th>b</th></tr></thead>\n<tbody>\n<tr><td>x | y</td><td>z</td></tr>\n</tbody>\n</table>");
        check("markdown: quote and rule", Html("> a\n> b\n\n---"), "<blockquote><p>a<br>b</p></blockquote>\n<hr>");

        string page = MarkdownHtml.ToPage("# Hello", "A <title>");
        check("markdown: page has its title", page.Contains("<title>A &lt;title&gt;</title>"), true);
        check("markdown: page has the body", page.Contains("<h1 id=\"hello\">Hello</h1>"), true);
    }
}
