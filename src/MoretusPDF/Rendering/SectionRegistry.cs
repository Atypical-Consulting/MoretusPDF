using System.Text;

namespace MoretusPDF.Rendering;

/// <summary>
/// The sections one layout pass drew: for each name, the first and last page it was drawn on and the
/// destination point (top-left of the content on its first page, in PDF user space).
/// </summary>
internal sealed class SectionRegistry
{
    private readonly Dictionary<string, (int First, int Last, float Left, float Top)> entries = new(StringComparer.Ordinal);

    public IEnumerable<string> Names => entries.Keys;

    public void Record(string name, int page, float left, float top)
    {
        entries[name] = entries.TryGetValue(name, out (int First, int Last, float Left, float Top) known)
            ? known with { Last = Math.Max(known.Last, page) }
            : (page, page, left, top);
    }

    public bool TryGet(string name, out (int First, int Last, float Left, float Top) entry) => entries.TryGetValue(name, out entry);

    /// <summary>True when <paramref name="other"/> holds the same sections over the same page ranges.</summary>
    public bool SameAs(SectionRegistry other)
    {
        if (entries.Count != other.entries.Count)
        {
            return false;
        }

        foreach ((string name, (int First, int Last, float Left, float Top) entry) in entries)
        {
            if (!other.entries.TryGetValue(name, out (int First, int Last, float Left, float Top) theirs) || entry.First != theirs.First || entry.Last != theirs.Last)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The bytes of a name as a PDF text string: the order a name tree must be sorted in.</summary>
    public static byte[] Encode(string name) => name.All(c => c is >= ' ' and < (char)0x7F)
        ? Encoding.ASCII.GetBytes(name)
        : [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(name)];
}
