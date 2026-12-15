# CLAUDE.md — bateia

## O que é o projeto

**bateia** é um serviço self-hosted para contabilidades e pequenas empresas que:

1. **Captura** automaticamente as notas emitidas contra um CNPJ, direto do fisco:
   - NF-e (e depois CT-e) pela distribuição DF-e do Ambiente Nacional (`NFeDistribuicaoDFe`, SOAP + mTLS);
   - NFS-e pelo ADN do Sistema Nacional NFS-e (`GET /DFe/{NSU}`, REST + mTLS).
2. **Organiza** os XMLs: extrai os campos, deduplica pela chave de acesso e exporta CSV.
3. **Audita** os campos da reforma tributária (IBS/CBS/IS): grupo preenchido, CST × cClassTrib coerentes, recálculo pela Calculadora de Tributos oficial da Receita.
4. **Alerta**: certificado vencendo, CNPJ sem consulta bem-sucedida há mais de 24h, nota cancelada, divergência de IBS/CBS.

Roda na máquina do próprio usuário (`docker compose up`), sem enviar o certificado para terceiros, e inclui um **simulador do fisco** para testar sem certificado.

## Regras invioláveis

- **Somente fontes públicas.** O código é escrito a partir de documentação pública (manuais e notas técnicas do fisco, bibliotecas open source). Não incorporar código, textos ou diagramas de origem não pública.
- **Certificado digital é segredo.** Nunca ler, imprimir, logar, commitar ou copiar arquivos `.pfx`/`.p12` nem as senhas deles. O certificado é carregado só em runtime, a partir de um caminho e de uma senha vindos de variáveis de ambiente ou de um cofre de segredos. Nunca gravar a senha no banco.
- **Só dados fictícios.** XML real tem dados pessoais (LGPD). Fixtures, exemplos e seeds usam CNPJs, nomes e valores inventados. CNPJs de teste são gerados com dígitos verificadores válidos por helper e identificados como fictícios.
- **Não é consultoria tributária.** O auditor aponta divergências; a decisão é do contador. Mensagens e README devem deixar isso claro.
- **Respeite o fisco.** Nada de laços de consulta agressivos (ver "Regras do coletor").

## Stack

- .NET 10 (C#): Worker Service para o coletor, ASP.NET Core Minimal API para o simulador e a API de consulta.
- SQLite no início (EF Core); a troca para PostgreSQL deve ser possível sem mexer no domínio.
- Comunicação com a SEFAZ: **não implementar SOAP e assinatura XML na mão.** Biblioteca: **Unimake.DFe** (decisão no ADR 0001), encapsulada atrás de `IDfeDistributionClient` no Core.
- Calculadora de Tributos da Receita (`ReceitaFederal/calculadora-rtc-regime-regular`, MIT) como container separado no `docker compose`, consumida via HTTP.
- Testes: xUnit v3 + AwesomeAssertions, executados pelo Microsoft Testing Platform (configurado no `global.json`); Testcontainers quando precisar subir dependências.
- Versões de pacotes centralizadas em `Directory.Packages.props`; propriedades comuns em `Directory.Build.props`.
- CI: GitHub Actions (build, testes, formatação, scan de segredos).

## Estrutura

```text
src/
  Bateia.Core/        domínio: CNPJ, chave de acesso, NSU, cursor de distribuição, regras de auditoria, interfaces
  Bateia.Infra/       EF Core, clientes SEFAZ/ADN, cliente da Calculadora, armazenamento dos XMLs
  Bateia.Worker/      agendador e coletor (um cursor por CNPJ + fonte)
  Bateia.Audit/       (planejado) auditoria IBS/CBS e relatórios
  Bateia.Api/         (planejado) API de consulta e exportação (CSV)
  Bateia.Simulator/   simulador do NFeDistribuicaoDFe e do ADN, com dados fictícios
tests/
  Bateia.Core.Tests/
  Bateia.Simulator.Tests/     regras da NT no simulador + contrato com a Unimake.DFe
  Bateia.Integration.Tests/   persistência em SQLite real, adaptador da Unimake contra o simulador e coletor com cliente roteirizado
  fixtures/                   (planejado) XMLs fictícios (resNFe, procNFe, eventos, NFS-e)
docs/adr/             decisões de arquitetura
docker-compose.yml    (planejado)
```

Projetos novos só entram na solution quando tiverem código.

## Conceitos do domínio (glossário)

- **DF-e**: documento fiscal eletrônico (NF-e, CT-e, NFS-e etc.).
- **NSU**: número sequencial que o fisco dá a cada documento de interesse de um CNPJ; 15 dígitos com zeros à esquerda. É o cursor da captura.
- **ultNSU / maxNSU**: último NSU entregue na resposta e maior NSU existente para aquele CNPJ.
- **resNFe × procNFe**: resumo da nota × XML completo autorizado. Antes da manifestação, o destinatário normalmente só recebe o resumo.
- **Manifestação do destinatário**: eventos que o destinatário assina e envia. `210210` Ciência da Operação (libera o XML completo), `210200` Confirmação, `210220` Desconhecimento, `210240` Operação não Realizada. O coletor só envia Ciência automaticamente; as manifestações conclusivas são decisão do usuário.
- **docZip**: cada documento vem compactado (gzip) e em base64 dentro da resposta.
- **Chave de acesso**: 44 caracteres que identificam a nota; é a chave de deduplicação. Layout: cUF(2) AAMM(4) CNPJ/CPF do emitente(14) mod(2) série(3) nNF(9) tpEmis(1) cNF(8) cDV(1).
- **CNPJ alfanumérico** (NT Conjunta 2025.001): os 12 primeiros caracteres aceitam `[0-9A-Z]`; os 2 dígitos verificadores continuam numéricos. O DV (do CNPJ e da chave de acesso) usa módulo 11 com cada caractere convertido em `ASCII − 48`.
- **Raiz do CNPJ**: os 8 primeiros caracteres. Um certificado consulta os CNPJs da mesma raiz (matriz + filiais).
- **Certificado A1**: arquivo `.pfx` + senha, vale 1 ano, usado no mTLS e para assinar eventos. O A3 (token físico) não serve para servidor.
- **ADN**: Ambiente de Dados Nacional da NFS-e. Só cobre municípios que compartilham com ele.
- **IBS / CBS / IS**: tributos da reforma (LC 214/2025). A CBS substitui PIS/Cofins a partir de 2027.
- **CST e cClassTrib**: código de situação tributária e código de classificação tributária do IBS/CBS, informados por item.

## Regras do coletor

- **Um cursor por (CNPJ, fonte)**, persistido. A fonte é `NFe-AN`, `CTe-AN` ou `NFSe-ADN`.
- **Gravar o XML bruto e avançar o NSU na mesma transação.** Se cair entre a resposta do fisco e o commit, o intervalo perdido vira uma lacuna registrada (`DistributionCursor.Gaps`), nunca uma perda silenciosa (ADR 0002).
- **Processamento separado da captura**: o parse do XML → campos roda depois, em outra fila/job. A captura só baixa e guarda.
- **Idempotência**: a chave de acesso (ou o identificador do evento) é única; reprocessar o mesmo documento não duplica nada.
- **Consumo indevido**: quando o fisco disser que não há documentos novos (ultNSU == maxNSU) ou devolver o código de consumo indevido, pausar aquele cursor por pelo menos 1 hora. O mínimo é imposto em `CursorPolicy`; nenhuma configuração pode reduzi-lo. Nunca tentar de novo em loop.
- **Sequência obrigatória** (NT 2014.002 v1.40, item 3.11.4.1): cada `distNSU` deve usar o `ultNSU` da resposta anterior. Repetir um NSU antigo (por exemplo, depois de uma queda antes do commit) é "fora de sequência": 656 e bloqueio de 1h. A rejeição 656 traz o último `ultNSU`; lacunas são fechadas com `consNSU`.
- **Lacunas**: fechadas com `consNSU` a cada 200s (`CursorPolicy.PointQueryInterval`, fixo). Acima de `NsuGap.AutomaticLimit` (500), só com `FetchLargeGaps` na empresa.
- **Resposta recebida é resposta gravada**: depois que a consulta foi enviada, nem ela nem a gravação são canceladas no desligamento. Se a gravação falhar, o cursor fica retido em memória por 1 hora.
- **Um banco por ambiente** (simulador, homologação, produção): os NSUs não têm relação entre si.
- **Bloqueio**: qualquer consulta durante o bloqueio reinicia a contagem de 1h. `consNSU` e `consChNFe` somam no máximo 20 consultas por hora por CNPJ.
- **Códigos do fisco** (cStat 137, 138, 656...) são traduzidos para `DistributionStatus` no cliente da Infra; o domínio não lida com códigos brutos.
- **Prazo de 90 dias**: na NF-e, o documento só fica disponível por cerca de 90 dias no Ambiente Nacional. Alertar quando um cursor ficar parado.
- **Logs** com CNPJ mascarado (`Cnpj.ToString()` já devolve a forma mascarada) e sem dados do XML.
- Confirmar os detalhes (códigos de retorno, limites, schemas) nos manuais oficiais antes de implementar.

## Regras do auditor (IBS/CBS)

- Verificar se o grupo IBS/CBS existe em cada item e nos totais.
- Validar a combinação CST × cClassTrib contra a tabela oficial (versionada; guardar a versão usada em cada auditoria).
- Recalcular pela Calculadora oficial e registrar a divergência por item, com o valor esperado e o valor da nota.
- Agrupar o relatório por fornecedor/emitente.
- As alíquotas mudam ano a ano na transição: nunca deixar alíquota fixa no código.

## Comandos

```bash
dotnet build Bateia.slnx
dotnet test --solution Bateia.slnx
dotnet format Bateia.slnx --verify-no-changes
dotnet run --project src/Bateia.Simulator   # simulador em http://localhost:5044
dotnet run --project src/Bateia.Worker      # coletor; em Development, aponta para o simulador
dotnet ef migrations add <Nome> --project src/Bateia.Infra --output-dir Persistence/Migrations
docker compose up --build        # (planejado) coletor + simulador + calculadora + API
```

Para reproduzir o build do CI localmente (avisos viram erros): definir `CI=true` antes do `dotnet build`.

## Convenções

- Código, nomes de classes e testes em inglês. README bilíngue (PT-BR e EN). Commits no padrão Conventional Commits (`feat:`, `fix:`, `docs:`...).
- Nullable habilitado; `TreatWarningsAsErrors` quando `CI=true`.
- Async de ponta a ponta, com `CancellationToken` em tudo que faz I/O.
- Configuração via `IOptions<T>`; nada de segredo em `appsettings.json` (em desenvolvimento, `dotnet user-secrets`).
- Decisões de arquitetura importantes viram um ADR curto em `docs/adr/`.
- `.gitignore` cobre `*.pfx`, `*.p12`, `.env*`, `*.db*`, `data/` e `secrets/`.

## Fluxo de trabalho com o Claude

- **Não fazer commits nem push.** Deixar as mudanças no working tree e sugerir a mensagem no padrão Conventional Commits.
- Para mudanças grandes, propor um plano curto antes de escrever código.
- Entregas pequenas, revisáveis uma de cada vez.
- Explicar as decisões técnicas que não forem óbvias.
- Não adicionar dependências novas sem perguntar.
- Escrever testes junto com o código, principalmente para o cursor de NSU, o parse dos XMLs e as regras de auditoria.
- Rodar build, testes e `dotnet format --verify-no-changes` antes de declarar uma entrega concluída.


## Referências (públicas)

- Portal da NF-e: NT 2014.002 v1.40 (Distribuição DF-e), NT 2025.002-RTC (campos IBS/CBS/IS), NT Conjunta 2025.001 (CNPJ alfanumérico).
- Portal da NFS-e (gov.br/nfse): manual dos contribuintes das APIs do ADN e notas técnicas RTC da NFS-e.
- Receita Federal no GitHub: `calculadora-rtc-regime-regular`, `calculadora-rtc-simples-nacional`, `calculadora-rtc-gerador-danfse`.
- Biblioteca: Unimake/DFe.
- Projetos de referência (estudo, sem copiar código): DeHor-Labs/mcp-fiscal-brasil, cmendezs/mcp-nfe-br; documentação pública de arquitetura de captura da NFE.io.
