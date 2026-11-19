# Live Transcript Window Specification

**Approved**: 2026-11-19 - user: "Aprovado"
**Revised**: 2026-11-19 - user: "para analise de melhorias, crie uma configuração no appsettings, para mostrar a frase não melhorada e a frase melhorada na trescrição mas quero uma configuração para mostrar as 2 ou somente a melhorada"

## Problem Statement

Hoje o Cue não mostra nada do que transcreve durante a reunião. O usuário só descobre no fim, pelo `.md`, se a captura funcionou. Esta feature acrescenta uma janela opcional com a transcrição ao vivo e as perguntas sugeridas, para confirmar que o áudio chega e o Whisper responde.

Esta feature altera a spec aprovada de `cue-assistant`: a linha "Interface além de bandeja e toast" da tabela Out of Scope deixa de valer. A janela descrita aqui é a única interface nova permitida. As demais linhas de Out of Scope continuam valendo.

## Goals

- [ ] Mostrar, enquanto a captura está ativa, cada fala transcrita com origem e instante.
- [ ] Mostrar as perguntas sugeridas conforme saem, além do toast.
- [ ] Deixar visível o estado da captura, inclusive falhas.

## Out of Scope

| Feature | Reason |
| ------- | ------ |
| Abrir a janela sozinha ao iniciar a captura | Resposta do usuário: só pelo menu |
| Editar, buscar, copiar em massa ou exportar pela janela | Fora do pedido |
| Mostrar reuniões antigas | O histórico fica no SQLite e no `.md` |
| Gravar o texto em novo lugar (log ou arquivo) | Os segmentos já ficam no SQLite |
| Nova dependência | Usa o WinForms que o Host já usa |

---

## Assumptions & Open Questions

| Assumption / decision | Chosen default | Rationale | Confirmed? |
| --------------------- | -------------- | --------- | ---------- |
| Abertura da janela | Item "Ver transcrição ao vivo" no menu da bandeja, sem abrir sozinha | Resposta do usuário: "Só pelo menu" | y |
| Conteúdo | Falas e perguntas sugeridas | Resposta do usuário: "Falas e perguntas sugeridas" | y |
| Formato da fala | `[Me 00:03:12] texto` e `[System 00:03:20] texto`, mesmo formato do prompt de sugestões | Consistência com o que o LLM recebe | n |
| Perguntas | Linha `? pergunta`, em cor ou prefixo distinto das falas | Distinguir fala de sugestão | n |
| Janela aberta no meio da sessão | Mostra o histórico da sessão ativa e segue ao vivo | O usuário pode abrir tarde | n |
| Sessão encerrada | Janela mantém o texto da última sessão até a próxima captura | Evita sumir o texto ao parar | n |
| Fechar a janela | Fechar esconde a janela e não afeta captura nem o processo | Fechar não pode matar a gravação | y |
| Persistência | Nada novo é gravado; a janela só exibe | Privacidade e escopo | y |
| Modo de exibição | `LiveWindow:Display`: `Both` (padrão) ou `ImprovedOnly` | Pedido do usuário, para analisar as melhorias | y |
| Original no histórico | O texto original só aparece se a janela viu a fala antes da melhoria; o SQLite guarda só o texto atual | O `UPDATE` substitui o texto; guardar o original pede nova coluna | n |
| Fala que falha na melhoria em `ImprovedOnly` | Fica oculta na janela (continua no banco e no resumo) | Só o texto melhorado é exibido neste modo | n |

**Open questions:** none.

---

## User Stories

### P1: Ver a transcrição ao vivo ⭐ MVP

**User Story**: Como participante, quero abrir uma janela que mostre o que está sendo transcrito para saber se o Cue está funcionando.

**Why P1**: Sem isso não há como confirmar a captura antes do fim da reunião.

**Acceptance Criteria**:

1. The system SHALL oferecer no menu da bandeja o item "Ver transcrição ao vivo", além dos itens existentes.
2. WHEN o usuário escolhe "Ver transcrição ao vivo" THEN o sistema SHALL abrir uma janela, ou trazer para frente a janela já aberta, sem abrir uma segunda.
3. WHILE a janela está aberta e a captura ativa, WHEN um segmento é persistido THEN o sistema SHALL acrescentar à janela uma linha `[<origem> <hh:mm:ss>] <texto>` e rolar para a linha nova.
4. WHEN a janela é aberta com a sessão já em andamento THEN o sistema SHALL exibir os segmentos já persistidos da sessão, em ordem de instante, antes das falas novas.
5. WHEN o usuário fecha a janela THEN o sistema SHALL esconder a janela e manter captura e processo ativos.
6. WHEN a captura não foi iniciada THEN a janela SHALL exibir o texto "Captura parada" e nenhuma fala.
7. WHERE `LiveWindow:Display` em `appsettings.json` é `Both` (padrão) a janela SHALL exibir o texto original da fala de imediato e, quando a fala for melhorada, o texto melhorado logo abaixo do original; WHERE é `ImprovedOnly` SHALL exibir a fala só quando melhorada, apenas com o texto melhorado.
8. IF `LiveWindow:Display` tem um valor desconhecido THEN o sistema SHALL usar `Both` e registrar aviso no log.

**Independent Test**: Iniciar a captura, abrir a janela, falar ao microfone e ver a fala com `[Me ...]` aparecer.

---

### P1: Ver as perguntas sugeridas ⭐ MVP

**User Story**: Como participante, quero ver na janela as perguntas sugeridas para não depender só do toast.

**Why P1**: O toast some; a janela guarda a lista da sessão.

**Acceptance Criteria**:

1. WHEN o sistema exibe um toast de perguntas e a janela está aberta THEN o sistema SHALL acrescentar à janela cada pergunta, em linha distinta das falas, na ordem do toast.
2. WHEN a janela é aberta com a sessão em andamento THEN o sistema SHALL exibir as perguntas já sugeridas na sessão, na posição do instante de exibição entre as falas.
3. WHEN uma pergunta é descartada por duplicidade THEN o sistema SHALL não exibi-la na janela.

**Independent Test**: Com a transcrição contendo "verticalizadas", ver `? O que são verticalizadas?` na janela e no toast.

---

### P2: Ver o estado da captura

**User Story**: Como participante, quero ver na janela se a captura está saudável.

**Why P2**: Falha de áudio ou modelo ausente hoje só aparece no log.

**Acceptance Criteria**:

1. WHILE a captura está ativa a janela SHALL exibir uma linha de estado "Capturando" com a origem de cada fluxo em funcionamento.
2. IF um fluxo de áudio falha durante a captura THEN a janela SHALL exibir o nome da origem que falhou e manter a linha de estado do outro fluxo.
3. IF o modelo Whisper está ausente THEN a janela SHALL exibir "Modelo de transcrição ausente".
4. IF a transcrição devolve erro THEN a janela SHALL exibir o aviso, e a captura SHALL continuar.

**Independent Test**: Remover o modelo, tentar iniciar e ver "Modelo de transcrição ausente" na janela.

---

## Edge Cases

- IF a janela é aberta com um volume grande de segmentos THEN o sistema SHALL mantê-la responsiva e o fluxo de captura SHALL não ser bloqueado pela janela.
- IF a janela está fechada THEN o sistema SHALL não acumular nem reter texto novo além do que já é persistido no SQLite.
- WHEN a captura é iniciada de novo THEN a janela SHALL limpar o texto da sessão anterior.
- IF o texto de um segmento contém caracteres de controle THEN a janela SHALL exibi-lo como texto puro, sem interpretá-lo.

---

## Requirement Traceability

| Requirement ID | Story | Phase | Status |
| -------------- | ----- | ----- | ------ |
| CUE-05 | P1: Ver a transcrição ao vivo | Specify | Pending |
| CUE-06 | P1: Ver as perguntas sugeridas | Specify | Pending |
| CUE-07 | P2: Ver o estado da captura | Specify | Pending |

**Coverage:** 3 total, 0 mapped to tasks, 3 unmapped ⚠️

---

## Sources

- Pedido do usuário no chat: "Como eu sei se tá funcionando ou não, tinha que ter algum output dizendo o que está sendo transcrito?" e "B".
- Respostas do usuário: "Só pelo menu" e "Falas e perguntas sugeridas".
- Spec aprovada `cue-assistant`, tabela Out of Scope: esta feature revoga só a linha "Interface além de bandeja e toast".

---

## Success Criteria

- [ ] Com a captura ativa, falas e perguntas aparecem na janela em até alguns segundos depois de persistidas.
- [ ] Fechar a janela não interrompe captura, transcrição nem sugestões.
- [ ] `dotnet build` e `dotnet test` passam sem warnings de nullable.
- [ ] Nenhuma conexão de rede nova e nenhuma dependência nova.
