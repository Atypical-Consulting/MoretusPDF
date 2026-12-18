namespace MoretusPDF.Demo.Services;

/// <summary>Log messages written to the browser console. The UI shows friendly text; the details go here.</summary>
public static partial class AppLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Generating the {What} failed.")]
    public static partial void GenerationFailed(ILogger logger, Exception exception, string what);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "The saved invoice draft could not be restored and was discarded.")]
    public static partial void DraftDiscarded(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Reading the file {FileName} failed.")]
    public static partial void FileReadFailed(ILogger logger, Exception exception, string fileName);

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "Generated {What}: {Pages} page(s), {Size} bytes in {Milliseconds} ms.")]
    public static partial void Generated(ILogger logger, string what, int pages, long size, double milliseconds);

    [LoggerMessage(EventId = 5, Level = LogLevel.Error, Message = "Downloading or registering the PDF fonts failed.")]
    public static partial void FontsFailed(ILogger logger, Exception exception);
}
