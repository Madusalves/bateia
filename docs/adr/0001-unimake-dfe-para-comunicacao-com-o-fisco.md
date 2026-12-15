# ADR 0001: Unimake.DFe para a comunicação com o fisco

- **Status:** aceito
- **Data:** 14/12/2026
- **Versão avaliada:** `Unimake.DFe` 20261212.1044.38

## Contexto

O coletor precisa consumir serviços do fisco que exigem SOAP 1.2 (NF-e e CT-e), REST (NFS-e pelo ADN), autenticação mútua TLS com certificado A1 e, para eventos como a Ciência da Operação, assinatura XML. Implementar esse transporte e a assinatura à mão é caro e arriscado; a regra do projeto é usar uma biblioteca aberta, encapsulada atrás de `IDfeDistributionClient` no Core.

Requisitos para a biblioteca:

1. Licença compatível com MIT.
2. Funcionar no .NET 10, inclusive em Linux (container).
3. Cobrir a Distribuição DF-e de NF-e e CT-e e a distribuição da NFS-e Nacional (ADN).
4. Permitir apontar para uma URL própria, para usar o simulador nos testes e na demonstração.
5. Aceitar o certificado já carregado em memória (`X509Certificate2`), sem exigir caminho de arquivo nem repositório do sistema.
6. Manutenção ativa e suporte ao CNPJ alfanumérico (NT Conjunta 2025.001).

## Decisão

Usar **Unimake.DFe**, isolada no projeto `Bateia.Infra`, como implementação de `IDfeDistributionClient`.

Ela foi escolhida em vez do Zeus (ZeusAutomacao/DFe.NET) por cobrir mais documentos e serviços em uma única biblioteca, incluindo a distribuição da NFS-e Nacional.

## Verificação

Leitura do código-fonte no GitHub e um spike descartável (console app .NET 10 chamando um servidor HTTP local com dados fictícios).

| Requisito | Resultado |
| --- | --- |
| Licença | MIT no repositório `Unimake/DFe`. O `.nuspec` do pacote não declara licença. |
| .NET 10 / Linux | Pacote `netstandard2.0`; funcionou no .NET 10. O transporte SOAP usa `HttpWebRequest` (obsoleto, mas funcional). `WinHttpHandler` só é usado no transporte REST quando o sistema é Windows. |
| Cobertura | `NFe.DistribuicaoDFe`, `CTe.DistribuicaoDFe` e `NFSe.ConsultarDistribuicaoNFSeNSU`. Testes próprios com CNPJ alfanumérico. |
| URL própria | Sim. O construtor do serviço carrega as URLs de um XML embutido; sobrescrever `Configuracao.WebEnderecoHomologacao`/`WebEnderecoProducao` **depois do construtor e antes de `Executar()`** faz a chamada ir para a URL informada. |
| Certificado em memória | Sim: `Configuracao.CertificadoDigital` aceita `X509Certificate2`. Para o simulador, `UsaCertificadoDigital = false` dispensa o certificado. |
| Manutenção | Publicações quase diárias no NuGet; versões numeradas por data (`AAAAMMDD.HHMM.SS`). |

Requisição capturada no spike, que o simulador deve aceitar:

```http
POST /NFeDistribuicaoDFe/NFeDistribuicaoDFe.asmx
Content-Type: application/soap+xml; charset=utf-8;
SOAPAction: http://www.portalfiscal.inf.br/nfe/wsdl/NFeDistribuicaoDFe/nfeDistDFeInteresse
```

```xml
<soap:Envelope xmlns:soap="http://www.w3.org/2003/05/soap-envelope"
               xmlns:nfed="http://www.portalfiscal.inf.br/nfe/wsdl/NFeDistribuicaoDFe">
  <soap:Header/>
  <soap:Body>
    <nfed:nfeDistDFeInteresse>
      <nfed:nfeDadosMsg>
        <distDFeInt versao="1.35" xmlns="http://www.portalfiscal.inf.br/nfe">
          <tpAmb>2</tpAmb><cUFAutor>35</cUFAutor><CNPJ>11222333000181</CNPJ>
          <distNSU><ultNSU>000000000000000</ultNSU></distNSU>
        </distDFeInt>
      </nfed:nfeDadosMsg>
    </nfed:nfeDistDFeInteresse>
  </soap:Body>
</soap:Envelope>
```

A resposta `retDistDFeInt` dentro de `nfeDistDFeInteresseResponse/nfeDistDFeInteresseResult` foi lida corretamente, com o `docZip` já descompactado em `ConteudoXML`.

## Consequências

### Positivas

- SOAP, mTLS, assinatura e schemas ficam a cargo da biblioteca.
- Um único fornecedor para NF-e, CT-e e NFS-e Nacional.
- O simulador pode ser exercitado pelo mesmo caminho de código usado em produção, só trocando a URL.

### Negativas e mitigações

1. **Validação do certificado do servidor desligada globalmente (transporte SOAP).** A cada chamada SOAP, a biblioteca define `ServicePointManager.ServerCertificateValidationCallback` para aceitar qualquer certificado e habilita TLS 1.0 e 1.1 em `ServicePointManager.SecurityProtocol`. Isso vale para todo `HttpWebRequest` do processo e foi confirmado no spike. O certificado A1 do cliente não é exposto (a chave privada não sai no handshake), mas o servidor do fisco não é autenticado.
   - O código do bateia usa apenas `HttpClient`, que não é afetado por `ServicePointManager`; as demais chamadas (Calculadora, ADN via `HttpClientHandler`) continuam validando o certificado.
   - Nenhum código do bateia deve usar `HttpWebRequest`.
   - Na etapa de processamento, validar as assinaturas XML dos documentos completos (`procNFe` e eventos), que não dependem do TLS.
   - Abrir uma issue no repositório da Unimake propondo que a validação seja configurável.
2. **API síncrona e sem `CancellationToken`.** `Executar()` bloqueia a thread. O adaptador roda a chamada fora da thread do chamador e limita o tempo com `Configuracao.TimeOutWebServiceConnect`; o cancelamento só é respeitado antes e depois da chamada. O coletor faz uma chamada por vez, então o custo é pequeno.
3. **Configuração mutável e dependente de ordem.** A URL precisa ser sobrescrita depois do construtor. O adaptador concentra essa sequência e cria uma `Configuracao` nova por chamada; um teste de integração contra o simulador protege o comportamento em atualizações da biblioteca.
4. **Erros de parse silenciados.** As listas tipadas (`ResNFes`, `ProcNFes`...) engolem exceções de desserialização. O adaptador usa o XML bruto de `Result.LoteDistDFeInt.DocZip[].ConteudoXML`, que é o que o coletor precisa gravar; o parse é responsabilidade do bateia.
5. **XML da requisição enviado ao `Trace`.** A biblioteca chama `Trace.WriteLine` com o XML enviado (contém o CNPJ). Não registrar listeners de `System.Diagnostics.Trace` em produção.
6. **Versões diárias.** A versão fica fixada em `Directory.Packages.props` e só é atualizada de forma deliberada, com os testes de integração passando.
7. **Cadeia ICP-Brasil no container.** O transporte REST valida o certificado do servidor com o repositório do sistema. Se o ADN usar certificado emitido pela ICP-Brasil, a imagem Docker precisará incluir essa cadeia. Verificar ao implementar a NFS-e.
8. **`cUFAutor` obrigatório.** A NT 2014.002 o lista como opcional (0-1), mas o schema 1.35, validado pela biblioteca antes do envio, o exige. A UF de cada CNPJ faz parte da configuração do coletor.

## Alternativas consideradas

- **Zeus (ZeusAutomacao/DFe.NET):** descartada por cobertura menor de documentos e serviços em relação às necessidades do projeto.
- **Implementação própria de SOAP, mTLS e assinatura:** descartada pela regra do projeto; custo alto e risco de erros sutis em assinatura e canonicalização XML.
