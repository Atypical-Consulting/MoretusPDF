namespace MoretusPDF.Svg;

/// <summary>One declaration of a style sheet rule: a property, its value, and whether it is !important.</summary>
internal readonly record struct SvgDeclaration(string Name, string Value, bool Important);

/// <summary>
/// The style elements of an SVG document. Selectors are limited to element, class and id
/// selectors and their combinations (<c>rect.a#b</c>), in comma-separated lists; anything else
/// (combinators, attribute selectors, pseudo-classes, the universal selector, at-rules) throws
/// <see cref="NotSupportedException"/> naming it. Matched declarations are recorded on each element
/// in cascade order (specificity, then source order); <see cref="SvgRenderer.Declarations"/> puts
/// them between the presentation attributes and the inline style, and !important ones after both.
/// </summary>
internal static class SvgStyleSheet
{
    /// <summary>Most selectors the style elements of one drawing may hold.</summary>
    public const int MaxSelectors = 10_000;

    /// <summary>Most selector and element pairs one drawing may compare.</summary>
    public const int MaxMatches = 1_000_000;

    /// <summary>A compound selector: an element name, classes and ids, all optional but not all absent.</summary>
    private sealed record Selector(string? Element, string[] Classes, string[] Ids, int Specificity, SvgDeclaration[] Declarations);

    /// <summary>Reads every style element of the document and records the declarations of the rules each element matches on it.</summary>
    public static void Apply(SvgNode root)
    {
        List<Selector> selectors = [];
        Visit(root, node =>
        {
            if (node.IsSvg && node.Name == "style")
            {
                try
                {
                    Read(node, selectors);
                }
                catch (InvalidDataException error) when (!SvgNode.Blames(error))
                {
                    throw node.Blame(error);
                }
            }
        });

        if (selectors.Count == 0)
        {
            return;
        }

        // Cascade order: specificity, then source order (the sort is stable). Each selector is filed
        // under its id, else its first class, else its element name.
        Selector[] ordered = [.. selectors.OrderBy(selector => selector.Specificity)];
        Dictionary<string, List<int>> byId = new(StringComparer.Ordinal);
        Dictionary<string, List<int>> byClass = new(StringComparer.Ordinal);
        Dictionary<string, List<int>> byElement = new(StringComparer.Ordinal);
        for (int i = 0; i < ordered.Length; i++)
        {
            Selector selector = ordered[i];
            (Dictionary<string, List<int>> index, string key) = selector.Ids.Length > 0 ? (byId, selector.Ids[0])
                : selector.Classes.Length > 0 ? (byClass, selector.Classes[0])
                : (byElement, selector.Element!);
            if (!index.TryGetValue(key, out List<int>? list))
            {
                index.Add(key, list = []);
            }

            list.Add(i);
        }

        long matches = 0;
        List<int> candidates = [];
        Visit(root, node =>
        {
            if (!node.IsSvg || node.Text is not null)
            {
                return;
            }

            string? id = node.Attribute("id");
            string[] classes = node.Attribute("class") is string names
                ? [.. names.Split([' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal)]
                : [];
            candidates.Clear();
            if (id is not null && byId.TryGetValue(id, out List<int>? withId))
            {
                candidates.AddRange(withId);
            }

            foreach (string name in classes)
            {
                if (byClass.TryGetValue(name, out List<int>? withClass))
                {
                    candidates.AddRange(withClass);
                }
            }

            if (byElement.TryGetValue(node.Name, out List<int>? withElement))
            {
                candidates.AddRange(withElement);
            }

            matches += candidates.Count;
            if (matches > MaxMatches)
            {
                throw new InvalidDataException($"SVG style sheet compares more than {MaxMatches} selectors with elements.");
            }

            candidates.Sort();
            foreach (int index in candidates)
            {
                Selector selector = ordered[index];
                if ((selector.Element is null || selector.Element == node.Name)
                    && selector.Ids.All(wanted => wanted == id)
                    && selector.Classes.All(wanted => classes.Contains(wanted, StringComparer.Ordinal)))
                {
                    (node.Sheet ??= []).AddRange(selector.Declarations);
                }
            }
        });
    }

    private static void Visit(SvgNode node, Action<SvgNode> action)
    {
        action(node);
        foreach (SvgNode child in node.Children)
        {
            Visit(child, action);
        }
    }

    /// <summary>Parses one style element's rules into <paramref name="selectors"/>.</summary>
    private static void Read(SvgNode style, List<Selector> selectors)
    {
        if (style.Attribute("type") is string type && type.Trim() is not ("" or "text/css"))
        {
            throw new NotSupportedException($"SVG <style type=\"{type}\"> is not supported; only text/css is.");
        }

        if (style.Attribute("media") is string media && media.Trim() is not ("" or "all" or "screen"))
        {
            throw new NotSupportedException($"SVG <style media=\"{media}\"> is not supported.");
        }

        string css = WithoutComments(string.Concat(style.Children.Select(child => child.Text)));
        int position = 0;
        while (true)
        {
            while (position < css.Length && (char.IsWhiteSpace(css[position]) || Starts(css, position, "<!--") || Starts(css, position, "-->")))
            {
                position += char.IsWhiteSpace(css[position]) ? 1 : Starts(css, position, "<!--") ? 4 : 3;
            }

            if (position >= css.Length)
            {
                return;
            }

            if (css[position] == '@')
            {
                int end = position + 1;
                while (end < css.Length && (char.IsLetterOrDigit(css[end]) || css[end] == '-'))
                {
                    end++;
                }

                throw new NotSupportedException($"SVG <style> at-rule {css[position..end]} is not supported.");
            }

            int open = css.AsSpan(position).IndexOf('{') is int brace and >= 0 ? position + brace : -1;
            int close = open >= 0 && css.AsSpan(open).IndexOf('}') is int closing and >= 0 ? open + closing : -1;
            string selectorText = (open < 0 ? css[position..] : css[position..open]).Trim();
            if (open < 0)
            {
                throw new InvalidDataException($"SVG <style> sheet has no '{{' after '{selectorText}'.");
            }

            if (close < 0)
            {
                throw new InvalidDataException($"SVG <style> sheet has a '{{' after '{selectorText}' that is never closed.");
            }

            string block = css[(open + 1)..close];
            if (block.Contains('{', StringComparison.Ordinal))
            {
                throw new InvalidDataException($"SVG <style> sheet nests a '{{' in the block of '{selectorText}'.");
            }

            SvgDeclaration[] declarations = Declarations(block);
            foreach (string part in selectorText.Split(','))
            {
                selectors.Add(Parse(part.Trim(), declarations));
                if (selectors.Count > MaxSelectors)
                {
                    throw new InvalidDataException($"SVG style sheets have more than {MaxSelectors} selectors.");
                }
            }

            position = close + 1;
        }
    }

    private static bool Starts(string text, int position, string value) => text.AsSpan(position).StartsWith(value, StringComparison.Ordinal);

    private static string WithoutComments(string css)
    {
        int start = css.IndexOf("/*", StringComparison.Ordinal);
        if (start < 0)
        {
            return css;
        }

        System.Text.StringBuilder text = new(css.Length);
        int at = 0;
        while (start >= 0)
        {
            _ = text.Append(css, at, start - at).Append(' ');
            int end = css.IndexOf("*/", start + 2, StringComparison.Ordinal);
            at = end < 0 ? css.Length : end + 2;
            start = at < css.Length ? css.IndexOf("/*", at, StringComparison.Ordinal) : -1;
        }

        return text.Append(css, at, css.Length - at).ToString();
    }

    /// <summary>The declarations of a block, or of an inline style attribute, in order.</summary>
    public static SvgDeclaration[] Declarations(string block)
    {
        List<SvgDeclaration> declarations = [];
        foreach (string declaration in block.Split(';'))
        {
            int colon = declaration.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            string value = declaration[(colon + 1)..].Trim();
            bool important = false;
            int bang = value.AsSpan().LastIndexOf('!');
            if (bang >= 0 && value[(bang + 1)..].Trim().Equals("important", StringComparison.OrdinalIgnoreCase))
            {
                important = true;
                value = value[..bang].Trim();
            }

            declarations.Add(new SvgDeclaration(declaration[..colon].Trim(), value, important));
        }

        return [.. declarations];
    }

    /// <summary>Parses a compound selector; anything beyond element, class and id selectors throws <see cref="NotSupportedException"/>.</summary>
    private static Selector Parse(string text, SvgDeclaration[] declarations)
    {
        // Geometry is read from attributes only: a sheet setting it would be silently ignored.
        foreach (SvgDeclaration declaration in declarations)
        {
            if (declaration.Name is "x" or "y" or "width" or "height" or "r" or "rx" or "ry" or "cx" or "cy" or "d" or "transform" or "points" or "x1" or "y1" or "x2" or "y2"
                or "dx" or "dy" or "rotate" or "textLength" or "lengthAdjust" or "fx" or "fy" or "fr")
            {
                throw new NotSupportedException($"SVG <style> property '{declaration.Name}' is not supported; give it as an attribute.");
            }
        }

        int position = 0;
        string? element = Identifier(text, ref position);
        List<string> classes = [];
        List<string> ids = [];
        while (position < text.Length && text[position] is '.' or '#')
        {
            char kind = text[position++];
            string? name = Identifier(text, ref position);
            if (name is null)
            {
                // A '.' or '#' with no name after it: not a selector this subset reads.
                position = -1;
                break;
            }

            (kind == '.' ? classes : ids).Add(name);
        }

        if (position < 0 || position < text.Length || (element is null && classes.Count == 0 && ids.Count == 0))
        {
            throw new NotSupportedException($"SVG <style> selector '{text}' is not supported: only element, class and id selectors and their combinations (rect.a#b) are.");
        }

        int specificity = (ids.Count * 10_000) + (classes.Count * 100) + (element is null ? 0 : 1);
        return new Selector(element, [.. classes], [.. ids], specificity, declarations);
    }

    private static string? Identifier(string text, ref int position)
    {
        int start = position;
        while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] is '-' or '_' || text[position] > 127))
        {
            position++;
        }

        return position > start ? text[start..position] : null;
    }
}
