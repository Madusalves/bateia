# bateia

**PT-BR** · [English](#english)

Captura, organização e auditoria de documentos fiscais eletrônicos, direto do fisco, rodando na sua própria máquina.

> [!WARNING]
> **Em desenvolvimento.** Ainda não captura notas reais. Veja o [status](#status).
<!-- separate alerts -->
> [!IMPORTANT]
> **Não é consultoria tributária.** O bateia aponta divergências e inconsistências; a interpretação e a decisão são sempre do contador responsável.

## O que faz

1. **Captura** as notas emitidas contra um CNPJ:
   - NF-e (e depois CT-e) pela Distribuição DF-e do Ambiente Nacional (`NFeDistribuicaoDFe`);
   - NFS-e pelo Ambiente de Dados Nacional (ADN) do Sistema Nacional NFS-e.
2. **Organiza** os XMLs: extrai os campos, deduplica pela chave de acesso e exporta CSV.
3. **Audita** os campos da reforma tributária (IBS/CBS/IS): presença do grupo, coerência entre CST e cClassTrib e recálculo pela [Calculadora de Tributos oficial da Receita Federal](https://github.com/ReceitaFederal/calculadora-rtc-regime-regular).
4. **Alerta** sobre certificado vencendo, CNPJ sem consulta bem-sucedida há mais de 24h, nota cancelada e divergência de IBS/CBS.

### Por que self-hosted

- **O certificado digital não sai da sua máquina.** Ele é carregado em runtime a partir de um caminho e de uma senha informados por variável de ambiente ou cofre de segredos; nunca é gravado em banco nem enviado a terceiros.
- **Os XMLs ficam com você.** Documentos fiscais contêm dados pessoais (LGPD).
- **Dá para testar sem certificado.** O projeto inclui um simulador do fisco com dados fictícios.

## Como funciona

```mermaid
flowchart LR
    subgraph Fisco
        AN["Ambiente Nacional<br/>NF-e / CT-e"]
        ADN["ADN<br/>NFS-e"]
    end
    SIM["Simulador<br/>(dados fictícios)"]

    W["Coletor<br/>um cursor por CNPJ + fonte"]
    DB[("XML bruto<br/>+ cursores de NSU")]
    P["Parse e<br/>deduplicação"]
    A["Auditor<br/>IBS/CBS"]
    CALC["Calculadora RTC<br/>(Receita Federal)"]
    API["API / CSV"]

    W -->|"consulta por NSU (mTLS)"| AN
    W -->|"consulta por NSU (mTLS)"| ADN
    W -.->|"desenvolvimento e testes"| SIM
    W -->|"mesma transação"| DB
    DB --> P
    P --> A
    A <-->|HTTP| CALC
    P --> API
    A --> API
```

- **Captura incremental por NSU.** Cada documento de interesse de um CNPJ recebe um número sequencial (NSU). O coletor guarda, para cada par (CNPJ, fonte), o último NSU recebido e pede apenas os seguintes.
- **Sem perda e sem duplicidade.** O XML bruto e o avanço do NSU são gravados na mesma transação. Se o processo cair no meio, a próxima execução repete a consulta a partir do NSU anterior.
- **Captura separada do processamento.** O coletor só baixa e guarda; o parse dos XMLs roda depois, de forma independente.
- **Uso responsável do serviço do fisco.** Quando não há documentos novos ou o fisco sinaliza consumo indevido, o cursor pausa por **no mínimo 1 hora**. Esse mínimo é imposto no domínio e não pode ser reduzido por configuração.
- **Logs sem dados sensíveis.** O CNPJ aparece mascarado (`11.***.***/0001-**`) e nenhum conteúdo de XML é registrado.
- **CNPJ alfanumérico.** CNPJ e chave de acesso já seguem a NT Conjunta 2025.001: os 12 primeiros caracteres aceitam letras, com o dígito verificador em módulo 11 sobre `ASCII − 48`.

## Status

- [x] Estrutura da solution, padrões de build e análise de código
- [x] Domínio: CNPJ (numérico e alfanumérico), chave de acesso, NSU, cursor de distribuição e política de pausas, com testes
- [x] Simulador do `NFeDistribuicaoDFe` (regras da NT 2014.002 v1.40, SOAP 1.1 e 1.2, compatível com a Unimake.DFe)
- [ ] Coletor de NF-e com persistência em SQLite
- [ ] Parse dos XMLs, deduplicação pela chave de acesso e exportação CSV
- [ ] NFS-e pelo ADN, Ciência da Operação e alertas
- [ ] `docker compose` completo e CI
- [ ] Auditoria IBS/CBS com a Calculadora oficial e relatório de divergências por fornecedor

## Como rodar

Pré-requisito: [.NET SDK 10](https://dotnet.microsoft.com/download).

```bash
dotnet build Bateia.slnx
dotnet test --solution Bateia.slnx
dotnet format Bateia.slnx --verify-no-changes
```

Para reproduzir localmente o build do CI, em que avisos viram erros, defina `CI=true` antes do `dotnet build`.

### Simulador do fisco

```bash
dotnet run --project src/Bateia.Simulator
```

Atende em `http://localhost:5044/NFeDistribuicaoDFe/NFeDistribuicaoDFe.asmx`, o mesmo caminho do serviço real. Cada CNPJ consultado recebe 120 documentos **fictícios** (resumos de NF-e e de eventos), gerados sempre iguais para a mesma semente. O simulador aplica as regras da NT 2014.002: lotes de até 50 documentos, espera de 1 hora após alcançar o `maxNSU`, bloqueio por consulta fora de sequência (656) e limite de consultas pontuais. Os parâmetros ficam na seção `Simulator` do `appsettings.json`. Não simula a validação do certificado nem consultas por CPF.

O `docker compose` com coletor, simulador, Calculadora e API ainda será adicionado.

## Estrutura

```text
src/
  Bateia.Core/        domínio: CNPJ, chave de acesso, NSU, cursor de distribuição, interfaces
  Bateia.Infra/       persistência (EF Core), clientes do fisco, cliente da Calculadora
  Bateia.Worker/      coletor
  Bateia.Simulator/   simulador do fisco com dados fictícios
tests/
  Bateia.Core.Tests/
  Bateia.Simulator.Tests/
docs/adr/             decisões de arquitetura
```

## Stack

- .NET 10 (C#): Worker Service e ASP.NET Core Minimal API
- EF Core com SQLite (PostgreSQL previsto)
- [Unimake.DFe](https://github.com/Unimake/DFe) para comunicação com a SEFAZ (SOAP, mTLS e assinatura XML)
- [Calculadora de Tributos RTC](https://github.com/ReceitaFederal/calculadora-rtc-regime-regular) da Receita Federal, como container separado
- xUnit v3 e AwesomeAssertions, executados pelo Microsoft Testing Platform
- GitHub Actions

## Segurança e privacidade

- Arquivos `.pfx`/`.p12`, `.env*`, bancos SQLite e as pastas `data/` e `secrets/` estão no `.gitignore`.
- Em desenvolvimento, segredos ficam no `dotnet user-secrets`; nunca em `appsettings.json`.
- Testes, fixtures e o simulador usam apenas dados **fictícios**. CNPJs de teste são gerados com dígitos verificadores válidos.

## Referências

Projeto escrito exclusivamente a partir de documentação pública:

- [Portal da NF-e](https://www.nfe.fazenda.gov.br/portal/): NT 2014.002 (Distribuição DF-e), NT 2025.002-RTC (IBS/CBS/IS) e NT Conjunta 2025.001 (CNPJ alfanumérico)
- [Portal da NFS-e](https://www.gov.br/nfse): manual das APIs do ADN e notas técnicas RTC
- [Receita Federal no GitHub](https://github.com/ReceitaFederal): calculadoras da reforma tributária

## Contribuindo

Commits seguem o padrão [Conventional Commits](https://www.conventionalcommits.org/pt-br/). Antes de abrir um pull request, rode build, testes e `dotnet format --verify-no-changes`. Nunca inclua certificados, senhas ou XMLs reais.

## Licença

[MIT](LICENSE). O software é fornecido "no estado em que se encontra", sem garantias; isso inclui os resultados da auditoria tributária.

---

## English

Capture, organize and audit Brazilian electronic tax documents straight from the tax authority, running on your own machine.

> [!WARNING]
> **Work in progress.** It does not capture real documents yet. See the [status](#project-status).
<!-- separate alerts -->
> [!IMPORTANT]
> **This is not tax advice.** bateia points out divergences and inconsistencies; interpretation and decisions always belong to the responsible accountant.

### What it does

1. **Captures** the documents issued against a CNPJ (Brazilian company ID):
   - NF-e (and later CT-e) through the national DF-e Distribution service (`NFeDistribuicaoDFe`);
   - NFS-e through the National Data Environment (ADN) of the national NFS-e system.
2. **Organizes** the XMLs: extracts fields, deduplicates by access key and exports CSV.
3. **Audits** the tax reform fields (IBS/CBS/IS): group presence, CST × cClassTrib consistency and recalculation with the [official tax calculator from Receita Federal](https://github.com/ReceitaFederal/calculadora-rtc-regime-regular).
4. **Alerts** on expiring certificates, CNPJs without a successful query for over 24h, cancelled documents and IBS/CBS divergences.

### Why self-hosted

- **Your digital certificate never leaves your machine.** It is loaded at runtime from a path and password given by environment variables or a secret store; it is never stored in a database or sent to third parties.
- **The XMLs stay with you.** Tax documents contain personal data (protected by LGPD, Brazil's data protection law).
- **You can try it without a certificate.** The project ships a tax authority simulator with fictitious data.

### How it works

See the diagram above.

- **Incremental capture by NSU.** Every document of interest to a CNPJ gets a sequential number (NSU). For each (CNPJ, source) pair, the collector stores the last NSU received and asks only for the following ones.
- **No loss, no duplicates.** The raw XML and the NSU advance are saved in the same transaction. If the process dies midway, the next run repeats the query from the previous NSU.
- **Capture is separate from processing.** The collector only downloads and stores; XML parsing runs later, independently.
- **Responsible use of the tax authority's service.** When there are no new documents, or the authority flags excessive querying, the cursor pauses for **at least 1 hour**. The minimum is enforced in the domain and cannot be lowered by configuration.
- **No sensitive data in logs.** CNPJs are masked (`11.***.***/0001-**`) and no XML content is logged.
- **Alphanumeric CNPJ.** CNPJ and access key already follow NT Conjunta 2025.001: the first 12 characters may be letters, with the modulo 11 check digit computed over `ASCII − 48`.

### Project status

- [x] Solution structure, build standards and code analysis
- [x] Domain: CNPJ (numeric and alphanumeric), access key, NSU, distribution cursor and pause policy, with tests
- [x] `NFeDistribuicaoDFe` simulator (NT 2014.002 v1.40 rules, SOAP 1.1 and 1.2, compatible with Unimake.DFe)
- [ ] NF-e collector with SQLite persistence
- [ ] XML parsing, deduplication by access key and CSV export
- [ ] NFS-e through the ADN, "Ciência da Operação" event and alerts
- [ ] Full `docker compose` and CI
- [ ] IBS/CBS audit with the official calculator and a divergence report per supplier

### Running

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet build Bateia.slnx
dotnet test --solution Bateia.slnx
dotnet format Bateia.slnx --verify-no-changes
```

Set `CI=true` before `dotnet build` to reproduce the CI build locally, where warnings are errors.

To run the tax authority simulator: `dotnet run --project src/Bateia.Simulator`. It listens on `http://localhost:5044/NFeDistribuicaoDFe/NFeDistribuicaoDFe.asmx` (same path as the real service) and gives each queried CNPJ 120 **fictitious** documents, enforcing the NT 2014.002 rules (batches of 50, 1-hour wait, out-of-sequence block, point-query limit). Settings live in the `Simulator` section of `appsettings.json`.

A `docker compose` setup with the collector, simulator, calculator and API is coming.

### Tech stack

.NET 10 (C#) · EF Core + SQLite · [Unimake.DFe](https://github.com/Unimake/DFe) · [Receita Federal RTC calculator](https://github.com/ReceitaFederal/calculadora-rtc-regime-regular) · xUnit v3 + AwesomeAssertions on Microsoft Testing Platform · GitHub Actions

### Security and privacy

- `.pfx`/`.p12` files, `.env*`, SQLite databases and the `data/` and `secrets/` folders are git-ignored.
- In development, secrets live in `dotnet user-secrets`, never in `appsettings.json`.
- Tests, fixtures and the simulator use **fictitious** data only. Test CNPJs are generated with valid check digits.

### Contributing

Commits follow [Conventional Commits](https://www.conventionalcommits.org/). Run build, tests and `dotnet format --verify-no-changes` before opening a pull request. Never include certificates, passwords or real XMLs.

### License

[MIT](LICENSE). The software is provided "as is", without warranty of any kind; this includes the tax audit results.
