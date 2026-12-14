using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;
using Bateia.Simulator.Distribution;

namespace Bateia.Simulator.Tests.Distribution;

public class DistributionEndpointTests
{
    private static readonly XNamespace Nfe = "http://www.portalfiscal.inf.br/nfe";

    // The request Unimake.DFe sends (captured in docs/adr/0001). Fictitious CNPJ.
    private const string Soap12Request = """
        <?xml version="1.0" encoding="utf-8"?><soap:Envelope xmlns:soap="http://www.w3.org/2003/05/soap-envelope" xmlns:nfed="http://www.portalfiscal.inf.br/nfe/wsdl/NFeDistribuicaoDFe"><soap:Header/><soap:Body><nfed:nfeDistDFeInteresse><nfed:nfeDadosMsg><distDFeInt versao="1.35" xmlns="http://www.portalfiscal.inf.br/nfe"><tpAmb>2</tpAmb><cUFAutor>35</cUFAutor><CNPJ>11222333000181</CNPJ><distNSU><ultNSU>000000000000000</ultNSU></distNSU></distDFeInt></nfed:nfeDadosMsg></nfed:nfeDistDFeInteresse></soap:Body></soap:Envelope>
        """;

    // Example 1 of NT 2014.002 (SOAP 1.1), with a fictitious CNPJ.
    private const string Soap11Request = """
        <?xml version="1.0" encoding="UTF-8"?><soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><nfeDistDFeInteresse xmlns="http://www.portalfiscal.inf.br/nfe/wsdl/NFeDistribuicaoDFe"><nfeDadosMsg><distDFeInt xmlns="http://www.portalfiscal.inf.br/nfe" versao="1.01"><tpAmb>2</tpAmb><cUFAutor>29</cUFAutor><CNPJ>11222333000181</CNPJ><distNSU><ultNSU>000000000000000</ultNSU></distNSU></distDFeInt></nfeDadosMsg></nfeDistDFeInteresse></soap:Body></soap:Envelope>
        """;

    [Fact]
    public async Task Soap12_request_gets_a_soap12_answer_with_documents()
    {
        await using var host = await SimulatorHost.StartAsync();

        using var response = await PostAsync(host, Soap12Request, "application/soap+xml; charset=utf-8");
        var ret = await ReadRetDistDFeIntAsync(response, "http://www.w3.org/2003/05/soap-envelope");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/soap+xml");
        ret.Attribute("versao")!.Value.Should().Be("1.35");
        ret.Element(Nfe + "cStat")!.Value.Should().Be("138");
        ret.Element(Nfe + "ultNSU")!.Value.Should().Be("000000000000050");
        ret.Element(Nfe + "maxNSU")!.Value.Should().Be("000000000000120");
        ret.Element(Nfe + "loteDistDFeInt")!.Elements(Nfe + "docZip").Should().HaveCount(50);
    }

    [Fact]
    public async Task Soap11_request_gets_a_soap11_answer()
    {
        await using var host = await SimulatorHost.StartAsync();

        using var response = await PostAsync(host, Soap11Request, "text/xml; charset=utf-8");
        var ret = await ReadRetDistDFeIntAsync(response, "http://schemas.xmlsoap.org/soap/envelope/");

        response.Content.Headers.ContentType!.MediaType.Should().Be("text/xml");
        ret.Element(Nfe + "cStat")!.Value.Should().Be("138");
    }

    [Fact]
    public async Task Envelope_without_distDFeInt_is_a_schema_failure()
    {
        await using var host = await SimulatorHost.StartAsync();
        const string body = """<soap:Envelope xmlns:soap="http://www.w3.org/2003/05/soap-envelope"><soap:Body><other/></soap:Body></soap:Envelope>""";

        using var response = await PostAsync(host, body, "application/soap+xml");
        var ret = await ReadRetDistDFeIntAsync(response, "http://www.w3.org/2003/05/soap-envelope");

        ret.Element(Nfe + "cStat")!.Value.Should().Be(CStat.SchemaFailure.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Body_that_is_not_soap_gets_a_fault()
    {
        await using var host = await SimulatorHost.StartAsync();

        using var response = await PostAsync(host, "not xml", "application/soap+xml");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("Fault");
    }

    [Fact]
    public async Task Xml_with_a_dtd_is_refused()
    {
        await using var host = await SimulatorHost.StartAsync();
        const string body = """<?xml version="1.0"?><!DOCTYPE x [<!ENTITY e "boom">]><soap:Envelope xmlns:soap="http://www.w3.org/2003/05/soap-envelope"><soap:Body>&e;</soap:Body></soap:Envelope>""";

        using var response = await PostAsync(host, body, "application/soap+xml");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Oversized_body_is_rejected_with_214()
    {
        await using var host = await SimulatorHost.StartAsync(o => o.MaxRequestBytes = 1024);
        var body = Soap12Request.Replace("<soap:Header/>", $"<soap:Header>{new string('x', 2048)}</soap:Header>", StringComparison.Ordinal);

        using var response = await PostAsync(host, body, "application/soap+xml");
        var ret = await ReadRetDistDFeIntAsync(response, "http://www.w3.org/2003/05/soap-envelope");

        ret.Element(Nfe + "cStat")!.Value.Should().Be("214");
    }

    [Fact]
    public async Task Health_endpoint_answers()
    {
        await using var host = await SimulatorHost.StartAsync();
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task<HttpResponseMessage> PostAsync(SimulatorHost host, string body, string contentType)
    {
        using var client = new HttpClient();
        using var content = new StringContent(body, Encoding.UTF8);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return await client.PostAsync(host.DistributionUrl, content, TestContext.Current.CancellationToken);
    }

    private static async Task<XElement> ReadRetDistDFeIntAsync(HttpResponseMessage response, string soapNamespace)
    {
        var document = XDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        document.Root!.Name.Should().Be(XName.Get("Envelope", soapNamespace));
        return document.Descendants(Nfe + "retDistDFeInt").Single();
    }
}
