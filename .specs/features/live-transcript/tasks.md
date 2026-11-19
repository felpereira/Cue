# Live Transcript Window Tasks

## Execution Protocol (MANDATORY -- do not skip)

Implement these tasks with the `tlc-spec-driven` skill: **activate it by name and follow its Execute flow and Critical Rules.** Do not search for skill files by filesystem path. The skill is the source of truth for the full flow (per-task cycle, sub-agent delegation, the walk, check_proofs, the Verifier and the screens sub-agent).

**If the skill cannot be activated, STOP and tell the user - do not proceed without it.**

---

**Design**: `.specs/features/live-transcript/design.md`
**Status**: In Progress
**Approved**: 2026-11-19 - user: "Tasks aprovadas"
**Build**: `dotnet build Cue.sln --nologo`
**Run unit**: `DOTNET_CLI_UI_LANGUAGE=en VSLANG=1033 dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo --logger "console;verbosity=detailed"`

Nomes: métodos públicos em PascalCase com verbo no infinitivo; variáveis em camelCase; nada de MediatR. Nullable ligado, `WarningsAsErrors=nullable`. Sem pacote novo, sem mudança de schema SQLite. `SessionFeed? feed = null` entra sempre como último parâmetro, para os 90 testes existentes seguirem compilando. Cada fase termina com `dotnet build`, `dotnet test` e "Concluído: [o que foi feito]".

---

## Test Coverage Matrix

> Same project and conventions as `cue-assistant`: xunit with hand-written fakes in `tests/Cue.Tests/Application/Fakes.cs`. Guidelines found: none - strong defaults applied. Confirm before Execute.

| Code Layer | Required Test Type | Coverage Expectation | Location Pattern | Run Command |
| ---------- | ------------------ | -------------------- | ---------------- | ----------- |
| Cue.Application (feed, view, publish points in pipeline, cycle and session) | unit (fakes à mão) | All branches; 1:1 to spec ACs; every listed edge case that lives in Application | `tests/Cue.Tests/Application/*Tests.cs` | `dotnet test tests/Cue.Tests/Cue.Tests.csproj` |
| Cue.Host: `LiveTranscriptForm` and the tray menu item (WinForms) | none (manual walk) | - (a UI test framework would be a new dependency) | - | `Proof: walk` in Checks |
| Cue.Host: `Program.cs` DI registration | none | - (build gate only) | - | build gate |

## Gate Check Commands

> Same commands as `cue-assistant`. The compiler with `WarningsAsErrors=nullable` is the static gate.

| Gate Level | When to Use | Command |
| ---------- | ----------- | ------- |
| Quick | After tasks with unit tests | `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo` |
| Full | After tasks that touch more than one layer | `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo` |
| Build | Host tasks and the end of each phase | `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo` |

---

## Execution Plan

Phases are ordered and run sequentially; tasks within a phase execute in order.

### Phase 1: Application feed

```
T1 → T2 → T3 → T4 → T5
```

### Phase 2: Host window and tray

```
T5 → T6 → T7
```

---

## Task Breakdown

### T1: Create CaptureStatus and SessionFeed

**What**: Record `CaptureStatus` (State, ActiveSources, FailedSources, Warning, MeetingStartedAt) e `SessionFeed` com os eventos `SegmentAdded`, `QuestionAdded` e `StatusChanged`, a propriedade `Status` e os métodos `PublishSegment`, `PublishQuestion` e `PublishStatus`. Cada assinante roda em `try/catch` com log.
**Where**: `src/Cue.Application/SessionFeed.cs` (+ `CaptureStatus.cs`)
**Depends on**: None
**Reuses**: `Microsoft.Extensions.Logging.Abstractions` (já em Application), `ListLogger<T>` nos testes
**Requirement**: CUE-05

**Done when**:

- [x] `PublishSegment`, `PublishQuestion` e `PublishStatus` chamam cada assinante com o valor publicado
- [x] Um assinante que lança exceção não afeta o publicador nem os outros assinantes, e a falha vai ao log
- [x] `Status` devolve o último estado publicado (inicial: `Stopped`)
- [x] Assinante que entra depois não recebe eventos antigos (o feed não guarda texto)
- [x] 4 testes novos em `SessionFeedTests` passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

**Commit**: `feat(live): add SessionFeed and CaptureStatus`

---

### T2: Create LiveTranscriptView

**What**: Classe pura que recebe snapshot e eventos e entrega linhas ordenadas e sem duplicadas, e `Describe(CaptureStatus)` para a linha de estado. Construtor recebe o instante de início da reunião; `Load` junta snapshot às linhas que já existem.
**Where**: `src/Cue.Application/LiveTranscriptView.cs`
**Depends on**: T1
**Reuses**: formato `[Source hh:mm:ss] texto` de `SuggestionCycle.BuildTranscript`; `QuestionNormalizer` não é necessário
**Requirement**: CUE-05, CUE-06, CUE-07

**Done when**:

- [x] Fala vira `[Me 00:03:12] texto`; pergunta vira `? texto`
- [x] `Load` entrega o snapshot em ordem de instante, com cada pergunta na posição de `ShownAt` menos o início da reunião
- [x] Evento depois do `Load` entra no fim; evento já presente no snapshot é ignorado; evento chegado antes do `Load` sobrevive a ele
- [x] Caracteres de controle e quebras de linha do texto viram espaço
- [x] `Describe` devolve "Captura parada", "Capturando: <origens ativas>", a fonte que falhou mantendo a outra, "Modelo de transcrição ausente" e o aviso de falha de transcrição
- [x] 14 testes novos em `LiveTranscriptViewTests` passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

**Commit**: `feat(live): add LiveTranscriptView`

---

### T3: Publish segments and transcription warnings from TranscriptionPipeline

**What**: Depois de `AppendSegmentAsync`, publicar o segmento no feed; no `catch` de transcrição, publicar o aviso com a origem. Parâmetro `SessionFeed? feed = null` no fim do construtor.
**Where**: `src/Cue.Application/TranscriptionPipeline.cs` (modify)
**Depends on**: T2
**Reuses**: `TranscriptionPipelineTests`, `FakeTranscriber`, `InMemoryRepository`
**Requirement**: CUE-05, CUE-07

**Done when**:

- [x] O segmento é publicado só depois de gravado, com a mesma origem, instante e texto
- [x] Falha ao transcrever publica `CaptureStatus` com `Warning` e a captura segue
- [x] Sem feed (`null`), o comportamento anterior é idêntico
- [x] 2 testes novos passam e os testes de pipeline existentes continuam passando
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

**Commit**: `feat(live): publish segments from TranscriptionPipeline`

---

### T4: Publish suggested questions from SuggestionCycle

**What**: Depois de cada `AppendQuestionAsync`, publicar a pergunta no feed. Perguntas descartadas por duplicidade não chegam ao feed. Parâmetro `SessionFeed? feed = null` no fim do construtor.
**Where**: `src/Cue.Application/SuggestionCycle.cs` (modify)
**Depends on**: T3
**Reuses**: `SuggestionCycleTests`, `FakeLlm`, `FakeNotifier`
**Requirement**: CUE-06

**Done when**:

- [x] Cada pergunta aceita é publicada, na ordem do toast, depois de persistida
- [x] Pergunta duplicada (ignorando caixa e pontuação) não é publicada
- [x] Sem feed (`null`), o comportamento anterior é idêntico
- [x] 2 testes novos passam e os testes de ciclo existentes continuam passando
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

**Commit**: `feat(live): publish questions from SuggestionCycle`

---

### T5: Publish capture status from MeetingSession

**What**: Publicar `CaptureStatus` ao abrir a sessão (fontes ativas e `MeetingStartedAt`), ao fechá-la (`Stopped`), com o modelo ausente (`ModelMissing`) e quando uma fonte falha, cada fonte com seu próprio manipulador de `Failed` para a origem ser conhecida. Parâmetro `SessionFeed? feed = null` no fim do construtor.
**Where**: `src/Cue.Application/MeetingSession.cs` (modify)
**Depends on**: T4
**Reuses**: `MeetingSessionTests`, `FakeCaptureSource`, `FakeIndicator`
**Requirement**: CUE-05, CUE-07

**Done when**:

- [x] Ao iniciar, `Capturing` com as origens que subiram e o `MeetingStartedAt` da reunião
- [x] Ao parar, `Stopped`
- [x] Sem modelo Whisper, `ModelMissing` e nenhuma captura iniciada
- [x] Falha durante a captura ou ao iniciar uma fonte põe só aquela origem em `FailedSources` e mantém a outra em `ActiveSources`
- [x] A mensagem de log "failed during capture" continua igual
- [x] 6 testes novos passam e os testes de sessão existentes continuam passando
- [x] Gate check passes: `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo`

**Tests**: unit
**Gate**: full

**Commit**: `feat(live): publish capture status from MeetingSession`

---

### T6: Create LiveTranscriptForm

**What**: Janela WinForms com um `RichTextBox` somente leitura e um `Label` de estado. Ao abrir: assina o feed, lê o snapshot da sessão ativa fora da thread de UI, aplica no `LiveTranscriptView`; eventos ao vivo chegam por `BeginInvoke`; perguntas em cor distinta; rolagem para a linha nova; `FormClosed` cancela as assinaturas. Com a captura parada mostra "Captura parada". Quando começa outra sessão, recomeça com um `LiveTranscriptView` novo.
**Where**: `src/Cue.Host/LiveTranscriptForm.cs`
**Depends on**: T5
**Reuses**: `SessionFeed`, `LiveTranscriptView`, `IMeetingRepository`, `MeetingSession`
**Requirement**: CUE-05, CUE-06, CUE-07

**Done when**:

- [x] A janela só desenha o que o `LiveTranscriptView` entrega; nenhuma regra de ordem ou duplicidade fica no formulário
- [x] O evento ao vivo nunca bloqueia quem publicou (`BeginInvoke`) e checa `IsDisposed` antes de tocar nos controles
- [x] Falha ao ler o snapshot vai ao log e a janela mostra "Não foi possível carregar o histórico", seguindo ao vivo
- [x] `dotnet build Cue.sln --nologo` passa sem warnings de nullable
- [x] Gate check passes: `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo`

**Tests**: none
**Gate**: build

**Commit**: `feat(live): add LiveTranscriptForm`

---

### T7: Add the tray menu item and register SessionFeed

**What**: Item "Ver transcrição ao vivo" no menu da bandeja, entre "Parar captura" e "Sair", que abre a janela ou traz a aberta para frente; registro de `SessionFeed` como singleton e passagem do feed a `MeetingSession`, `TranscriptionPipeline` e `SuggestionCycle`.
**Where**: `src/Cue.Host/TrayHost.cs` (modify) (+ `src/Cue.Host/Program.cs`)
**Depends on**: T6
**Reuses**: `TrayHost.Fire`, `marshal`, injeção por `IServiceProvider`
**Requirement**: CUE-05

**Done when**:

- [x] O menu mostra os itens na ordem: Iniciar captura, Parar captura, Ver transcrição ao vivo, Sair
- [x] Clicar com a janela aberta traz a mesma janela para frente, sem abrir uma segunda
- [x] Falha ao abrir a janela vai ao log, sem derrubar o processo
- [x] Fechar a janela não afeta captura nem processo
- [x] `dotnet build Cue.sln --nologo` passa sem warnings de nullable
- [x] Gate check passes: `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo`

**Tests**: none
**Gate**: build

**Commit**: `feat(live): add tray menu item and register SessionFeed`

---

## Checks

**C1** - O menu da bandeja mostra "Ver transcrição ao vivo" entre "Parar captura" e "Sair" (CUE-05, AC 1)
Proof: walk - clicar com o botão direito no ícone da bandeja e ver os quatro itens na ordem

**C2** - Escolher o item de novo com a janela aberta traz a mesma janela, sem abrir uma segunda (CUE-05, AC 2)
Proof: walk - abrir a janela, clicar no item outra vez e ver uma só janela

**C3** - Um segmento só é publicado no feed depois de gravado, com a mesma origem, instante e texto (CUE-05, AC 3)
Proof: run unit | Passed Cue.Tests.Application.TranscriptionPipelineTests.PublishesSegmentAfterPersisting

**C4** - A fala é formatada como `[Me 00:03:12] texto` (CUE-05, AC 3)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.FormatsSpeechWithSourceAndOffset

**C5** - Uma fala que chegou ao vivo e depois vem no snapshot, com o instante já truncado em milissegundos como no SQLite, aparece uma só vez (CUE-05, AC 3)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.LiveSegmentAndItsMillisecondStoredCopyAreOneLine

**C6** - Com a sessão em andamento, o histórico aparece em ordem de instante antes das falas novas (CUE-05, AC 4)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.LoadOrdersSnapshotAndPlacesQuestionsByShownAt

**C7** - Fechar a janela mantém captura e processo, e reabrir mostra o histórico de novo (CUE-05, AC 5)
Proof: walk - com a captura ligada, fechar a janela, ver o ícone vermelho e reabrir pelo menu

**C8** - Sem captura, a linha de estado diz "Captura parada" e não há falas (CUE-05, AC 6)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.DescribesStopped

**C9** - Cada pergunta aceita é publicada depois de persistida, na ordem do toast (CUE-06, AC 1)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.PublishesQuestionsAfterPersisting

**C10** - A pergunta é formatada como `? texto`, em linha distinta da fala (CUE-06, AC 1)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.FormatsQuestionWithPrefix

**C11** - Ao abrir no meio da sessão, cada pergunta fica na posição do instante em que foi exibida (CUE-06, AC 2)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.LoadOrdersSnapshotAndPlacesQuestionsByShownAt

**C12** - Uma pergunta duplicada não é publicada (CUE-06, AC 3)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.DuplicateQuestionIsNotPublished

**C13** - Ao iniciar, a sessão publica `Capturing` com as origens que subiram (CUE-07, AC 1)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.PublishesCapturingWithActiveSourcesOnStart

**C14** - A linha de estado diz "Capturando" e lista as origens ativas (CUE-07, AC 1)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.DescribesCapturingWithActiveSources

**C15** - Uma fonte que falha é publicada com a origem certa, e a outra segue ativa (CUE-07, AC 2)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.PublishesFailedSourceWithItsOrigin

**C16** - A linha de estado nomeia a fonte que falhou e mantém a outra (CUE-07, AC 2)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.DescribesFailedSourceAndKeepsTheOther

**C17** - Sem modelo Whisper, a sessão publica `ModelMissing` e não captura (CUE-07, AC 3)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.PublishesModelMissing

**C18** - A linha de estado diz "Modelo de transcrição ausente" (CUE-07, AC 3)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.DescribesModelMissing

**C19** - Erro ao transcrever publica um aviso e a captura continua (CUE-07, AC 4)
Proof: run unit | Passed Cue.Tests.Application.TranscriptionPipelineTests.PublishesWarningWhenTranscriptionFails

**C20** - A linha de estado mostra o aviso de falha de transcrição (CUE-07, AC 4)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.DescribesTranscriptionWarning

**C21** - Um assinante que lança exceção não afeta quem publica nem os outros assinantes (CUE-05, Edge Cases)
Proof: run unit | Passed Cue.Tests.Application.SessionFeedTests.ThrowingSubscriberDoesNotAffectPublisherOrOthers

**C22** - Sem janela aberta o feed não retém nem reenvia texto (CUE-05, Edge Cases)
Proof: run unit | Passed Cue.Tests.Application.SessionFeedTests.DoesNotReplayEventsToLateSubscriber

**C23** - Caracteres de controle e quebras de linha do texto viram espaço (CUE-05, Edge Cases)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.ReplacesControlCharactersAndLineBreaks

**C24** - Iniciar outra captura com a janela aberta limpa o texto da sessão anterior (CUE-05, Edge Cases)
Proof: walk - com a janela aberta, parar, iniciar de novo e ver só o texto da nova sessão

**C25** - Abrir a janela com muitos segmentos mantém a UI responsiva e a captura não trava (CUE-05, Edge Cases)
Proof: walk - com a captura rodando por alguns minutos, abrir a janela e ver que ela aparece e as falas seguem entrando

**C26** - Em `Both`, a fala melhorada aparece com o original acima e o texto melhorado logo abaixo (CUE-05, AC 7)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.UpgradeReplacesTheRawLineWithTheImprovedOneKeepingTheOrder

**C27** - Em `ImprovedOnly`, a fala crua fica oculta até ser melhorada e então aparece só com o texto melhorado (CUE-05, AC 7)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.ImprovedOnlyHidesTheRawLineUntilItIsImproved

**C28** - Em `ImprovedOnly`, as falas melhoradas mantêm a ordem por instante (CUE-05, AC 7)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.ImprovedOnlyKeepsTheOrderAmongTheImprovedLines

**C29** - Os dois valores são lidos sem diferenciar maiúsculas, e vazio vale `Both` (CUE-05, AC 7)
Proof: run unit | Passed Cue.Tests.Application.TranscriptDisplayTests.ParsesTheTwoModesIgnoringCase

**C30** - Um valor desconhecido vale `Both` e é sinalizado para o aviso no log (CUE-05, AC 8)
Proof: run unit | Passed Cue.Tests.Application.TranscriptDisplayTests.AnUnknownValueFallsBackToBothAndIsReported

---

## Handoff

The feature's live state, written as it happens - a compaction gives no warning.

**Settled mid-build:** none
**Dispatched:** Verifier (round 1) sobre HEAD 5f0a4a1, returned: FAIL com 7 achados; 6 fechados em c55d4a4, o sétimo (as cinco caminhadas) fica com o usuário; sem batch workers (execução inline).
**Walked:** NÃO FEITA para C1, C2, C7, C24 e C25 (exigem a bandeja, a janela e a captura real na máquina do usuário). Feito apenas: `Cue.Host` executado por 12 s com o DI novo (SessionFeed, MeetingSession, SuggestionCycle): sobe sem erro no log. A janela, o menu e as falas reais NÃO foram vistos.

---

## Phase Execution Map

```
Phase 1 → Phase 2

Phase 1:  T1 ------→ T2 ------→ T3 ------→ T4 ------→ T5
Phase 2:  T5 ------→ T6 ------→ T7
```
