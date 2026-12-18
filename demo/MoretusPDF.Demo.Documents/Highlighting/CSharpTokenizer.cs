using System.Collections.Frozen;

namespace MoretusPDF.Demo.Documents.Highlighting;

/// <summary>
/// A small C# tokenizer for the code blocks of MoretusPDF Studio. It is a highlighter, not a parser: one left-to-right
/// pass, linear in the length of the source, that never throws and never loses a character (the texts of the tokens,
/// in order, are exactly the source, even for invalid or unterminated code).
/// </summary>
/// <remarks>
/// <para>It recognises keywords (contextual ones too, unless they follow a <c>.</c>), comments (<c>//</c>, <c>///</c>,
/// <c>/* */</c>), preprocessor directives, strings (regular, verbatim, raw <c>"""</c>, interpolated in every form
/// including <c>$$"""</c>, whose holes are tokenized as code), char literals and numbers (hex, binary, separators,
/// exponents and suffixes).</para>
/// <para>Identifiers are classified with simple heuristics, without any semantic model:</para>
/// <list type="bullet">
/// <item>a method: followed by <c>(</c>, or by type arguments then <c>(</c>;</item>
/// <item>a type: after <c>new</c>, <c>class</c>, <c>struct</c>, <c>interface</c>, <c>enum</c>, <c>record</c>,
/// <c>is</c> or <c>as</c>; otherwise any identifier that starts with an upper-case letter, unless it follows a
/// <c>.</c> (a member: <c>PageSizes.A4</c>), is part of a <c>using</c> or <c>namespace</c> name, or is followed by
/// <c>=</c>, <c>=&gt;</c>, <c>{</c> or <c>;</c> (a member being declared or assigned, a constant being read; but
/// not after a <c>:</c>, as in a base type list);</item>
/// <item>anything else is plain.</item>
/// </list>
/// </remarks>
public static class CSharpTokenizer
{
    /// <summary>Beyond this many strings nested in interpolation holes, a brace is read as string text.</summary>
    private const int MaxNesting = 32;

    /// <summary>How far a type argument list (<c>Method&lt;T&gt;(</c>) is looked for after an identifier.</summary>
    private const int MaxTypeArgumentLength = 128;

    private static readonly FrozenSet<string> Keywords = FrozenSet.Create(StringComparer.Ordinal,
    [
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
        "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
        "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
        "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override",
        "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof",
        "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint",
        "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    ]);

    private static readonly FrozenSet<string> ContextualKeywords = FrozenSet.Create(StringComparer.Ordinal,
    [
        "add", "and", "async", "await", "dynamic", "get", "global", "init", "nameof", "nint", "not", "notnull",
        "nuint", "or", "partial", "record", "remove", "required", "set", "unmanaged", "var", "when", "where", "with",
        "yield",
    ]);

    /// <summary>Keywords after which an identifier names a type.</summary>
    private static readonly FrozenSet<string> TypeIntroducers = FrozenSet.Create(StringComparer.Ordinal,
        ["new", "class", "struct", "interface", "enum", "record", "is", "as"]);

    /// <summary>Splits <paramref name="source"/> into highlighting tokens; adjacent tokens of one kind are merged.</summary>
    public static IReadOnlyList<CodeToken> Tokenize(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Scanner scanner = new(source);
        scanner.ScanCode(inHole: false);
        return scanner.Finish();
    }

    private sealed class Scanner(string source)
    {
        private readonly string s = source;
        private readonly List<(TokenKind Kind, int Start, int End)> runs = [];
        private int pos;
        private int emitted;
        private int nesting;
        private bool atLineStart = true;
        private char previous;
        private string? previousWord;
        private bool inNamespaceName;

        public IReadOnlyList<CodeToken> Finish()
        {
            Emit(TokenKind.Plain, s.Length);
            return [.. runs.Select(run => new CodeToken(run.Kind, s[run.Start..run.End]))];
        }

        /// <summary>
        /// Scans code up to the end of the source or, in an interpolation hole, up to the <c>}</c> or the format
        /// <c>:</c> that ends the hole (both left for the caller).
        /// </summary>
        public void ScanCode(bool inHole)
        {
            int braces = 0;
            int parens = 0;
            while (pos < s.Length)
            {
                char c = s[pos];
                if (inHole && braces == 0 && (c == '}' || (c == ':' && parens == 0 && Peek(1) != ':')))
                {
                    return;
                }

                if (char.IsWhiteSpace(c))
                {
                    while (pos < s.Length && char.IsWhiteSpace(s[pos]))
                    {
                        atLineStart |= s[pos] == '\n';
                        pos++;
                    }

                    Emit(TokenKind.Plain, pos);
                    continue;
                }

                bool lineStart = atLineStart;
                atLineStart = false;
                if (c == '/' && Peek(1) == '/')
                {
                    while (pos < s.Length && s[pos] != '\n')
                    {
                        pos++;
                    }

                    Emit(TokenKind.Comment, pos);
                }
                else if (c == '/' && Peek(1) == '*')
                {
                    int end = s.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                    pos = end < 0 ? s.Length : end + 2;
                    Emit(TokenKind.Comment, pos);
                }
                else if (c == '#' && lineStart && !inHole)
                {
                    pos++;
                    while (pos < s.Length && char.IsLetter(s[pos]))
                    {
                        pos++;
                    }

                    Emit(TokenKind.Keyword, pos);
                    Significant('#', null);
                }
                else if (c is '"' or '$' or '@' && TryScanString())
                {
                    Significant('"', null);
                }
                else if (c == '\'' && TryScanChar())
                {
                    Significant('\'', null);
                }
                else if (char.IsAsciiDigit(c))
                {
                    ScanNumber();
                    Significant('0', null);
                }
                else if (IsIdentifierStart(c) || (c == '@' && pos + 1 < s.Length && IsIdentifierStart(s[pos + 1])))
                {
                    ScanIdentifier();
                }
                else
                {
                    switch (c)
                    {
                        case '{': braces++; break;
                        case '}' when braces > 0: braces--; break;
                        case '(' or '[': parens++; break;
                        case ')' or ']' when parens > 0: parens--; break;
                    }

                    pos += c == ':' && Peek(1) == ':' ? 2 : 1;
                    Emit(TokenKind.Plain, pos);
                    Significant(c, null);
                }
            }
        }

        private void Significant(char c, string? word)
        {
            previous = c;
            previousWord = word;
            if (c is not ('.' or 'w'))
            {
                inNamespaceName = false;
            }
        }

        private void ScanIdentifier()
        {
            int start = pos;
            bool escaped = s[pos] == '@';
            pos += escaped ? 2 : 1;
            while (pos < s.Length && (char.IsLetterOrDigit(s[pos]) || s[pos] == '_'))
            {
                pos++;
            }

            string word = s[(escaped ? start + 1 : start)..pos];
            bool afterDot = previous == '.';
            TokenKind kind;
            if (!escaped && !afterDot && (Keywords.Contains(word) || ContextualKeywords.Contains(word)))
            {
                kind = TokenKind.Keyword;
            }
            else if (previousWord is not null && TypeIntroducers.Contains(previousWord))
            {
                kind = TokenKind.Type;
            }
            else if (IsCall())
            {
                kind = TokenKind.Method;
            }
            else
            {
                char next = NextSignificant(out char after);
                bool namespaceName = inNamespaceName && next is '.' or ';' or '{';
                bool member = previous != ':' && (next is ';' or '{' || (next == '=' && after != '='));
                kind = !afterDot && !namespaceName && !member && char.IsUpper(word[0]) ? TokenKind.Type : TokenKind.Plain;
            }

            Emit(kind, pos);
            bool keepNamespace = inNamespaceName || (kind == TokenKind.Keyword && word is "using" or "namespace" or "static");
            Significant('w', kind == TokenKind.Keyword ? word : null);
            inNamespaceName = keepNamespace && (kind != TokenKind.Keyword || word is "using" or "namespace" or "static");
        }

        /// <summary>Whether the identifier just scanned is followed by <c>(</c>, or by a type argument list and <c>(</c>.</summary>
        private bool IsCall()
        {
            int i = SkipSpaces(pos);
            if (i < s.Length && s[i] == '<')
            {
                int depth = 0;
                int limit = Math.Min(s.Length, i + MaxTypeArgumentLength);
                for (; i < limit; i++)
                {
                    char c = s[i];
                    if (c == '<')
                    {
                        depth++;
                    }
                    else if (c == '>' && --depth == 0)
                    {
                        i = SkipSpaces(i + 1);
                        break;
                    }
                    else if (!(char.IsLetterOrDigit(c) || c is '_' or '.' or ',' or ' ' or '?' or '[' or ']' or '(' or ')' or ':'))
                    {
                        return false;
                    }
                }

                if (depth != 0)
                {
                    return false;
                }
            }

            return i < s.Length && s[i] == '(';
        }

        private int SkipSpaces(int i)
        {
            while (i < s.Length && s[i] is ' ' or '\t')
            {
                i++;
            }

            return i;
        }

        /// <summary>The next non-whitespace character after the current position (or '\0'), and the one after it.</summary>
        private char NextSignificant(out char after)
        {
            int i = pos;
            while (i < s.Length && char.IsWhiteSpace(s[i]))
            {
                i++;
            }

            after = i + 1 < s.Length ? s[i + 1] : '\0';
            return i < s.Length ? s[i] : '\0';
        }

        private void ScanNumber()
        {
            if (s[pos] == '0' && Peek(1) is 'x' or 'X' or 'b' or 'B')
            {
                pos += 2;
                while (pos < s.Length && (char.IsAsciiHexDigit(s[pos]) || s[pos] == '_'))
                {
                    pos++;
                }
            }
            else
            {
                SkipDigits();
                if (Peek(0) == '.' && char.IsAsciiDigit(Peek(1)))
                {
                    pos++;
                    SkipDigits();
                }

                if (Peek(0) is 'e' or 'E')
                {
                    int i = Peek(1) is '+' or '-' ? pos + 2 : pos + 1;
                    if (i < s.Length && char.IsAsciiDigit(s[i]))
                    {
                        pos = i;
                        SkipDigits();
                    }
                }
            }

            while (Peek(0) is 'u' or 'U' or 'l' or 'L' or 'f' or 'F' or 'd' or 'D' or 'm' or 'M')
            {
                pos++;
            }

            Emit(TokenKind.Number, pos);
        }

        private void SkipDigits()
        {
            while (pos < s.Length && (char.IsAsciiDigit(s[pos]) || s[pos] == '_'))
            {
                pos++;
            }
        }

        /// <summary>A char literal: <c>'a'</c>, <c>'\''</c>, <c>'A'</c>. A lone quote stays plain.</summary>
        private bool TryScanChar()
        {
            int i = pos + 1 < s.Length && s[pos + 1] == '\\' ? pos + 3 : pos + 2;
            int limit = Math.Min(s.Length, i + 10);
            for (; i < limit && s[i] != '\n'; i++)
            {
                if (s[i] == '\'')
                {
                    pos = i + 1;
                    Emit(TokenKind.String, pos);
                    return true;
                }
            }

            return false;
        }

        /// <summary>Scans a string literal of any form starting here, or returns false if there is none.</summary>
        private bool TryScanString()
        {
            int i = pos;
            int dollars = 0;
            bool verbatim = false;
            if (s[i] == '@')
            {
                verbatim = true;
                i++;
                if (i < s.Length && s[i] == '$')
                {
                    dollars = 1;
                    i++;
                }
            }
            else
            {
                while (i < s.Length && s[i] == '$')
                {
                    dollars++;
                    i++;
                }

                if (i < s.Length && s[i] == '@')
                {
                    verbatim = true;
                    i++;
                }
            }

            if (i >= s.Length || s[i] != '"')
            {
                return false;
            }

            int quotes = 0;
            while (i + quotes < s.Length && s[i + quotes] == '"')
            {
                quotes++;
            }

            nesting++;
            bool holes = dollars > 0 && nesting <= MaxNesting;
            if (!verbatim && quotes >= 3)
            {
                pos = i + quotes;
                ScanRawContent(quotes, holes ? dollars : 0);
            }
            else
            {
                pos = i + 1;
                ScanQuotedContent(verbatim, holes);
            }

            nesting--;
            return true;
        }

        /// <summary>The rest of a regular or verbatim string, after its opening quote.</summary>
        private void ScanQuotedContent(bool verbatim, bool holes)
        {
            while (pos < s.Length)
            {
                char c = s[pos];
                if (c == '"')
                {
                    if (verbatim && Peek(1) == '"')
                    {
                        pos += 2;
                        continue;
                    }

                    pos++;
                    break;
                }

                if (!verbatim && c == '\n')
                {
                    break;
                }

                if (holes && c is '{' or '}' && Peek(1) == c)
                {
                    pos += 2;
                }
                else if (holes && c == '{')
                {
                    Emit(TokenKind.String, pos);
                    ScanHole(1, verbatim ? '\0' : '\n');
                }
                else
                {
                    pos += !verbatim && c == '\\' && pos + 1 < s.Length && s[pos + 1] != '\n' ? 2 : 1;
                }
            }

            Emit(TokenKind.String, pos);
        }

        /// <summary>
        /// The rest of a raw string, after its <paramref name="quotes"/> opening quotes; with <paramref name="dollars"/>
        /// above zero, that many braces open a hole (any extra braces before them are text).
        /// </summary>
        private void ScanRawContent(int quotes, int dollars)
        {
            while (pos < s.Length)
            {
                int run = Run(pos, '"');
                if (run >= quotes)
                {
                    pos += run;
                    break;
                }

                if (run > 0)
                {
                    pos += run;
                    continue;
                }

                int braces = dollars > 0 ? Run(pos, '{') : 0;
                if (braces >= dollars && braces > 0)
                {
                    pos += braces - dollars;
                    Emit(TokenKind.String, pos);
                    ScanHole(dollars, '\0');
                }
                else
                {
                    pos += Math.Max(braces, 1);
                }
            }

            Emit(TokenKind.String, pos);
        }

        /// <summary>An interpolation hole: its opening braces, code, an optional format clause and its closing braces.</summary>
        private void ScanHole(int braces, char formatEnd)
        {
            pos += braces;
            Emit(TokenKind.Plain, pos);
            Significant('{', null);
            ScanCode(inHole: true);
            if (Peek(0) == ':')
            {
                pos++;
                Emit(TokenKind.Plain, pos);
                while (pos < s.Length && s[pos] is not ('}' or '"') && s[pos] != formatEnd)
                {
                    pos++;
                }

                Emit(TokenKind.String, pos);
            }

            int close = Math.Min(Run(pos, '}'), braces);
            pos += close;
            Emit(TokenKind.Plain, pos);
        }

        private int Run(int i, char c)
        {
            int start = i;
            while (i < s.Length && s[i] == c)
            {
                i++;
            }

            return i - start;
        }

        private char Peek(int offset) => pos + offset < s.Length ? s[pos + offset] : '\0';

        private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';

        /// <summary>Adds the text from the end of the last token to <paramref name="end"/> as one token of <paramref name="kind"/>.</summary>
        private void Emit(TokenKind kind, int end)
        {
            if (end <= emitted)
            {
                return;
            }

            if (runs.Count > 0 && runs[^1].Kind == kind)
            {
                runs[^1] = (kind, runs[^1].Start, end);
            }
            else
            {
                runs.Add((kind, emitted, end));
            }

            emitted = end;
        }
    }
}
