namespace MoretusPDF.Demo.Documents.Highlighting;

/// <summary>What a run of C# source is, for syntax highlighting.</summary>
public enum TokenKind
{
    /// <summary>Whitespace, punctuation, operators and other identifiers: shown in the text colour.</summary>
    Plain,

    /// <summary>A keyword, a contextual keyword in a keyword position, or a preprocessor directive.</summary>
    Keyword,

    /// <summary>An identifier that looks like a type name (see <see cref="CSharpTokenizer"/>).</summary>
    Type,

    /// <summary>An identifier that is called: followed by <c>(</c>, or by type arguments and <c>(</c>.</summary>
    Method,

    /// <summary>The text of a string or char literal (an interpolation hole is code, not string).</summary>
    String,

    /// <summary>A numeric literal, with its prefix and suffix (<c>0x1F</c>, <c>1_000</c>, <c>1.5f</c>, <c>10m</c>).</summary>
    Number,

    /// <summary>A line, block or XML documentation comment.</summary>
    Comment,
}

/// <summary>A run of source text and what it is. The texts of all the tokens of a source, in order, are the source.</summary>
public readonly record struct CodeToken(TokenKind Kind, string Text);
