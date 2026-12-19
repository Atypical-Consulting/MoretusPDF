using System.Globalization;
using System.Text;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Pdf;

/// <summary>XMP packet for PDF/A: the same values as the /Info dictionary, plus the PDF/A identification and the caller's DocumentMetadata.XmpExtension.</summary>
internal static class XmpMetadata
{
    public static byte[] Build(DocumentMetadata metadata, int part, string level)
    {
        (DateTimeOffset? created, DateTimeOffset? modified) = Dates(metadata);
        StringBuilder xmp = new();
        xmp.Append("<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n")
            .Append("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">\n<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">\n")
            .Append("<rdf:Description rdf:about=\"\" xmlns:pdfaid=\"http://www.aiim.org/pdfa/ns/id/\">")
            .Append(CultureInfo.InvariantCulture, $"<pdfaid:part>{part}</pdfaid:part><pdfaid:conformance>{Escape(level)}</pdfaid:conformance></rdf:Description>\n");

        if (!string.IsNullOrEmpty(metadata.Title) || !string.IsNullOrEmpty(metadata.Author) || !string.IsNullOrEmpty(metadata.Subject))
        {
            xmp.Append("<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\">");
            if (!string.IsNullOrEmpty(metadata.Title))
            {
                xmp.Append("<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">").Append(Escape(metadata.Title)).Append("</rdf:li></rdf:Alt></dc:title>");
            }

            if (!string.IsNullOrEmpty(metadata.Author))
            {
                xmp.Append("<dc:creator><rdf:Seq><rdf:li>").Append(Escape(metadata.Author)).Append("</rdf:li></rdf:Seq></dc:creator>");
            }

            if (!string.IsNullOrEmpty(metadata.Subject))
            {
                xmp.Append("<dc:description><rdf:Alt><rdf:li xml:lang=\"x-default\">").Append(Escape(metadata.Subject)).Append("</rdf:li></rdf:Alt></dc:description>");
            }

            xmp.Append("</rdf:Description>\n");
        }

        xmp.Append("<rdf:Description rdf:about=\"\" xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\">");
        if (!string.IsNullOrEmpty(metadata.Keywords))
        {
            xmp.Append("<pdf:Keywords>").Append(Escape(metadata.Keywords)).Append("</pdf:Keywords>");
        }

        if (!string.IsNullOrEmpty(metadata.Producer))
        {
            xmp.Append("<pdf:Producer>").Append(Escape(metadata.Producer)).Append("</pdf:Producer>");
        }

        xmp.Append("</rdf:Description>\n<rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\">");
        if (!string.IsNullOrEmpty(metadata.Creator))
        {
            xmp.Append("<xmp:CreatorTool>").Append(Escape(metadata.Creator)).Append("</xmp:CreatorTool>");
        }

        if (created is DateTimeOffset creation)
        {
            xmp.Append("<xmp:CreateDate>").Append(Iso(creation)).Append("</xmp:CreateDate>");
        }

        if (modified is DateTimeOffset modification)
        {
            xmp.Append("<xmp:ModifyDate>").Append(Iso(modification)).Append("</xmp:ModifyDate>");
        }

        xmp.Append("</rdf:Description>\n");

        // The caller's extension (validated before Compose: rdf:Description elements only) goes in verbatim, on its own lines.
        if (metadata.XmpExtension is { } extension)
        {
            xmp.Append(extension);
            if (extension.Length == 0 || extension[^1] != '\n')
            {
                xmp.Append('\n');
            }
        }

        xmp.Append("</rdf:RDF>\n</x:xmpmeta>\n<?xpacket end=\"w\"?>");
        return Encoding.UTF8.GetBytes(xmp.ToString());
    }

    /// <summary>The creation and modification instants, shared with the /Info dictionary so both always agree.</summary>
    public static (DateTimeOffset? Created, DateTimeOffset? Modified) Dates(DocumentMetadata metadata)
    {
        DateTimeOffset? created = metadata.CreationDate ?? metadata.TimeProvider?.GetUtcNow();
        return (created, metadata.ModifiedDate ?? created);
    }

    private static string Iso(DateTimeOffset value)
    {
        TimeSpan abs = value.Offset.Duration();
        string sign = value.Offset < TimeSpan.Zero ? "-" : "+";
        return string.Create(CultureInfo.InvariantCulture, $"{value:yyyy-MM-dd'T'HH:mm:ss}{sign}{abs.Hours:D2}:{abs.Minutes:D2}");
    }

    private static string Escape(string value)
    {
        StringBuilder builder = new(value.Length);
        foreach (char c in value)
        {
            switch (c)
            {
                case '&': builder.Append("&amp;"); break;
                case '<': builder.Append("&lt;"); break;
                case '>': builder.Append("&gt;"); break;
                case '"': builder.Append("&quot;"); break;
                case '\t' or '\n' or '\r': builder.Append(c); break;
                case < ' ': break; // not representable in XML 1.0
                default: builder.Append(c); break;
            }
        }

        return builder.ToString();
    }
}
