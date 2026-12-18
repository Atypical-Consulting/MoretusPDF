namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The Markdown the page starts with: one of each construct the tool typesets.</summary>
public static class MarkdownSample
{
    /// <summary>The sample text.</summary>
    public const string Text = """
        # Release notes

        MoretusPDF turns **Markdown** into a *typeset* PDF, right in your browser. Edit this text and the preview follows. See the [project page](https://github.com/Atypical-Consulting/MoretusPDF) for the library.

        ## What is supported

        - Headings, paragraphs and ~~strikethrough~~
        - Lists
          - that nest
          - and keep going
        - `inline code` and links

        1. Write some Markdown
        2. Watch the PDF update
        3. Download it

        > A blockquote sits behind a bar, and may hold **any** other block.

        ## Code

        ```csharp
        Document.Create(container =>
        {
            container.Page(page => page.Content().Text("Hello"));
        }).GeneratePdf("hello.pdf");
        ```

        ## A table

        | Plan    | Pages | Price |
        |:--------|:-----:|------:|
        | Free    |    10 |     0 |
        | Team    |   500 |    19 |
        | Company | 5,000 |    99 |

        ---

        Images are not fetched: ![The MoretusPDF logo](https://example.com/logo.png) shows its alt text instead.
        """;
}
