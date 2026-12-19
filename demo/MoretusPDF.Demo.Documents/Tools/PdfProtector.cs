using System.Text;
using MoretusPDF.Fluent;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>
/// The passwords and permissions of a protected PDF. A class, not a record: a record's <c>ToString</c> would print
/// the passwords, which must never reach a log.
/// </summary>
public sealed class ProtectOptions
{
    /// <summary>The password that opens the file. Empty: anyone can open it, and the restrictions apply.</summary>
    public string UserPassword { get; set; } = string.Empty;

    /// <summary>The password that lifts the restrictions. Empty: it is the open password.</summary>
    public string OwnerPassword { get; set; } = string.Empty;

    /// <summary>Printing, at full quality.</summary>
    public bool AllowPrinting { get; set; } = true;

    /// <summary>Copying text and images.</summary>
    public bool AllowContentExtraction { get; set; } = true;

    /// <summary>Adding or changing comments (annotations), and filling forms.</summary>
    public bool AllowAnnotation { get; set; } = true;

    /// <summary>Filling in form fields, even when comments are not allowed.</summary>
    public bool AllowFillingForms { get; set; } = true;

    /// <summary>Changing the content in ways the other permissions do not cover.</summary>
    public bool AllowModification { get; set; } = true;

    /// <summary>Inserting, rotating or deleting pages, and changing bookmarks.</summary>
    public bool AllowAssembly { get; set; } = true;

    /// <summary>The library's settings for these options.</summary>
    public DocumentOperation.Encryption256Bit ToEncryption() => new()
    {
        UserPassword = UserPassword,
        OwnerPassword = OwnerPassword,
        AllowPrinting = AllowPrinting,
        AllowContentExtraction = AllowContentExtraction,
        AllowAnnotation = AllowAnnotation,
        AllowFillingForms = AllowFillingForms,
        AllowModification = AllowModification,
        AllowAssembly = AllowAssembly,
    };
}

/// <summary>
/// Encrypts a PDF with AES-256 (revision 6 of the standard security handler) through
/// <see cref="DocumentOperation"/>: the file is rewritten with its pages, links and bookmarks, and the result is the
/// same bytes for the same input and options. The source must not be encrypted already.
/// </summary>
public static class PdfProtector
{
    /// <summary>Encrypts <paramref name="pdf"/> with the passwords and permissions of <paramref name="options"/>.</summary>
    /// <exception cref="PdfInspectException">The file cannot be read, or is password-protected already.</exception>
    /// <exception cref="ArgumentException">Both passwords are empty.</exception>
    /// <exception cref="NotSupportedException">A password is not ASCII and this runtime cannot normalise it.</exception>
    public static byte[] Protect(byte[] pdf, ProtectOptions options)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(options);
        // Read first: it reports an unreadable or protected file in words, which the rewrite would only fail on.
        _ = PdfInspector.Inspect(pdf);
        try
        {
            return DocumentOperation.FromBinaryData(pdf).Encrypt(options.ToEncryption()).Save();
        }
        catch (InvalidDataException exception)
        {
            throw new PdfInspectException(exception.Message, exception);
        }
    }

    /// <summary>What the protected file does, in one sentence: how it opens and what it does not allow.</summary>
    public static string Describe(ProtectOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> denied = [];
        AddUnless(options.AllowPrinting, "printing");
        AddUnless(options.AllowContentExtraction, "copying");
        AddUnless(options.AllowAnnotation, "comments");
        AddUnless(options.AllowFillingForms, "form filling");
        AddUnless(options.AllowModification, "editing");
        AddUnless(options.AllowAssembly, "page changes");
        string opens = (options.UserPassword.Length > 0, options.OwnerPassword.Length > 0 || denied.Count == 0) switch
        {
            (true, true) => "opens with the password",
            (true, false) => "opens with the password, which also lifts the restrictions (set an owner password to keep them)",
            _ => "opens without a password, and the owner password lifts the restrictions",
        };
        string permissions = denied.Count switch
        {
            0 => "everything is allowed",
            1 => $"{denied[0]} not allowed",
            _ => $"{string.Join(", ", denied[..^1])} and {denied[^1]} not allowed",
        };
        return $"Encrypted with AES-256; {opens}; {permissions}.";

        void AddUnless(bool allowed, string name)
        {
            if (!allowed)
            {
                denied.Add(name);
            }
        }
    }
}

/// <summary>
/// The C# that protects a file like <see cref="PdfProtector.Protect"/>. The passwords are read from environment
/// variables: the typed values never appear in the code, which a visitor may copy, paste or share.
/// </summary>
public static class ProtectCode
{
    /// <summary>The code for <paramref name="options"/>: its permissions, never its passwords.</summary>
    public static string Code(ProtectOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        StringBuilder code = new();
        code.AppendLine("using MoretusPDF.Fluent;");
        code.AppendLine();
        code.AppendLine("// The passwords come from the environment: keep them out of the source code.");
        code.AppendLine("byte[] pdf = File.ReadAllBytes(\"input.pdf\");");
        code.AppendLine("byte[] encrypted = DocumentOperation.FromBinaryData(pdf)");
        code.AppendLine("    .Encrypt(new DocumentOperation.Encryption256Bit");
        code.AppendLine("    {");
        if (options.UserPassword.Length > 0)
        {
            code.AppendLine("        UserPassword = Environment.GetEnvironmentVariable(\"PDF_USER_PASSWORD\") ?? \"\",");
        }
        else
        {
            code.AppendLine("        // No open password: anyone can open the file, and the restrictions apply.");
        }

        if (options.OwnerPassword.Length > 0)
        {
            code.AppendLine("        OwnerPassword = Environment.GetEnvironmentVariable(\"PDF_OWNER_PASSWORD\") ?? \"\",");
        }
        else
        {
            code.AppendLine("        // No owner password: the open password lifts the restrictions too.");
        }

        (string Name, bool Allowed)[] permissions =
        [
            ("AllowPrinting", options.AllowPrinting), ("AllowContentExtraction", options.AllowContentExtraction),
            ("AllowAnnotation", options.AllowAnnotation), ("AllowFillingForms", options.AllowFillingForms),
            ("AllowModification", options.AllowModification), ("AllowAssembly", options.AllowAssembly),
        ];
        bool any = false;
        foreach ((string name, bool allowed) in permissions)
        {
            if (!allowed)
            {
                code.AppendLine($"        {name} = false,");
                any = true;
            }
        }

        if (!any)
        {
            code.AppendLine("        // Every permission is allowed: the default.");
        }

        code.AppendLine("    })");
        code.AppendLine("    .Save();");
        code.AppendLine("File.WriteAllBytes(\"output.pdf\", encrypted);");
        return code.ToString();
    }
}
