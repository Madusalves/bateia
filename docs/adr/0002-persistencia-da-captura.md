# ADR 0002: Persistência da captura (XML bruto, cursor e lacunas no mesmo banco)

- **Status:** aceito
- **Data:** 15/12/2026

## Contexto

A cada resposta do fisco, o coletor precisa guardar até 50 XMLs e o novo `ultNSU`. Gravar um sem o outro causa problema:

- NSU gravado sem os XMLs: os documentos são perdidos sem aviso.
- XMLs gravados sem o NSU: a próxima consulta repete um NSU antigo.

O segundo caso não se resolve repetindo a consulta. Pela NT 2014.002 v1.40 (item 3.11.4.1), cada `distNSU` deve usar o `ultNSU` da resposta anterior; repetir um NSU antigo é rejeitado com 656 e bloqueia o CNPJ por 1 hora. O mesmo acontece se o processo cair depois da resposta do fisco e antes do commit. Essa janela existe em qualquer desenho, porque o fisco não participa da transação local.

## Decisão

1. **O XML bruto fica no banco**, na tabela `raw_documents`, e não em arquivos. Documentos, cursor e lacunas são gravados por um único `SaveChanges`, ou seja, uma única transação.
2. **Três tabelas:**

   | Tabela | Chave | Conteúdo |
   | --- | --- | --- |
   | `cursors` | CNPJ + fonte | último NSU, maior NSU, pausa da consulta sequencial, pausa das consultas pontuais, última consulta bem-sucedida |
   | `raw_documents` | `id`; único por CNPJ + fonte + NSU | schema, XML e data de recebimento |
   | `nsu_gaps` | CNPJ + fonte + primeiro NSU | intervalos entregues pelo fisco e não gravados aqui |

3. **Lacunas explícitas.** Quando a rejeição 656 traz um `ultNSU` maior que o do cursor, o cursor passa a seguir o NSU do fisco e registra o intervalo perdido em `nsu_gaps`. O coletor fecha o intervalo com consultas pontuais (`consNSU`), uma a cada 200 segundos, do NSU mais novo para o mais antigo: em um intervalo grande, os mais antigos provavelmente já passaram dos 90 dias em que o fisco os mantém.
4. **Controle de concorrência otimista.** Toda gravação incrementa a coluna `version` do cursor. Se outro processo alterou o cursor nesse meio-tempo, a gravação inteira é desfeita.
5. **Um banco por ambiente** (`bateia-simulator.db`, `bateia-homologation.db`, `bateia-production.db`). As sequências de NSU dos ambientes não têm relação entre si; continuar em produção a partir de um NSU de homologação pularia documentos.
6. **Datas em UTC, como `DateTime`.** O provedor SQLite do EF Core não compara `DateTimeOffset`, e o PostgreSQL só aceita UTC em `timestamptz`.

A deduplicação pela chave de acesso não acontece aqui: a captura guarda o que o fisco entregou, identificado pelo NSU. A chave é extraída no processamento, que roda depois.

## Consequências

### Positivas

- Uma falha de gravação não deixa o banco pela metade, e a perda causada por uma queda antes do commit fica registrada em vez de passar despercebida.
- O backup é de um banco só, sem pasta de XMLs para manter em sincronia.
- O domínio não conhece o EF Core. O contrato é `ICaptureStore`, no Core.

### Negativas e mitigações

1. **O banco cresce com os XMLs.** Aceitável para o porte previsto. Se virar problema, o XML pode ser compactado na coluna sem mudar o domínio.
2. **O banco contém dados pessoais sem criptografia própria.** A proteção depende do acesso à máquina e ao volume; arquivos `*.db*` estão no `.gitignore`.
3. **Lacunas grandes demoram a fechar.** `consNSU` e `consChNFe` somam no máximo 20 consultas por hora por CNPJ. Uma queda perde no máximo um lote (50 documentos, cerca de 3 horas). Já um CNPJ que também é consultado por outro sistema pode gerar uma lacuna de milhares de NSUs. Por isso, só lacunas de até 500 NSUs (cerca de 28 horas) são fechadas automaticamente; acima disso, o coletor avisa no log e espera a confirmação em `FetchLargeGaps`.
4. **As migrations são específicas do SQLite.** A troca para PostgreSQL exige gerar um novo conjunto de migrations; o modelo e o domínio permanecem.

## Alternativas consideradas

- **XML em arquivos e só os metadados no banco:** descartada. Sistema de arquivos e banco não compartilham transação, o que exigiria uma rotina de reconciliação.
- **Só repetir a consulta depois de uma queda:** descartada. É o que a NT classifica como consulta fora de sequência.
- **Gravar a intenção antes de consultar:** descartada. Indicaria que houve uma queda, mas não recuperaria os documentos; a resposta 656 já traz a informação necessária.
