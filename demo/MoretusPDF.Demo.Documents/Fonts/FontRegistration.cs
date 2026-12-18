namespace MoretusPDF.Demo.Documents.Fonts;

/// <summary>
/// Registers a set of font files in two stages, core then extras, each at most once and in list order.
/// Every file of a stage is checked before the first one is registered, so a missing file registers nothing
/// and the stage can be retried. <see cref="DemoFonts"/> uses one instance with <c>FontManager</c>; the tests use
/// others with a recording callback, since <c>FontManager</c> is process-wide and cannot be reset.
/// </summary>
internal sealed class FontRegistration(IReadOnlyList<string> core, IReadOnlyList<string> extras, Action<byte[]> register)
{
    private readonly Lock gate = new();
    private bool coreRegistered;
    private bool extrasRegistered;

    public bool IsCoreRegistered
    {
        get
        {
            lock (gate)
            {
                return coreRegistered;
            }
        }
    }

    public bool AreExtrasRegistered
    {
        get
        {
            lock (gate)
            {
                return extrasRegistered;
            }
        }
    }

    /// <summary>Registers the core files; <see langword="false"/> when they already were.</summary>
    public bool RegisterCore(IReadOnlyDictionary<string, byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        lock (gate)
        {
            if (coreRegistered)
            {
                return false;
            }

            RegisterLocked(core, files);
            coreRegistered = true;
            return true;
        }
    }

    /// <summary>
    /// Registers the extra files after the core ones; <see langword="false"/> when they already were.
    /// Throws when the core files are not registered yet: they hold the default family, which must come first.
    /// </summary>
    public bool RegisterExtras(IReadOnlyDictionary<string, byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        lock (gate)
        {
            if (!coreRegistered)
            {
                throw new InvalidOperationException("Register the core fonts before the extra ones: the first family registered is the default one.");
            }

            if (extrasRegistered)
            {
                return false;
            }

            RegisterLocked(extras, files);
            extrasRegistered = true;
            return true;
        }
    }

    /// <summary>
    /// Registers every stage not registered yet, reading each file through <paramref name="load"/>. All the files
    /// needed are read before the first registration. Returns <see langword="true"/> when this call registered anything.
    /// </summary>
    public bool RegisterAll(Func<string, byte[]> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        lock (gate)
        {
            IReadOnlyList<string> coreNames = coreRegistered ? [] : core;
            IReadOnlyList<string> extraNames = extrasRegistered ? [] : extras;
            Dictionary<string, byte[]> files = coreNames.Concat(extraNames).ToDictionary(name => name, load, StringComparer.Ordinal);
            if (files.Count == 0)
            {
                return false;
            }

            Check([.. coreNames, .. extraNames], files);
            RegisterLocked(coreNames, files);
            coreRegistered = true;
            RegisterLocked(extraNames, files);
            extrasRegistered = true;
            return true;
        }
    }

    private void RegisterLocked(IReadOnlyList<string> names, IReadOnlyDictionary<string, byte[]> files)
    {
        Check(names, files);
        foreach (string name in names)
        {
            register(files[name]);
        }
    }

    private static void Check(IReadOnlyList<string> names, IReadOnlyDictionary<string, byte[]> files)
    {
        string[] missing = [.. names.Where(name => !files.TryGetValue(name, out byte[]? data) || data is not { Length: > 0 })];
        if (missing.Length > 0)
        {
            throw new ArgumentException($"Missing or empty font file(s): {string.Join(", ", missing)}.", nameof(files));
        }
    }
}
