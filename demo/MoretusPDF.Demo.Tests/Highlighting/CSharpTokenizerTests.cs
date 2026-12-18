using MoretusPDF.Demo.Documents.Highlighting;
using MoretusPDF.Demo.Documents.Samples;

namespace MoretusPDF.Demo.Tests.Highlighting;

public sealed class CSharpTokenizerTests
{
    /// <summary>The shape of the home page's Hello.cs (a copy of the layout of HelloSample.Source, which HelloSampleTests keeps in step with Create).</summary>
    private const string Hello = """
        using MoretusPDF.Fluent;
        using MoretusPDF.Helpers;
        using MoretusPDF.Infrastructure;

        byte[] pdf = Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(12));

            page.Header().Text("Hello from MoretusPDF").FontSize(24).Bold();

            page.Content().PaddingVertical(16).Column(column =>
            {
                column.Spacing(8);
                column.Item().Text("This PDF was made by .NET code running in your browser.");
                column.Item().Text("Same input, same bytes.").Italic();
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span("Page ");
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        })).GeneratePdf();
        """;

    /// <summary>Every C# string form, comments, chars and numbers, valid or not.</summary>
    private const string Mixed = """"
        #region Strings
        /// <summary>Doc.</summary>
        var a = "esc \" {x}"; var b = @"C:\dir ""q"""; var c = '\''; var d = '\u0041';
        var e = $"x {y + 1:N2} {{z}} {(ok ? "a" : "b")} {$"in {deep}"}";
        var f = $@"{p}"" {{ }}"; var g = @$"{q}";
        var h = """raw "q" """; var i = $$"""{ {{name}} }""";
        var j = $"""
            Multi {line}
              """;
        /* block
           comment */ int n = 0x1F + 0b1010 + 1_000 + 1.5f + 10m + 2e-3 + 1UL;
        #endregion
        """";

    public static TheoryData<string> Sources =>
        [Hello, Mixed, .. SampleCatalog.All.Select(SampleCatalog.GetSource)];

    private static IReadOnlyList<CodeToken> Tokens(string source) => CSharpTokenizer.Tokenize(source);

    /// <summary>The kind of <paramref name="text"/> in the source: plain tokens are merged with their neighbours.</summary>
    private static TokenKind KindOf(string source, string text)
    {
        IReadOnlyList<CodeToken> tokens = Tokens(source);
        foreach (CodeToken token in tokens.Where(token => token.Text == text))
        {
            return token.Kind;
        }

        Assert.Contains(tokens, token => token.Kind == TokenKind.Plain && token.Text.Contains(text, StringComparison.Ordinal));
        return TokenKind.Plain;
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public void Every_prefix_of_a_source_tokenizes_back_to_itself(string source)
    {
        for (int length = 0; length <= source.Length; length++)
        {
            string prefix = source[..length];
            IReadOnlyList<CodeToken> tokens = Tokens(prefix);
            Assert.Equal(prefix, string.Concat(tokens.Select(token => token.Text)));
            Assert.All(tokens, token => Assert.NotEmpty(token.Text));
        }
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public void Every_suffix_of_a_source_tokenizes_back_to_itself(string source)
    {
        for (int start = 0; start <= source.Length; start++)
        {
            string suffix = source[start..];
            Assert.Equal(suffix, string.Concat(Tokens(suffix).Select(token => token.Text)));
        }
    }

    [Fact]
    public void Adjacent_tokens_never_share_a_kind()
    {
        IReadOnlyList<CodeToken> tokens = Tokens(Mixed);
        for (int i = 1; i < tokens.Count; i++)
        {
            Assert.NotEqual(tokens[i - 1].Kind, tokens[i].Kind);
        }
    }

    [Fact]
    public void The_hello_sample_is_highlighted()
    {
        IReadOnlyList<CodeToken> tokens = Tokens(Hello);
        Assert.Contains(new CodeToken(TokenKind.Keyword, "using"), tokens);
        Assert.Contains(new CodeToken(TokenKind.Keyword, "byte"), tokens);
        Assert.Contains(new CodeToken(TokenKind.Type, "Document"), tokens);
        Assert.Contains(new CodeToken(TokenKind.Type, "PageSizes"), tokens);
        Assert.Contains(new CodeToken(TokenKind.Method, "Create"), tokens);
        Assert.Contains(new CodeToken(TokenKind.Method, "GeneratePdf"), tokens);
        Assert.Contains(new CodeToken(TokenKind.Number, "24"), tokens);
        Assert.Contains(new CodeToken(TokenKind.String, "\"Hello from MoretusPDF\""), tokens);
        // Namespaces, members and locals stay plain.
        Assert.DoesNotContain(tokens, token => token.Kind != TokenKind.Plain && token.Text is "MoretusPDF" or "Fluent" or "A4" or "Centimetre" or "page");
    }

    [Theory]
    [InlineData("public sealed class Foo : IBar { }", "sealed")]
    [InlineData("if (x is not null) return;", "not")]
    [InlineData("var total = await Task.WhenAll(tasks);", "await")]
    [InlineData("string name = nameof(Foo);", "nameof")]
    [InlineData("public int Count { get; init; }", "init")]
    [InlineData("#if DEBUG\n#endif", "#if")]
    public void Keywords_are_keywords(string source, string keyword) =>
        Assert.Equal(TokenKind.Keyword, KindOf(source, keyword));

    [Fact]
    public void A_contextual_keyword_after_a_dot_is_a_member() =>
        Assert.Equal(TokenKind.Plain, KindOf("options.var = 1;", "var"));

    [Theory]
    [InlineData("""var s = "a \" b";""", "\"a \\\" b\"")]
    [InlineData(""""var s = @"C:\dir ""q""";"""", "@\"C:\\dir \"\"q\"\"\"")]
    [InlineData("var c = '\\'';", "'\\''")]
    [InlineData("var c = '\\u0041';", "'\\u0041'")]
    [InlineData("var s = $\"{{literal}}\";", "$\"{{literal}}\"")]
    [InlineData("var s = \"\"\"raw \"q\" \"\"\";", "\"\"\"raw \"q\" \"\"\"")]
    public void String_and_char_literals_are_one_token(string source, string literal) =>
        Assert.Equal(TokenKind.String, KindOf(source, literal));

    [Fact]
    public void A_multi_line_raw_string_is_one_token()
    {
        const string Raw = "\"\"\"\n    one \"\" two\n    \"\"\"";
        IReadOnlyList<CodeToken> tokens = Tokens($"var s = {Raw};");
        Assert.Contains(new CodeToken(TokenKind.String, Raw), tokens);
        Assert.Equal(new CodeToken(TokenKind.Plain, ";"), tokens[^1]);
    }

    [Fact]
    public void Interpolation_holes_are_code()
    {
        Assert.Equal(
            [
                new(TokenKind.String, "$\"a "), new(TokenKind.Plain, "{b + "), new(TokenKind.Number, "1"),
                new(TokenKind.Plain, ":"), new(TokenKind.String, "N2"), new(TokenKind.Plain, "}"), new(TokenKind.String, " c\""),
            ],
            Tokens("$\"a {b + 1:N2} c\""));
    }

    [Fact]
    public void A_string_nested_in_a_hole_is_a_string()
    {
        Assert.Equal(
            [
                new(TokenKind.String, "$\""), new(TokenKind.Plain, "{(ok ? "), new(TokenKind.String, "\"yes\""),
                new(TokenKind.Plain, " : "), new(TokenKind.String, "\"no\""), new(TokenKind.Plain, ")}"), new(TokenKind.String, "\""),
            ],
            Tokens("$\"{(ok ? \"yes\" : \"no\")}\""));
    }

    [Fact]
    public void A_raw_interpolated_string_opens_holes_with_as_many_braces_as_dollars()
    {
        Assert.Equal(
            [
                new(TokenKind.String, "$$\"\"\"{ "), new(TokenKind.Plain, "{{"), new(TokenKind.Type, "Name"),
                new(TokenKind.Plain, "}}"), new(TokenKind.String, " }\n\"\"\""),
            ],
            Tokens("$$\"\"\"{ {{Name}} }\n\"\"\""));
    }

    [Fact]
    public void A_multi_line_raw_interpolated_string_has_holes()
    {
        IReadOnlyList<CodeToken> tokens = Tokens("$\"\"\"\n    Hi {Format(name)}\n    \"\"\"");
        Assert.Equal(TokenKind.String, tokens[0].Kind);
        Assert.Contains(new CodeToken(TokenKind.Method, "Format"), tokens);
        Assert.Equal(new CodeToken(TokenKind.String, "\n    \"\"\""), tokens[^1]);
    }

    [Theory]
    [InlineData("// line comment")]
    [InlineData("/// <summary>Doc.</summary>")]
    [InlineData("/* block\n   comment */")]
    public void Comments_are_one_token(string comment) =>
        Assert.Equal([new CodeToken(TokenKind.Comment, comment)], Tokens(comment));

    [Fact]
    public void A_line_comment_stops_at_the_end_of_the_line() =>
        Assert.Equal(TokenKind.Keyword, KindOf("// note\nint x;", "int"));

    [Theory]
    [InlineData("0x1F")]
    [InlineData("0b1010_0101")]
    [InlineData("1_000")]
    [InlineData("1.5f")]
    [InlineData("10m")]
    [InlineData("14.50m")]
    [InlineData("2e-3")]
    [InlineData("1UL")]
    public void Numbers_are_one_token(string number) =>
        Assert.Equal(TokenKind.Number, KindOf($"x = {number};", number));

    [Theory]
    [InlineData("Document.Create(x);", "Document", TokenKind.Type)]
    [InlineData("Document.Create(x);", "Create", TokenKind.Method)]
    [InlineData("var list = Make<int, string>(x);", "Make", TokenKind.Method)]
    [InlineData("var list = new List<int>();", "List", TokenKind.Type)]
    [InlineData("Dictionary<string, Item> map;", "Item", TokenKind.Type)]
    [InlineData("local(1);", "local", TokenKind.Method)]
    [InlineData("var size = PageSizes.A4;", "A4", TokenKind.Plain)]
    [InlineData("public string Title => \"x\";", "Title", TokenKind.Plain)]
    [InlineData("private const string Paragraph = \"x\";", "Paragraph", TokenKind.Plain)]
    [InlineData("public sealed class Sample : ISample\n{\n}", "ISample", TokenKind.Type)]
    [InlineData("using MoretusPDF.Fluent;", "MoretusPDF", TokenKind.Plain)]
    [InlineData("using Stream stream = Open();", "Stream", TokenKind.Type)]
    [InlineData("var @class = 1;", "@class", TokenKind.Plain)]
    public void Identifiers_are_classified(string source, string identifier, TokenKind kind) =>
        Assert.Equal(kind, KindOf(source, identifier));

    [Theory]
    [InlineData("\"unterminated")]
    [InlineData("@\"unterminated\nstill")]
    [InlineData("$\"{unterminated")]
    [InlineData("$$\"\"\"{{x")]
    [InlineData("\"\"\"\nnever closed")]
    [InlineData("/* never closed")]
    [InlineData("'")]
    [InlineData("'\\")]
    [InlineData("@")]
    [InlineData("$")]
    [InlineData("0x")]
    [InlineData("Foo<")]
    [InlineData("$\"{$\"{$\"{$\"{")]
    public void Broken_code_still_round_trips(string source) =>
        Assert.Equal(source, string.Concat(Tokens(source).Select(token => token.Text)));

    [Fact]
    public void Deeply_nested_interpolations_do_not_overflow_the_stack()
    {
        string source = string.Concat(Enumerable.Repeat("$\"{", 10_000));
        Assert.Equal(source, string.Concat(Tokens(source).Select(token => token.Text)));
    }
}
