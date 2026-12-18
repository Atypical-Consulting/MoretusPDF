using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Samples;

/// <summary>A gallery sample: one document that shows one MoretusPDF feature.</summary>
public interface ISample
{
    /// <summary>Stable, URL-friendly identifier, e.g. "report-with-toc".</summary>
    string Id { get; }

    string Title { get; }

    /// <summary>One or two sentences for the gallery card.</summary>
    string Description { get; }

    /// <summary>The MoretusPDF API the sample showcases, e.g. "Section · SectionLink · page numbers".</summary>
    string Feature { get; }

    /// <summary>A new document; generating it twice gives the same bytes.</summary>
    IDocument Create();
}
