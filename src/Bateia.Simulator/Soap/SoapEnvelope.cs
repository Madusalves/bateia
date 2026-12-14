using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Bateia.Simulator.Soap;

public enum SoapVersion
{
    /// <summary>SOAP 1.1 (text/xml), used in the note's examples.</summary>
    Soap11,

    /// <summary>SOAP 1.2 (application/soap+xml), used by Unimake.DFe.</summary>
    Soap12,
}

/// <summary>Reads and writes the SOAP envelope of NFeDistribuicaoDFe. Answers in the same SOAP version it was called with.</summary>
public static class SoapEnvelope
{
    public static readonly XNamespace Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";
    public static readonly XNamespace Soap12 = "http://www.w3.org/2003/05/soap-envelope";
    public static readonly XNamespace Wsdl = "http://www.portalfiscal.inf.br/nfe/wsdl/NFeDistribuicaoDFe";

    // No DTDs and no external resolution: the body comes from the network.
    private static readonly XmlReaderSettings ReaderSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
    };

    private static readonly XmlWriterSettings WriterSettings = new()
    {
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        Indent = false,
    };

    public static string ContentType(SoapVersion version) => version == SoapVersion.Soap11
        ? "text/xml; charset=utf-8"
        : "application/soap+xml; charset=utf-8";

    /// <summary>Best guess when the body cannot be read (e.g. too large): SOAP 1.1 only if the client sent text/xml.</summary>
    public static SoapVersion GuessFromContentType(string? contentType) =>
        contentType?.StartsWith("text/xml", StringComparison.OrdinalIgnoreCase) == true ? SoapVersion.Soap11 : SoapVersion.Soap12;

    /// <summary>Parses the envelope and finds the element named <paramref name="payloadName"/> anywhere in the Body.</summary>
    /// <returns>False when the body is not a SOAP envelope. <paramref name="payload"/> is null when the envelope has no such element.</returns>
    public static bool TryRead(byte[] body, XName payloadName, out SoapVersion version, out XElement? payload)
    {
        ArgumentNullException.ThrowIfNull(body);

        version = SoapVersion.Soap12;
        payload = null;

        XDocument document;
        try
        {
            using var stream = new MemoryStream(body, writable: false);
            using var reader = XmlReader.Create(stream, ReaderSettings);
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return false;
        }

        var root = document.Root;
        if (root?.Name == Soap12 + "Envelope")
        {
            version = SoapVersion.Soap12;
        }
        else if (root?.Name == Soap11 + "Envelope")
        {
            version = SoapVersion.Soap11;
        }
        else
        {
            return false;
        }

        var soapBody = root.Element(root.Name.Namespace + "Body");
        if (soapBody is null)
        {
            return false;
        }

        payload = soapBody.Descendants(payloadName).FirstOrDefault();
        return true;
    }

    /// <summary>Wraps retDistDFeInt in nfeDistDFeInteresseResponse/nfeDistDFeInteresseResult, as the real service does.</summary>
    public static byte[] WriteResponse(SoapVersion version, XElement result)
    {
        var content = new XElement(Wsdl + "nfeDistDFeInteresseResponse",
            new XElement(Wsdl + "nfeDistDFeInteresseResult", result));

        return Write(version, content);
    }

    public static byte[] WriteFault(SoapVersion version, string reason)
    {
        XElement fault = version == SoapVersion.Soap12
            ? new XElement(Soap12 + "Fault",
                new XElement(Soap12 + "Code", new XElement(Soap12 + "Value", "soap:Sender")),
                new XElement(Soap12 + "Reason", new XElement(Soap12 + "Text", new XAttribute(XNamespace.Xml + "lang", "en"), reason)))
            : new XElement(Soap11 + "Fault",
                new XElement("faultcode", "soap:Client"),
                new XElement("faultstring", reason));

        return Write(version, fault);
    }

    private static byte[] Write(SoapVersion version, XElement content)
    {
        var ns = version == SoapVersion.Soap12 ? Soap12 : Soap11;
        var envelope = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement(ns + "Envelope",
                new XAttribute(XNamespace.Xmlns + "soap", ns.NamespaceName),
                new XElement(ns + "Body", content)));

        using var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, WriterSettings))
        {
            envelope.Save(writer);
        }

        return buffer.ToArray();
    }
}
