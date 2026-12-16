namespace PdfBenchmarks;

/// <summary>Seeded sample content, identical for both libraries.</summary>
public static class SampleData
{
    private static readonly string[] Words =
    [
        "printing", "press", "Antwerp", "workshop", "type", "matrix", "folio", "proof", "margin", "ink",
        "plate", "quire", "colophon", "edition", "punch", "foundry", "sheet", "binding", "octavo", "imprint",
    ];

    public static IReadOnlyList<string> Paragraphs(int count)
    {
        Random random = new(42);
        return [.. Enumerable.Range(0, count).Select(_ =>
            string.Join(' ', Enumerable.Range(0, random.Next(60, 140)).Select(_ => Words[random.Next(Words.Length)])) + ".")];
    }

    public static IReadOnlyList<InvoiceLine> Lines(int count)
    {
        Random random = new(7);
        return [.. Enumerable.Range(1, count).Select(i =>
            new InvoiceLine(i, $"{Words[random.Next(Words.Length)]} {Words[random.Next(Words.Length)]}", random.Next(1, 20), random.Next(100, 100_000) / 100m))];
    }
}

public sealed record InvoiceLine(int Number, string Item, int Quantity, decimal Price);
