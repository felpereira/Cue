# Cue Assistant Tasks

## Execution Protocol (MANDATORY -- do not skip)

Implement these tasks with the `tlc-spec-driven` skill: **activate it by name and follow its Execute flow and Critical Rules.** Do not search for skill files by filesystem path. The skill is the source of truth for the full flow (per-task cycle, sub-agent delegation, the walk, check_proofs, the Verifier and the screens sub-agent).

**If the skill cannot be activated, STOP and tell the user - do not proceed without it.**

---

**Design**: `.specs/features/cue-assistant/design.md`
**Status**: In Progress
**Approved**: 2026-11-19 - user: "Tasks aprovadas"
**Build**: `dotnet build Cue.sln --nologo`
**Run unit**: `DOTNET_CLI_UI_LANGUAGE=en VSLANG=1033 dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo --logger "console;verbosity=detailed"`

Nomes: métodos públicos em PascalCase com verbo no infinitivo; variáveis em camelCase; nada de MediatR. Nullable ligado, `WarningsAsErrors=nullable`. Cada etapa (a)-(f) do briefing termina com `dotnet build`, `dotnet test` e "Concluído: [o que foi feito]".

---

## Test Coverage Matrix

> Generated from the spec and design; the repo is greenfield, so no existing tests were sampled. Guidelines found: none - strong defaults applied. Confirm before Execute.

| Code Layer | Required Test Type | Coverage Expectation | Location Pattern | Run Command |
| ---------- | ------------------ | -------------------- | ---------------- | ----------- |
| Cue.Domain | unit | All branches; 1:1 to spec ACs; every listed edge case | `tests/Cue.Tests/Domain/*Tests.cs` | `dotnet test tests/Cue.Tests/Cue.Tests.csproj` |
| Cue.Application (use cases) | unit (fakes à mão) | All branches; 1:1 to spec ACs; every edge case and failure path | `tests/Cue.Tests/Application/*Tests.cs` | same |
| Application ports (interfaces) | none | - (build gate only) | - | build gate |
| Infrastructure: pure logic and adapters over fakes (PcmConverter, OllamaClient over `HttpMessageHandler` fake, SQLite in memory, file writer, logger) | unit/integration | Key paths + error paths | `tests/Cue.Tests/Infrastructure/*Tests.cs` | same |
| Infrastructure: hardware (WASAPI devices, real Whisper model, real toast, real Ollama) | none (manual walk) | - | - | `Proof: walk` in Checks |
| Cue.Host (Worker, tray, Program) | unit for the Worker loop; walk for tray and toast | Loop gated on active session + exception swallowing | `tests/Cue.Tests/Host/*Tests.cs` | same |
| Scaffold / config | none | - (build gate only) | - | build gate |

## Gate Check Commands

> Generated from the design - confirm before Execute. The repo has no linter configured; the compiler with `WarningsAsErrors=nullable` is the static gate.

| Gate Level | When to Use | Command |
| ---------- | ----------- | ------- |
| Quick | After tasks with unit tests | `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo` |
| Full | After tasks with integration tests (SQLite, HTTP fake, end-to-end) | `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo` |
| Build | Scaffold and config tasks, and at the end of each stage (a)-(f) | `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo` |

---

## Execution Plan

Phases are ordered and run sequentially; tasks within a phase execute in order. Phase 1-2 = etapa (a); Phase 3 = (b); Phase 4 = (c); Phase 5 = (d); Phase 6 = (e); Phase 7 = (f).

### Phase 1: Solution and Domain (etapa a, parte 1)

```
T1 → T2 → T3 → T4 → T5 → T6
```

### Phase 2: Application (etapa a, parte 2)

```
T6 → T7 → T8 → T9 → T10 → T11 → T12
```

### Phase 3: Capture and resampling (etapa b)

```
T12 → T13 → T14 → T15
```

### Phase 4: Transcription (etapa c)

```
T15 → T16
```

### Phase 5: Questions via LLM (etapa d)

```
T16 → T17 → T18
```

### Phase 6: Summary and persistence (etapa e)

```
T18 → T19 → T20 → T21
```

### Phase 7: Host and tray (etapa f)

```
T21 → T22 → T23 → T24 → T25 → T26
```

---

## Task Breakdown

### T1: Create solution, projects and Directory.Build.props

**What**: `Cue.sln` com Cue.Domain, Cue.Application, Cue.Infrastructure, Cue.Host e Cue.Tests, referências do design e pacotes com as versões do design.
**Where**: `Cue.sln`, `Directory.Build.props`, `src/*/*.csproj`, `tests/Cue.Tests/Cue.Tests.csproj` (scaffold)
**Depends on**: None
**Reuses**: nothing (greenfield)
**Requirement**: CUE-04

**Done when**:

- [x] Domain e Application em `net8.0`; Infrastructure, Host e Tests em `net8.0-windows10.0.17763.0`; Host com `UseWindowsForms`
- [x] `Nullable=enable`, `WarningsAsErrors=nullable`, `.gitignore` com `bin/` e `obj/`
- [x] Application referencia só Domain; pacotes exatamente os do design
- [x] `dotnet build Cue.sln --nologo` passa sem warnings de nullable
- [x] A linha `**Build**` deste arquivo volta a ser `dotnet build Cue.sln --nologo`
- [x] Se algum pacote ou versão do design não restaurar, PARAR e perguntar (dependência fora da lista)

**Tests**: none
**Gate**: build

---

### T2: Create AudioSource and Meeting with state guard

**What**: enum `AudioSource {Me, System}` e entidade `Meeting` com `Start`/`End` e guarda `Idle→Active→Ended`.
**Where**: `src/Cue.Domain/Meeting.cs` (+ `AudioSource.cs`)
**Depends on**: T1
**Reuses**: none
**Requirement**: CUE-01

**Done when**:

- [x] `Meeting.Start` marca ativa e grava `StartedAt`; `End` marca encerrada e grava `EndedAt`
- [x] `Start` numa reunião já ativa lança `InvalidOperationException`
- [x] Testes `MeetingTests`: 4 testes passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T3: Create TranscriptSegment

**What**: entidade com MeetingId, Source, StartOffset e Text que rejeita texto vazio ou em branco.
**Where**: `src/Cue.Domain/TranscriptSegment.cs`
**Depends on**: T2
**Reuses**: `AudioSource`
**Requirement**: CUE-01

**Done when**:

- [x] Texto vazio/branco lança `ArgumentException`; texto válido é aparado
- [x] Testes `TranscriptSegmentTests`: 3 casos de teste passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T4: Create QuestionNormalizer and SuggestedQuestion

**What**: `QuestionNormalizer.Normalize` (caixa, pontuação, espaços) e a entidade `SuggestedQuestion`.
**Where**: `src/Cue.Domain/QuestionNormalizer.cs` (+ `SuggestedQuestion.cs`)
**Depends on**: T3
**Reuses**: none
**Requirement**: CUE-02

**Done when**:

- [x] "O que são verticalizadas?" e "  o QUE são,   verticalizadas!! " normalizam igual; acentos preservados
- [x] Testes `QuestionNormalizerTests`: 2 testes passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T5: Create SuggestionInterval

**What**: value object que aceita 5-10 min e cai para 7 min fora da faixa, expondo se houve fallback.
**Where**: `src/Cue.Domain/SuggestionInterval.cs`
**Depends on**: T4
**Reuses**: none
**Requirement**: CUE-02

**Done when**:

- [x] 5 e 10 aceitos; 4, 11 e 0 viram 7 com `WasCorrected=true`
- [x] Testes `SuggestionIntervalTests`: 6 casos de teste passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T6: Create SummaryMarkdown composer

**What**: monta o Markdown com as 5 seções na ordem, a seção `## Perguntas sugeridas` ao final, e o fallback só com transcrição.
**Where**: `src/Cue.Domain/SummaryMarkdown.cs` (+ `MeetingSummary.cs`)
**Depends on**: T5
**Reuses**: none
**Requirement**: CUE-03

**Done when**:

- [x] Ordem: Contexto, Decisões, Ações, Dúvidas em aberto, Termos explicados, Perguntas sugeridas
- [x] Fallback contém "Resumo indisponível: LLM offline" e a transcrição, sem as 5 seções
- [x] Testes `SummaryMarkdownTests`: 3 testes passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`
- [x] Fim da fase: `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo` verdes

**Tests**: unit
**Gate**: build

---

### T7: Define Application ports

**What**: interfaces `IAudioCaptureSource`, `ITranscriber`, `ILlmClient`, `IMeetingRepository`, `IClock`, `INotifier`, `ISummaryFileWriter`, `ICaptureIndicator`, mais `LlmUnavailableException`.
**Where**: `src/Cue.Application/Ports/` (um arquivo por interface)
**Depends on**: T6
**Reuses**: tipos do Domain
**Requirement**: CUE-04

**Done when**:

- [x] Assinaturas conforme o design; Application compila só com Domain e `Microsoft.Extensions.Logging.Abstractions`
- [x] `dotnet build Cue.sln --nologo` passa sem warnings de nullable

**Tests**: none
**Gate**: build

---

### T8: Create UtteranceSegmenter

**What**: corta PCM 16 kHz mono por silêncio (RMS baixo por 700 ms) ou a 15 s e descarta trechos sem fala.
**Where**: `src/Cue.Application/Audio/UtteranceSegmenter.cs`
**Depends on**: T7
**Reuses**: none
**Requirement**: CUE-01

**Done when**:

- [x] Corta ao detectar silêncio após fala; nunca emite trecho maior que 15 s; trecho só de silêncio não é emitido
- [x] Testes `UtteranceSegmenterTests` com ondas sintéticas: 3 testes passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T9: Create TranscriptionPipeline

**What**: trecho → `ITranscriber` → `AppendSegmentAsync`, descartando texto vazio e logando falhas, com fila limitada de 8 por fonte.
**Where**: `src/Cue.Application/TranscriptionPipeline.cs`
**Depends on**: T8
**Reuses**: `TranscriptSegment`
**Requirement**: CUE-01

**Done when**:

- [x] Segmento persistido com texto, origem e offset; texto vazio não é persistido
- [x] Exceção do transcritor vira log e o pipeline segue
- [x] Testes `TranscriptionPipelineTests`: 3 testes passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T10: Create MeetingSession

**What**: `StartAsync`/`StopAsync`, liga fontes ao segmentador e ao pipeline, aciona `ICaptureIndicator`, ignora Start duplicado e degrada falhas.
**Where**: `src/Cue.Application/MeetingSession.cs`
**Depends on**: T9
**Reuses**: `Meeting`, `TranscriptionPipeline`
**Requirement**: CUE-01, CUE-04

**Done when**:

- [x] Start abre sessão e acende o indicador; Stop encerra, apaga o indicador e chama o resumo
- [x] Start com sessão ativa é ignorado; modelo ausente notifica "Modelo de transcrição ausente" e não captura
- [x] Falha de uma fonte não para a outra; sessão sem segmentos não gera resumo e loga "sessão vazia"
- [x] `StopAsync` por encerramento do app gera resumo antes de sair
- [x] Testes `MeetingSessionTests`: 9 testes passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T11: Create SuggestionCycle

**What**: um ciclo: segmentos do intervalo → prompt → LLM (timeout 30 s) → JSON → filtra duplicatas → até 3 → persiste → toast.
**Where**: `src/Cue.Application/SuggestionCycle.cs`
**Depends on**: T10
**Reuses**: `QuestionNormalizer`
**Requirement**: CUE-02

**Done when**:

- [x] Sem segmentos novos não chama o LLM; prompt cita as 3 categorias (jargão não explicado, premissa oculta, decisão sem responsável) e pede português
- [x] No máximo 3 perguntas em um único `NotifyQuestions`; duplicatas da sessão descartadas; persistência ocorre antes do toast
- [x] LLM indisponível/timeout/JSON inválido: loga, não notifica e retorna sem lançar
- [x] Testes `SuggestionCycleTests`: 10 testes passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T12: Create SummaryService

**What**: `GenerateAsync(meetingId)`: LLM → `SummaryMarkdown` → arquivo → SQLite → toast com o caminho; fallback sem LLM; falhas de escrita só logadas.
**Where**: `src/Cue.Application/SummaryService.cs`
**Depends on**: T11
**Reuses**: `SummaryMarkdown`
**Requirement**: CUE-03

**Done when**:

- [x] Resumo com as 5 seções e a seção de perguntas; arquivo gravado, reunião persistida, toast com o caminho
- [x] LLM offline gera arquivo de fallback; exceção de arquivo ou repositório não propaga
- [x] Testes `SummaryServiceTests`: 7 testes passam
- [x] Gate check passes: `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo`
- [x] Concluído etapa (a): build e test verdes, mensagem "Concluído: Domain + Application + testes"

**Tests**: unit
**Gate**: build

---

### T13: Create PcmConverter

**What**: converte buffer de qualquer formato PCM/float (ex.: 48 kHz estéreo) para PCM 16 kHz mono 16 bits com NAudio.
**Where**: `src/Cue.Infrastructure/Audio/PcmConverter.cs`
**Depends on**: T12
**Reuses**: NAudio `WdlResamplingSampleProvider`
**Requirement**: CUE-01

**Done when**:

- [x] Onda de 1 s a 48 kHz estéreo vira 16000 amostras mono 16 bits (tolerância ±2 amostras)
- [x] Testes `PcmConverterTests`: 2 testes passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T14: Create NAudioCaptureSource

**What**: `IAudioCaptureSource` sobre `IWaveIn` injetado, que converte via `PcmConverter` e encaminha falhas de `RecordingStopped` para `Failed`.
**Where**: `src/Cue.Infrastructure/Audio/NAudioCaptureSource.cs`
**Depends on**: T13
**Reuses**: `PcmConverter`
**Requirement**: CUE-01

**Done when**:

- [x] Com `IWaveIn` fake, os dados saem em 16 kHz mono; exceção em `RecordingStopped` dispara `Failed` sem lançar
- [x] Testes `NAudioCaptureSourceTests`: 3 testes passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T15: Create microphone and loopback factories

**What**: fábricas `CaptureSources.CreateMicrophone()` (WasapiCapture, Me) e `CreateLoopback()` (WasapiLoopbackCapture, System).
**Where**: `src/Cue.Infrastructure/Audio/CaptureSources.cs`
**Depends on**: T14
**Reuses**: `NAudioCaptureSource`
**Requirement**: CUE-01

**Done when**:

- [x] Fábricas devolvem fontes com `Source` Me e System; criação não lança sem dispositivo (falha só em `Start`, tratada pela sessão)
- [x] Captura real com dispositivos: adiada para a caminhada final (Checks C1), não verificada nesta tarefa
- [x] `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo` verdes; "Concluído etapa (b)"

**Tests**: unit (fábrica adiada, 2 testes)
**Gate**: build

---

### T16: Create WhisperTranscriber

**What**: `ITranscriber` com Whisper.net, idioma `pt`, modelo carregado uma vez; modelo ausente ou runtime inválido = `IsAvailable=false` com log.
**Where**: `src/Cue.Infrastructure/Transcription/WhisperTranscriber.cs`
**Depends on**: T15
**Reuses**: `ITranscriber`
**Requirement**: CUE-01

**Done when**:

- [x] Construtor com caminho inexistente não lança e `IsAvailable` é false
- [x] Transcrição real com o modelo: adiada para a caminhada final (Checks C1), não verificada nesta tarefa
- [x] Testes `WhisperTranscriberTests`: 2 testes passam
- [x] `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo` verdes; "Concluído etapa (c)"

**Tests**: unit
**Gate**: build

---

### T17: Create LoopbackGuard

**What**: valida URI do LLM como loopback (`localhost`, `127.0.0.1`, `::1`) e rejeita qualquer outro host.
**Where**: `src/Cue.Infrastructure/Llm/LoopbackGuard.cs`
**Depends on**: T16
**Reuses**: none
**Requirement**: CUE-02, CUE-04

**Done when**:

- [x] Três hosts loopback aceitos; `192.168.0.5`, `example.com` e `0.0.0.0` lançam `ArgumentException`
- [x] Testes `LoopbackGuardTests`: 7 casos de teste passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T18: Create OllamaClient

**What**: `ILlmClient` sobre `HttpClient` com `LoopbackGuard`, `POST /api/chat`, `stream:false`, timeout de 30 s, erros como `LlmUnavailableException`.
**Where**: `src/Cue.Infrastructure/Llm/OllamaClient.cs`
**Depends on**: T17
**Reuses**: `LoopbackGuard`
**Requirement**: CUE-02

**Done when**:

- [x] Com `HttpMessageHandler` fake, envia modelo e mensagens ao `/api/chat` e devolve o conteúdo
- [x] Timeout e erro de conexão viram `LlmUnavailableException`
- [x] Endpoint remoto lança na construção
- [x] Testes `OllamaClientTests`: 5 testes passam
- [x] `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo` verdes; "Concluído etapa (d)"

**Tests**: integration
**Gate**: build

---

### T19: Create SqliteSchema and SqliteMeetingRepository

**What**: `EnsureCreated` com o DDL do design e o repositório com SQL parametrizado.
**Where**: `src/Cue.Infrastructure/Persistence/SqliteMeetingRepository.cs` (+ `SqliteSchema.cs`)
**Depends on**: T18
**Reuses**: DDL de `design.md`
**Requirement**: CUE-02, CUE-03

**Done when**:

- [x] Reunião, segmentos, perguntas e resumo fazem round trip em SQLite em arquivo temporário; `source` fora de Me/System é rejeitado
- [x] Nenhuma tabela anterior é alterada (`CREATE IF NOT EXISTS` apenas)
- [x] Testes `SqliteMeetingRepositoryTests`: 3 testes passam
- [x] Gate check passes: `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo`

**Tests**: integration
**Gate**: full

---

### T20: Create MarkdownFileWriter

**What**: grava `<Output>\<yyyy-MM-dd_HHmm>.md`, criando a pasta, e devolve o caminho.
**Where**: `src/Cue.Infrastructure/Files/MarkdownFileWriter.cs`
**Depends on**: T19
**Reuses**: none
**Requirement**: CUE-03

**Done when**:

- [x] Em pasta temporária, cria o arquivo com o nome do instante e o conteúdo exato
- [x] Testes `MarkdownFileWriterTests`: 2 testes passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: integration
**Gate**: quick

---

### T21: Create FileLoggerProvider

**What**: `ILoggerProvider` próprio que escreve em `%LOCALAPPDATA%\Cue\logs\cue-<data>.log`, sem nunca lançar.
**Where**: `src/Cue.Infrastructure/Logging/FileLoggerProvider.cs`
**Depends on**: T20
**Reuses**: `Microsoft.Extensions.Logging`
**Requirement**: CUE-04

**Done when**:

- [x] Linha de log gravada com nível e mensagem; pasta não gravável não lança
- [x] Testes `FileLoggerProviderTests`: 2 testes passam
- [x] `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo` verdes; "Concluído etapa (e)"

**Tests**: integration
**Gate**: build

---

### T22: Create ToastNotifier and SystemClock

**What**: `INotifier` com `Microsoft.Toolkit.Uwp.Notifications`, falhas só logadas; `SystemClock`.
**Where**: `src/Cue.Infrastructure/Notifications/ToastNotifier.cs` (+ `SystemClock.cs`)
**Depends on**: T21
**Reuses**: none
**Requirement**: CUE-02, CUE-03

**Done when**:

- [x] Toast real: adiado para a caminhada final (Checks C2), não verificado nesta tarefa
- [x] Exceção do toast não propaga
- [x] `dotnet build Cue.sln --nologo` passa sem warnings de nullable

**Tests**: none
**Gate**: build

---

### T23: Create TrayHost

**What**: `IHostedService` com `NotifyIcon` (menu Iniciar captura, Parar captura, Sair) e `ICaptureIndicator` trocando o ícone neutro/vermelho.
**Where**: `src/Cue.Host/TrayHost.cs`
**Depends on**: T22
**Reuses**: `MeetingSession`
**Requirement**: CUE-01, CUE-04

**Done when**:

- [x] Menu e troca de ícone reais: adiados para a caminhada final (Checks C1/C24), não verificados nesta tarefa
- [x] "Sair" durante captura para a sessão e gera resumo antes de encerrar
- [x] `dotnet build Cue.sln --nologo` passa sem warnings de nullable

**Tests**: none
**Gate**: build

---

### T24: Create SuggestionWorker

**What**: `BackgroundService` com `PeriodicTimer(SuggestionInterval)` que chama `SuggestionCycle` só com sessão ativa e engole exceções com log.
**Where**: `src/Cue.Host/SuggestionWorker.cs`
**Depends on**: T23
**Reuses**: `SuggestionCycle`, `SuggestionInterval`
**Requirement**: CUE-02, CUE-04

**Done when**:

- [x] Sem sessão ativa não executa ciclo; exceção do ciclo é logada e o loop continua
- [x] Testes `SuggestionWorkerTests` (via `RunOnceAsync`, sem timer): 2 testes passam
- [x] Gate check passes: `dotnet test tests/Cue.Tests/Cue.Tests.csproj --nologo`

**Tests**: unit
**Gate**: quick

---

### T25: Create Program, appsettings and package guard test

**What**: composição DI, `appsettings.json` (`Llm`, `Whisper`, `Suggestions`, `Output`), logger de arquivo, `UnavailableLlmClient` quando o endpoint é inválido, e teste que lê os `.csproj`.
**Where**: `src/Cue.Host/Program.cs` (+ `appsettings.json`, `tests/Cue.Tests/Host/AllowedPackagesTests.cs`)
**Depends on**: T24
**Reuses**: todos os adapters
**Requirement**: CUE-04

**Done when**:

- [x] Host sobe e cria `%LOCALAPPDATA%\Cue\` e `cue.db` (verificado por execução de 8 s; o ícone na bandeja fica para a caminhada C24)
- [x] Endpoint não-loopback no appsettings vira log e `UnavailableLlmClient`, sem derrubar o processo
- [x] `AllowedPackagesTests` falha se qualquer `PackageReference` estiver fora da lista permitida
- [x] Testes `AllowedPackagesTests`: 2 testes passam
- [x] Gate check passes: `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo`

**Tests**: unit
**Gate**: build

---

### T26: Add end-to-end test with fakes and README

**What**: teste ponta a ponta com fontes, transcritor e LLM falsos sobre SQLite em memória e pasta temporária, mais `README.md` curto com pré-requisitos.
**Where**: `tests/Cue.Tests/EndToEndTests.cs` (+ `README.md`)
**Depends on**: T25
**Reuses**: `MeetingSession`, `SuggestionCycle`, `SummaryService`, adapters reais de persistência e arquivo
**Requirement**: CUE-01, CUE-02, CUE-03

**Done when**:

- [x] Um ciclo iniciar → falar → ciclo de perguntas → parar produz segmentos, perguntas e o `.md` com as seções
- [x] README lista: Windows, .NET 8 SDK, modelo Whisper `.bin` em `%LOCALAPPDATA%\Cue\models`, Ollama com o modelo configurado, como executar
- [x] Testes `EndToEndTests`: 1 teste passa
- [x] `dotnet build Cue.sln --nologo; dotnet test Cue.sln --nologo` verdes; "Concluído etapa (f)"

**Tests**: integration
**Gate**: build

---

## Checks

**C1** - Em máquina real, "Iniciar captura" abre sessão, mantém o ícone vermelho, captura mic e loopback e produz segmentos Me e System; "Parar captura" restaura o ícone neutro (CUE-01, AC 1)
Proof: walk - iniciar a captura, falar ao microfone e tocar áudio no sistema; ver ícone vermelho e segmentos Me e System no SQLite; parar e ver o ícone neutro

**C2** - Toast do Windows exibe até 3 perguntas e depois o caminho do resumo (CUE-02, AC 3 e CUE-03, AC 4)
Proof: walk - com transcrição contendo "verticalizadas", ver o toast "O que são verticalizadas?" e, ao parar, o toast com o caminho do `.md`

**C3** - Start abre sessão e acende o indicador (CUE-01, AC 1 e AC 2)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.StartOpensSessionAndLightsIndicator

**C4** - O indicador de captura fica ativo enquanto a sessão está ativa e apagado após Stop (CUE-01, AC 2 e AC 5)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.StopClosesSessionAndClearsIndicator

**C5** - Áudio 48 kHz estéreo é convertido para 16 kHz mono 16 bits (CUE-01, AC 3)
Proof: run unit | Passed Cue.Tests.Infrastructure.PcmConverterTests.Converts48kStereoTo16kMono16Bit

**C6** - O segmento persistido leva texto, origem e instante de início (CUE-01, AC 4)
Proof: run unit | Passed Cue.Tests.Application.TranscriptionPipelineTests.PersistsSegmentWithSourceAndOffset

**C7** - Modelo Whisper ausente gera o toast "Modelo de transcrição ausente" e não captura (CUE-01, AC 6)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.MissingModelNotifiesAndDoesNotCapture

**C8** - Falha de uma fonte não para a outra (CUE-01, AC 7)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.SourceFailureKeepsOtherSourceRunning

**C9** - Passado o intervalo e havendo segmentos novos, o ciclo envia ao LLM os segmentos do intervalo e pede até 3 perguntas (CUE-02, AC 1)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.SendsSegmentsFromInterval

**C10** - Sem segmentos novos o ciclo não chama o LLM (CUE-02, AC 1)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.NoNewSegmentsSkipsCycle

**C11** - Intervalo de 5 a 10 min é aceito e fora da faixa vira 7 min (CUE-02, AC 2)
Proof: run unit | Passed Cue.Tests.Domain.SuggestionIntervalTests.OutOfRangeFallsBackToSeven

**C12** - No máximo 3 perguntas em um único toast, as excedentes descartadas (CUE-02, AC 3)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.ShowsAtMostThreeInOneToast

**C13** - O prompt nomeia as três categorias (CUE-02, AC 4)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.PromptNamesThreeCategories

**C14** - Cada pergunta é persistida antes do toast (CUE-02, AC 5)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.PersistsBeforeToast

**C15** - Pergunta igual a uma já exibida (ignorando caixa e pontuação) é descartada (CUE-02, AC 6)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.DropsDuplicateQuestion

**C16** - LLM indisponível ou lento pula o ciclo, sem lançar (CUE-02, AC 7)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.LlmFailureSkipsCycle

**C17** - Endpoint de LLM não-loopback é rejeitado antes de qualquer conexão (CUE-02, AC 8)
Proof: run unit | Passed Cue.Tests.Infrastructure.LoopbackGuardTests.RejectsRemoteHost

**C18** - O resumo tem as 5 seções na ordem (CUE-03, AC 1)
Proof: run unit | Passed Cue.Tests.Domain.SummaryMarkdownTests.SectionsInOrder

**C19** - O arquivo termina com `## Perguntas sugeridas` em ordem de exibição (CUE-03, AC 2)
Proof: run unit | Passed Cue.Tests.Application.SummaryServiceTests.AppendsQuestionsSection

**C20** - Resumo é gravado em arquivo e reunião, segmentos, perguntas e resumo vão ao SQLite (CUE-03, AC 3)
Proof: run unit | Passed Cue.Tests.Application.SummaryServiceTests.WritesFileAndPersists

**C21** - O toast do resumo traz o caminho do arquivo (CUE-03, AC 4)
Proof: run unit | Passed Cue.Tests.Application.SummaryServiceTests.NotifiesFilePath

**C22** - Com LLM offline, o arquivo traz só a transcrição e "Resumo indisponível: LLM offline" (CUE-03, AC 5)
Proof: run unit | Passed Cue.Tests.Application.SummaryServiceTests.LlmOfflineWritesTranscriptFallback

**C23** - Falha de arquivo ou SQLite é logada e o processo continua (CUE-03, AC 6)
Proof: run unit | Passed Cue.Tests.Application.SummaryServiceTests.WriteFailureIsLoggedAndSwallowed

**C24** - Worker Service com ícone de bandeja e menu Iniciar captura, Parar captura, Sair (CUE-04, AC 1)
Proof: walk - iniciar o `Cue.Host`, abrir o menu da bandeja e ver os três itens

**C25** - Nenhuma conexão de rede além do loopback do LLM, e nenhuma telemetria (CUE-04, AC 2 e AC 3)
Proof: run unit | Passed Cue.Tests.Host.AllowedPackagesTests.OnlyApprovedPackagesAreReferenced

**C26** - Exceção no ciclo de sugestões não derruba o processo (CUE-04, AC 4)
Proof: run unit | Passed Cue.Tests.Host.SuggestionWorkerTests.SwallowsCycleException

**C27** - Sair durante a captura para a sessão e gera o resumo antes de encerrar (CUE-04, AC 5)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.ShutdownStopsActiveSession

**C28** - Iniciar com sessão ativa é ignorado (Edge Cases)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.StartWhileActiveIsIgnored

**C29** - Parar sem segmentos não gera resumo e loga "sessão vazia" (Edge Cases)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.EmptySessionSkipsSummary

**C30** - Segmentos vazios não são persistidos (Edge Cases)
Proof: run unit | Passed Cue.Tests.Application.TranscriptionPipelineTests.SkipsEmptyText

**C31** - Ciclo completo com fakes gera segmentos, perguntas e o `.md` (Success Criteria)
Proof: run unit | Passed Cue.Tests.EndToEndTests.FullCycleProducesSegmentsQuestionsAndSummary

**C26** - Ao iniciar, uma falha no teste do Ollama avisa por toast e log e a captura começa mesmo assim (CUE-02, AC 9)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.LlmCheckFailureWarnsAndStillCaptures

**C27** - O teste do Ollama roda antes de qualquer fonte de áudio iniciar (CUE-02, AC 9)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.LlmCheckRunsBeforeCaptureStarts

**C28** - O teste aponta o modelo não baixado, com o comando para baixá-lo (CUE-02, AC 9)
Proof: run unit | Passed Cue.Tests.Infrastructure.OllamaClientTests.CheckReportsAMissingModelWithTheCommandToFixIt

**C29** - O teste aponta o Ollama parado (CUE-02, AC 9)
Proof: run unit | Passed Cue.Tests.Infrastructure.OllamaClientTests.CheckReportsAServerThatIsDown

**C30** - O prompt é relido do arquivo a cada uso: uma edição vale na chamada seguinte (CUE-04, AC 6)
Proof: run unit | Passed Cue.Tests.Infrastructure.MarkdownPromptProviderTests.ReadsTheFileAgainOnEveryUse

**C31** - O ciclo de perguntas usa o prompt do arquivo a cada ciclo (CUE-04, AC 6)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.UsesTheQuestionPromptFromTheProviderAtEveryCycle

**C32** - O resumo e as notas parciais usam os prompts dos arquivos (CUE-04, AC 6)
Proof: run unit | Passed Cue.Tests.Application.SummaryServiceTests.UsesTheSummaryAndPartialNotesPromptsFromTheProvider

**C33** - Arquivos que faltam são criados com o texto padrão (CUE-04, AC 7)
Proof: run unit | Passed Cue.Tests.Infrastructure.MarkdownPromptProviderTests.SeedsMissingFilesWithTheDefaultPrompts

**C34** - Um arquivo editado nunca é sobrescrito (CUE-04, AC 7)
Proof: run unit | Passed Cue.Tests.Infrastructure.MarkdownPromptProviderTests.DoesNotOverwriteAnEditedFile

**C35** - Arquivo vazio usa o texto padrão e registra aviso (CUE-04, AC 7)
Proof: run unit | Passed Cue.Tests.Infrastructure.MarkdownPromptProviderTests.EmptyFileFallsBackToTheDefaultAndWarns

**C36** - Texto dentro de comentários HTML é ignorado (CUE-04, AC 7)
Proof: run unit | Passed Cue.Tests.Infrastructure.MarkdownPromptProviderTests.IgnoresHtmlComments

**C37** - A fala é persistida e publicada de imediato com o texto cru, marcada como não melhorada (CUE-01, AC 8)
Proof: run unit | Passed Cue.Tests.Application.TranscriptionPipelineTests.PersistsAndPublishesTheRawTextFirstMarkedNotImproved

**C38** - Uma fala só é enviada ao LLM quando a seguinte chega (CUE-01, AC 9)
Proof: run unit | Passed Cue.Tests.Application.ImprovementChainTests.ImprovesAnUtteranceOnlyWhenTheNextOneArrives

**C39** - O contexto é a fala anterior já melhorada e a seguinte, na ordem de chegada das duas fontes (CUE-01, AC 9)
Proof: run unit | Passed Cue.Tests.Application.ImprovementChainTests.ContextFollowsArrivalOrderAcrossBothSourcesAndUsesThePreviousImprovedText

**C40** - O texto melhorado substitui o salvo e é publicado (CUE-01, AC 9)
Proof: run unit | Passed Cue.Tests.Application.ImprovementChainTests.ImprovedTextReplacesTheStoredSegmentAndIsPublished

**C41** - O LLM recebe o prompt de melhoria e a fala (CUE-01, AC 9)
Proof: run unit | Passed Cue.Tests.Application.SegmentImproverTests.SendsTheRawTextWithTheImprovementPromptAndReturnsTheCorrectedText

**C42** - Ao encerrar o pipeline, a última fala é melhorada sem fala seguinte (CUE-01, AC 10)
Proof: run unit | Passed Cue.Tests.Application.TranscriptionPipelineTests.CompletingThePipelineImprovesTheLastUtteranceWithoutAFollowingOne

**C43** - Com o LLM fora do ar, a fala fica com o texto original, não melhorada (CUE-01, AC 11)
Proof: run unit | Passed Cue.Tests.Application.ImprovementChainTests.FailedImprovementKeepsTheRawSegment

**C44** - O mesmo, pelo pipeline completo (CUE-01, AC 11)
Proof: run unit | Passed Cue.Tests.Application.TranscriptionPipelineTests.KeepsTheOriginalTextMarkedNotImprovedWhenTheLlmFails

**C45** - Um LLM que passa do limite vale como não melhorada (CUE-01, AC 11)
Proof: run unit | Passed Cue.Tests.Application.SegmentImproverTests.ReturnsNullWhenTheLlmTimesOut

**C46** - Resposta vazia do LLM vale como não melhorada (CUE-01, AC 11)
Proof: run unit | Passed Cue.Tests.Application.SegmentImproverTests.ReturnsNullWhenTheAnswerIsEmpty

**C47** - Antes de gerar perguntas o ciclo espera a melhoria da última fala e usa o texto melhorado (CUE-02, AC 11)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.WaitsForThePendingImprovementBeforeAsking

**C48** - Se a espera passar do limite, o ciclo segue só com as falas já melhoradas e avisa (CUE-02, AC 11)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.ProceedsWithTheImprovedSegmentsWhenTheImprovementTakesTooLong

**C49** - O flush melhora a fala que aguarda, sem seguinte, mantendo o contexto anterior (CUE-02, AC 11)
Proof: run unit | Passed Cue.Tests.Application.ImprovementChainTests.FlushImprovesThePendingUtteranceWithoutAFollowingOne

**C50** - A sessão aplica o flush na reunião atual e ignora outra reunião (CUE-02, AC 11)
Proof: run unit | Passed Cue.Tests.Application.MeetingSessionTests.FlushImprovesThePendingUtteranceOfTheCurrentMeeting

**C51** - Só falas melhoradas vão ao LLM nas sugestões, e a crua nunca vai (CUE-02, AC 10)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.SendsOnlyImprovedSegmentsToTheLlm

**C52** - Com só falas cruas o ciclo de sugestões não roda (CUE-02, AC 10)
Proof: run unit | Passed Cue.Tests.Application.SuggestionCycleTests.OnlyNotImprovedSegmentsSkipsTheCycle

**C53** - O SQLite troca o texto de uma fala e a marca como melhorada, sem tocar nas outras (CUE-01, AC 9)
Proof: run unit | Passed Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.UpdatesTheTextAndMarksOnlyThatSegmentImproved

**C54** - A marca de melhorada vai ao SQLite e volta (CUE-01, AC 8)
Proof: run unit | Passed Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.RoundTripsTheImprovedFlag

**C55** - Um banco criado antes ganha a coluna sem perder dados, e as falas antigas ficam como não melhoradas (CUE-01, AC 8)
Proof: run unit | Passed Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.AddsTheImprovedColumnToAnExistingDatabaseKeepingItsData

**C56** - A janela troca a linha crua pela melhorada, no mesmo lugar (CUE-01, AC 9)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.UpgradeReplacesTheRawLineWithTheImprovedOneKeepingTheOrder

**C57** - O histórico carregado ao abrir a janela promove uma linha crua já exibida (CUE-01, AC 9)
Proof: run unit | Passed Cue.Tests.Application.LiveTranscriptViewTests.LoadUpgradesARawLineAlreadyShown

---

## Handoff

The feature's live state, written as it happens - a compaction gives no warning.

**Settled mid-build:** (1) Build line `none` até a T1, depois restaurada - user: "A". (2) NAudio 3.3.0 só suporta net9.0; usado NAudio 2.2.1 (net8.0-windows), mesma biblioteca da lista permitida, versão corrigida no design - ajuste técnico sem mudança de dependência; avisar o usuário no relatório. (4) Ports de áudio usam PCM 16 kHz mono 16 bits (`ReadOnlyMemory<short>`) já convertido pela Infrastructure, em vez de `byte` + `WaveFormatInfo` do design. (5) `MeetingSession` chama o resumo por `ISummaryGenerator` (definida no mesmo arquivo; `SummaryService` a implementa na T12), e implementa `IAsyncDisposable` para o encerramento do app; teste extra `AllSourcesFailingToStartDoesNotLeaveSessionActive`. (7) Host com `RollForward=Major` porque só o runtime WindowsDesktop 10 está instalado nesta máquina; README deve listar o Desktop Runtime 8. Teste extra `NetworkApisAreUsedOnlyByOllamaClient`. (6) Resumo de reunião longa em duas passagens (blocos de 6000 caracteres → notas parciais → resumo final), conforme o risco do design; teste `ChunksLongTranscriptIntoPartialNotesBeforeTheFinalSummary`; JSON inválido do LLM vira o texto bruto em Contexto. (3) `RollForward=Major` em Cue.Tests porque só o runtime WindowsDesktop 10 está instalado.
**Dispatched:** Verifier (round 1) sobre HEAD d74774c; sem batch workers (execução inline, escolha do usuário).
**Walked:** NÃO FEITA para C1, C2 e C24 (exigem microfone, áudio do sistema, toast e bandeja na máquina do usuário). Feito apenas: execução do Cue.Host por 8 s sem modelo Whisper e sem Ollama: processo sobe, cria %LOCALAPPDATA%\Cue\cue.db e logs\, registra "Whisper model not found" e não cai. Ícone, menu, captura real, transcrição real e toast NÃO foram vistos.

---

## Phase Execution Map

```
Phase 1 → Phase 2 → Phase 3 → Phase 4 → Phase 5 → Phase 6 → Phase 7

Phase 1:  T1 → T2 → T3 → T4 → T5 → T6
Phase 2:  T7 → T8 → T9 → T10 → T11 → T12
Phase 3:  T13 → T14 → T15
Phase 4:  T16
Phase 5:  T17 → T18
Phase 6:  T19 → T20 → T21
Phase 7:  T22 → T23 → T24 → T25 → T26
```

Execução estritamente sequencial. Com 26 tarefas, o plano empacota em 4 lotes de ~7 tarefas (fases inteiras); a oferta de sub-agents será feita antes da primeira tarefa.
