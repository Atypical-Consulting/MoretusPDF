namespace MoretusPDF.Demo.Documents.Invoices;

/// <summary>
/// The Factur-X part of the XMP packet, set as <c>DocumentMetadata.XmpExtension</c>: the <c>pdfaExtension</c> schema
/// description PDF/A requires for the custom <c>fx:</c> namespace, then the <c>fx:</c> properties that tell a reader
/// which embedded file is the invoice and which Factur-X profile it follows.
/// </summary>
public static class FacturXMetadata
{
    /// <summary>The Factur-X XMP namespace, bound to the <c>fx</c> prefix.</summary>
    public const string NamespaceUri = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#";

    /// <summary><c>fx:DocumentType</c>: the hybrid document is an invoice.</summary>
    public const string DocumentType = "INVOICE";

    /// <summary><c>fx:DocumentFileName</c>: the name of the embedded XML, which is also its attachment key.</summary>
    public const string DocumentFileName = "factur-x.xml";

    /// <summary><c>fx:Version</c>: the version of the Factur-X XMP schema.</summary>
    public const string Version = "1.0";

    /// <summary><c>fx:ConformanceLevel</c>: the profile of the embedded XML.</summary>
    public const string ConformanceLevel = "BASIC";

    /// <summary>The two <c>rdf:Description</c> elements appended to the XMP packet.</summary>
    public const string Xmp = $"""
        <rdf:Description rdf:about="" xmlns:pdfaExtension="http://www.aiim.org/pdfa/ns/extension/" xmlns:pdfaSchema="http://www.aiim.org/pdfa/ns/schema#" xmlns:pdfaProperty="http://www.aiim.org/pdfa/ns/property#">
          <pdfaExtension:schemas>
            <rdf:Bag>
              <rdf:li rdf:parseType="Resource">
                <pdfaSchema:schema>Factur-X PDFA Extension Schema</pdfaSchema:schema>
                <pdfaSchema:namespaceURI>{NamespaceUri}</pdfaSchema:namespaceURI>
                <pdfaSchema:prefix>fx</pdfaSchema:prefix>
                <pdfaSchema:property>
                  <rdf:Seq>
                    <rdf:li rdf:parseType="Resource">
                      <pdfaProperty:name>DocumentFileName</pdfaProperty:name>
                      <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                      <pdfaProperty:category>external</pdfaProperty:category>
                      <pdfaProperty:description>The name of the embedded XML document</pdfaProperty:description>
                    </rdf:li>
                    <rdf:li rdf:parseType="Resource">
                      <pdfaProperty:name>DocumentType</pdfaProperty:name>
                      <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                      <pdfaProperty:category>external</pdfaProperty:category>
                      <pdfaProperty:description>The type of the hybrid document in capital letters, e.g. INVOICE or ORDER</pdfaProperty:description>
                    </rdf:li>
                    <rdf:li rdf:parseType="Resource">
                      <pdfaProperty:name>Version</pdfaProperty:name>
                      <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                      <pdfaProperty:category>external</pdfaProperty:category>
                      <pdfaProperty:description>The actual version of the standard applying to the embedded XML document</pdfaProperty:description>
                    </rdf:li>
                    <rdf:li rdf:parseType="Resource">
                      <pdfaProperty:name>ConformanceLevel</pdfaProperty:name>
                      <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                      <pdfaProperty:category>external</pdfaProperty:category>
                      <pdfaProperty:description>The conformance level of the embedded XML document</pdfaProperty:description>
                    </rdf:li>
                  </rdf:Seq>
                </pdfaSchema:property>
              </rdf:li>
            </rdf:Bag>
          </pdfaExtension:schemas>
        </rdf:Description>
        <rdf:Description rdf:about="" xmlns:fx="{NamespaceUri}">
          <fx:DocumentType>{DocumentType}</fx:DocumentType>
          <fx:DocumentFileName>{DocumentFileName}</fx:DocumentFileName>
          <fx:Version>{Version}</fx:Version>
          <fx:ConformanceLevel>{ConformanceLevel}</fx:ConformanceLevel>
        </rdf:Description>
        """;
}
