namespace MoretusPDF.Drawing.Exceptions;

/// <summary>Thrown when content cannot be laid out, for example an element taller than an empty page.</summary>
public sealed class DocumentLayoutException : Exception
{
    /// <summary>Creates the exception.</summary>
    public DocumentLayoutException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public DocumentLayoutException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public DocumentLayoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Thrown when the layout tree is composed incorrectly, for example two children in one container.</summary>
public sealed class DocumentComposeException : Exception
{
    /// <summary>Creates the exception.</summary>
    public DocumentComposeException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public DocumentComposeException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public DocumentComposeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when content cannot be drawn, for example a character that no registered font has while
/// <see cref="Settings.CheckIfAllTextGlyphsAreAvailable"/> is on.
/// </summary>
public sealed class DocumentDrawingException : Exception
{
    /// <summary>Creates the exception.</summary>
    public DocumentDrawingException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public DocumentDrawingException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public DocumentDrawingException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
