# Cue Assistant Design

**Spec**: `.specs/features/cue-assistant/spec.md`
**Status**: Approved - 2026-11-19 - user: "Design aprovado"

---

## Architecture Overview

Clean Architecture em 5 projetos. Application contém a orquestração e os ports; Infrastructure os implementa; Host só compõe (DI), hospeda o Worker e a bandeja. Greenfield: não há código a reaproveitar.

```mermaid
graph TD
    Host[Cue.Host: Worker + Tray + DI] --> App[Cue.Application: use cases + ports]
    Host --> Infra[Cue.Infrastructure: NAudio, Whisper, Ollama, SQLite, Toast, File]
    Infra --> App
    App --> Dom[Cue.Domain: entidades + regras puras]
    Tests[Cue.Tests] --> App
    Tests --> Infra
```

Fluxo de dados durante a captura:

```mermaid
flowchart LR
    Mic[Mic WASAPI] --> RS1[Resampler 16k mono]
    Sys[Loopback WASAPI] --> RS2[Resampler 16k mono]
    RS1 --> SEG1[UtteranceSegmenter Me]
    RS2 --> SEG2[UtteranceSegmenter System]
    SEG1 --> TR[ITranscriber]
    SEG2 --> TR
    TR --> REPO[(SQLite segments)]
    TR --> BUF[TranscriptBuffer]
    TICK[SuggestionTimer 7 min] --> SC[SuggestionCycle]
    BUF --> SC
    SC --> LLM[ILlmClient]
    SC --> REPO
    SC --> TOAST[INotifier toast]
    STOP[Parar captura] --> SUM[SummaryService]
    REPO --> SUM
    SUM --> LLM
    SUM --> FILE[ISummaryFileWriter .md]
    SUM --> REPO
    SUM --> TOAST
```

Sequência de "Parar captura": `MeetingSession.StopAsync` → para os `IAudioCaptureSource` → drena transcrições pendentes → `SummaryService.GenerateAsync` → grava arquivo → persiste → toast com o caminho.

---

## Revisão: teste do LLM ao iniciar

User: "adicione um teste na LLM antes de iniciar a transcrição". Port novo `ILlmHealthCheck.CheckAsync` (devolve `null` se pronto, ou o motivo). `OllamaClient` consulta `GET /api/tags` e confere o modelo configurado; `UnavailableLlmClient` devolve o motivo da rejeição. `MeetingSession.StartAsync` chama o teste (limite de 5 s) depois da checagem do modelo Whisper e antes de abrir as fontes; falha vira log, toast e `Warning` no `SessionFeed`, e a captura segue.

---

## Revisão: prompts em arquivos .md

User: "transformasse todos os prompts em arquivo.MD que eu possa editar a qualquer momento antes de iniciar". Port novo `IPromptProvider.Get(PromptKind)` no Application; os textos padrão ficam em `PromptDefaults`. `MarkdownPromptProvider` (Infrastructure) lê `perguntas.md`, `resumo.md` e `notas-parciais.md` de `Prompts:Directory` a cada uso, cria o que faltar com o texto padrão sob um comentário HTML de instruções e nunca sobrescreve. `SuggestionCycle` e `SummaryService` recebem o provedor como último parâmetro opcional (sem provedor, valem os padrões).

---

## Revisão: melhoria de cada fala pelo LLM, com atraso de uma fala

User: "processamento com atraso de uma frase [...] a frase 2 [serve] como contexto [...] Na hora de gerar as perguntas, o sistema usa somente as frases já melhoradas". Respostas: salva e exibida crua depois trocada; ordem de chegada das duas fontes juntas; contexto N-1 já melhorada mais N+1. Substitui a primeira versão ("só depois de melhorada").

- `TranscriptionPipeline`: Whisper, depois persiste e publica o texto cru (`IsImproved = false`) e entrega o segmento ao `ImprovementChain`.
- `ImprovementChain` (Application): um único worker (canal) mantém a ordem de chegada das duas fontes. Ao chegar o trecho N+1, melhora o N com contexto (N-1 já melhorado, N+1 cru), chama `IMeetingRepository.UpdateSegmentAsync` e publica `SessionFeed.SegmentImproved`. `FlushAsync` melhora o trecho que aguarda, sem seguinte, e espera a fila esvaziar; `CompleteAsync` faz o flush e encerra (usado ao parar, antes do resumo).
- `SegmentImprover` monta a mensagem rotulada (Fala anterior / Fala a corrigir / Fala seguinte) e devolve o texto melhorado ou `null` (falha, 20 s, vazio). Sem contexto, envia só o texto.
- `IImprovementFlush` (Application) é implementado por `MeetingSession`; `SuggestionCycle` chama `FlushAsync` antes de ler os segmentos (limite de 60 s) e usa só os `IsImproved`.
- `LiveTranscriptView.Upgrade` troca a linha crua pela melhorada (chave: origem e milissegundos); `Load` também promove uma linha crua já exibida. A janela redesenha ao receber `SegmentImproved`.
- SQLite: `UPDATE segments SET text, improved WHERE meeting_id, source, start_offset_ms`. A coluna `improved` e a migração por `ALTER TABLE` seguem como na primeira versão (aprovadas: "Nova coluna na tabela de falas").
- Riscos: (1) uma fala fica crua até a seguinte chegar, ou até o flush das sugestões ou da parada; (2) a fila do worker cresce se o LLM for mais lento que a fala, e o flush das sugestões espera por ela (até 60 s); (3) o flush melhora a fala sem seguinte, então ela perde esse contexto.

---

## Code Reuse Analysis

Greenfield: nada no repositório a reaproveitar. Reuso é de bibliotecas (tabela de pacotes) e de um único padrão: ports no Application, adapters no Infrastructure.

### Integration Points

| System | Integration Method |
| ------ | ------------------ |
| Ollama | `POST http://localhost:11434/api/chat` (`stream:false`, `format` JSON para perguntas) via `HttpClient`, host validado como loopback |
| WASAPI | NAudio `WasapiCapture` (mic padrão) e `WasapiLoopbackCapture` (saída padrão) |
| Whisper | Whisper.net `WhisperFactory.FromPath(modelo)` + `.bin` local, idioma `pt` |
| SQLite | `Microsoft.Data.Sqlite`, SQL parametrizado, sem ORM |
| Windows toast | `Microsoft.Toolkit.Uwp.Notifications` (`ToastContentBuilder`) |
| Bandeja | `System.Windows.Forms.NotifyIcon` (framework, sem NuGet) |

---

## Project Structure

```
Cue.sln
src/
  Cue.Domain/          (net8.0)
  Cue.Application/     (net8.0)  -> Domain
  Cue.Infrastructure/  (net8.0-windows10.0.17763.0) -> Application
  Cue.Host/            (net8.0-windows10.0.17763.0, UseWindowsForms) -> Application, Infrastructure
tests/
  Cue.Tests/           (net8.0-windows10.0.17763.0) -> Application, Infrastructure
```

`Directory.Build.props`: `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors` limitado a CS86xx (`<WarningsAsErrors>nullable</WarningsAsErrors>`). Os projetos Domain e Application ficam em `net8.0` puro, o que garante em compilação que não referenciam Windows.

## NuGet Packages (versões verificadas no nuget.org em 2026-11-19)

| Pacote | Versão | Projeto | Observação |
| ------ | ------ | ------- | ---------- |
| NAudio | 2.2.1 | Infrastructure | WASAPI + resampling (`WdlResamplingSampleProvider`); 3.x exige net9.0, por isso 2.2.1 |
| Whisper.net | 1.9.1 | Infrastructure | |
| Whisper.net.Runtime | 1.9.1 | Infrastructure | runtime CPU; mesma versão do Whisper.net |
| Microsoft.Data.Sqlite | 8.0.34 | Infrastructure | linha 8.x para casar com net8.0 |
| Microsoft.Extensions.Hosting | 8.0.1 | Host | Worker Service, DI, logging, config |
| Microsoft.Toolkit.Uwp.Notifications | 7.1.3 | Infrastructure | toast; exige target `net8.0-windows10.0.17763.0` |
| xunit | 2.9.3 | Tests | |
| xunit.runner.visualstudio | 3.1.5 | Tests | |
| Microsoft.NET.Test.Sdk | 17.14.2 | Tests | |

Sem outros pacotes (sem Serilog, sem Moq, sem MediatR): fakes escritos à mão; logging em arquivo com um `ILoggerProvider` próprio de ~40 linhas. `Microsoft.Extensions.Logging.Abstractions` e `Configuration` chegam transitivamente via Hosting. O SDK instalado é o 10.0.402; o target continua `net8.0` (o targeting pack é restaurado do NuGet no primeiro build). Os pacotes foram conferidos só quanto à existência no nuget.org; compatibilidade real é confirmada no primeiro `dotnet build` da etapa (a).

---

## Components

### Cue.Domain

- **Purpose**: Entidades e regras puras, sem I/O.
- **Location**: `src/Cue.Domain/`
- **Types**:
  - `AudioSource` enum `{ Me, System }`
  - `Meeting` (Id, StartedAt, EndedAt?, Status) com `Start`/`End` e guarda de transição (`Idle→Active→Ended`)
  - `TranscriptSegment` (MeetingId, Source, StartOffset, Text) - rejeita texto vazio
  - `SuggestedQuestion` (MeetingId, Text, ShownAt) + `QuestionNormalizer.Normalize(text)` (caixa, pontuação, espaços) para o critério de duplicata
  - `MeetingSummary` (Markdown, GeneratedAt, IsFallback)
  - `SuggestionInterval` (value object): valida 30-600 s, senão 420 s (critério de configuração; revisado: "baixe para o minimo, possa colocar a cada 30 seguindos")
  - `SummaryMarkdown.Compose(sections, questions)` / `.ComposeFallback(transcript)` - monta as 5 seções na ordem + `## Perguntas sugeridas`
- **Dependencies**: nenhuma.

### Cue.Application (ports + use cases)

- **Purpose**: Orquestrar a reunião; depende só de Domain.
- **Location**: `src/Cue.Application/`
- **Ports**:
  - `IAudioCaptureSource` - `AudioSource Source`; `event Action<ReadOnlyMemory<byte>, WaveFormatInfo> DataAvailable`; `event Action<Exception> Failed`; `Start()`, `Stop()`
  - `ITranscriber` - `Task<string> TranscribeAsync(ReadOnlyMemory<float> pcm16kMono, CancellationToken ct)`; `bool IsAvailable`
  - `ILlmClient` - `Task<string> CompleteAsync(string system, string user, CancellationToken ct)`
  - `IMeetingRepository` - `SaveMeetingAsync`, `AppendSegmentAsync`, `AppendQuestionAsync`, `SaveSummaryAsync`, `ListSegmentsAsync(meetingId)`, `ListQuestionsAsync(meetingId)`
  - `IClock` - `DateTimeOffset UtcNow`
  - `INotifier` - `Notify(string title, IReadOnlyList<string> lines)` e `NotifyQuestions(IReadOnlyList<string>)`
  - `ISummaryFileWriter` - `Task<string> WriteAsync(DateTimeOffset startedAt, string markdown)` devolve o caminho
  - `ICaptureIndicator` - `SetActive(bool)` (o Host liga ao ícone da bandeja)
- **Use cases** (classes simples, sem MediatR):
  - `MeetingSession` - `StartAsync()` (ignora se já ativa), `StopAsync()`; mantém o estado e liga as fontes aos segmentadores
  - `UtteranceSegmenter` - recebe PCM 16 kHz mono, corta por silêncio (RMS < limiar por 700 ms) ou no máximo 15 s; descarta trechos sem fala
  - `TranscriptionPipeline` - segmento → `ITranscriber` → `AppendSegmentAsync`; descarta texto vazio; erro vira log
  - `SuggestionCycle` - `RunAsync(ct)`: pega segmentos desde o último ciclo, monta prompt, chama LLM com timeout de 30 s, parseia JSON, filtra duplicatas via `QuestionNormalizer`, trunca em 3, persiste cada pergunta e só então chama `INotifier.NotifyQuestions`
  - `SummaryService` - `GenerateAsync(meetingId)`: LLM → `SummaryMarkdown.Compose`; sem LLM → fallback; escreve arquivo, persiste, toast com o caminho
- **Dependencies**: Domain, `Microsoft.Extensions.Logging.Abstractions` (apenas `ILogger<T>`; ver decisão abaixo).

### Cue.Infrastructure

- **Purpose**: Adapters dos ports.
- **Location**: `src/Cue.Infrastructure/`
- **Classes**:
  - `Audio/MicrophoneCaptureSource`, `Audio/LoopbackCaptureSource` (NAudio) - convertem para PCM 16 kHz mono 16 bits: `WaveFormatConversion` + `WdlResamplingSampleProvider` + `ToMono`; `RecordingStopped` com exceção dispara `Failed`
  - `Transcription/WhisperTranscriber` - carrega o modelo uma vez; sem arquivo do modelo, `IsAvailable=false` e log (nunca lança no construtor)
  - `Llm/OllamaClient` - `LoopbackGuard.EnsureLoopback(uri)` no construtor (resolve `localhost`, `127.0.0.1`, `::1`; qualquer outro lança `ArgumentException`)
  - `Persistence/SqliteMeetingRepository` + `SqliteSchema.EnsureCreated()` (`CREATE TABLE IF NOT EXISTS`)
  - `Notifications/ToastNotifier`
  - `Files/MarkdownFileWriter` - `Documents\Cue\<yyyy-MM-dd_HHmm>.md`
  - `Logging/FileLoggerProvider` - `%LOCALAPPDATA%\Cue\logs\cue-<data>.log`
  - `SystemClock`
- **Dependencies**: Application + pacotes da tabela.

### Cue.Host

- **Purpose**: Composição e ciclo de vida.
- **Location**: `src/Cue.Host/`
- **Classes**:
  - `Program` - `Host.CreateApplicationBuilder`, registra serviços, `AddWindowsService` não usado (precisa de sessão de usuário para áudio e toast)
  - `TrayHost` (`IHostedService`) - thread STA com `NotifyIcon`; menu "Iniciar captura" / "Parar captura" / "Sair"; implementa `ICaptureIndicator` trocando o ícone (neutro/vermelho)
  - `SuggestionWorker` (`BackgroundService`) - `PeriodicTimer` com o `SuggestionInterval`; chama `SuggestionCycle` só com sessão ativa; captura exceções e loga
  - `CueOptions` - `appsettings.json`: `Llm:Endpoint`, `Llm:Model`, `Whisper:ModelPath`, `Suggestions:IntervalSeconds`, `Output:Directory`
- **Dependências**: Application, Infrastructure, Hosting.

---

## Data Models

SQLite em `%LOCALAPPDATA%\Cue\cue.db`. Não há schema anterior; `EnsureCreated` roda no start. `PRAGMA foreign_keys=ON`.

```sql
CREATE TABLE IF NOT EXISTS meetings (
  id          TEXT PRIMARY KEY,          -- GUID
  started_at  TEXT NOT NULL,             -- ISO-8601 UTC
  ended_at    TEXT NULL,
  summary_md  TEXT NULL,
  summary_path TEXT NULL,
  summary_is_fallback INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS segments (
  id          INTEGER PRIMARY KEY AUTOINCREMENT,
  meeting_id  TEXT NOT NULL REFERENCES meetings(id),
  source      TEXT NOT NULL CHECK (source IN ('Me','System')),
  start_offset_ms INTEGER NOT NULL,
  text        TEXT NOT NULL CHECK (length(text) > 0)
);
CREATE TABLE IF NOT EXISTS questions (
  id          INTEGER PRIMARY KEY AUTOINCREMENT,
  meeting_id  TEXT NOT NULL REFERENCES meetings(id),
  text        TEXT NOT NULL,
  shown_at    TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_segments_meeting ON segments(meeting_id, start_offset_ms);
CREATE INDEX IF NOT EXISTS ix_questions_meeting ON questions(meeting_id, shown_at);
```

Relações: `meetings 1—N segments`, `meetings 1—N questions`. O texto da reunião é sensível: o banco fica no perfil do usuário e não há sincronização.

---

## Error Handling Strategy

| Error Scenario | Handling | User Impact |
| -------------- | -------- | ----------- |
| Modelo Whisper ausente | `WhisperTranscriber.IsAvailable=false`; `MeetingSession.StartAsync` não inicia a captura, loga e dispara toast "Modelo de transcrição ausente" | Toast; ícone permanece neutro |
| Mic ou loopback falha/removido | `Failed` do source é logado; a sessão continua com a outra fonte | Nenhum (só log) |
| Ollama fora do ar / > 30 s | `SuggestionCycle` captura, loga e pula o ciclo; `SummaryService` usa o fallback só com a transcrição | Sem toast de perguntas; resumo com "Resumo indisponível: LLM offline" |
| Endpoint não-loopback | `OllamaClient` lança `ArgumentException` na construção; o Host captura na composição, loga e registra o `ILlmClient` como `UnavailableLlmClient` (sempre falha) | Perguntas e resumo degradados; transcrição segue |
| JSON de perguntas inválido | Parse falho = ciclo sem perguntas, com log | Nenhum |
| Falha de SQLite ou arquivo | Log e continua; a falha de uma escrita não derruba a sessão | Possível perda do resumo/linha |
| Exceção em qualquer `BackgroundService` | `try/catch` no loop + log; `HostOptions.BackgroundServiceExceptionBehavior=Ignore` | Nenhum |
| Parar com sessão vazia | Sem segmentos: log "sessão vazia", sem resumo | Nenhum |

---

## Risks & Concerns

| Concern | Location | Impact | Mitigation |
| ------- | -------- | ------ | ---------- |
| Loopback sem som tocando não emite dados no WASAPI (silêncio) | `LoopbackCaptureSource` | Sem segmentos System durante silêncio; comportamento esperado | Segmentador não depende de fluxo contínuo; teste com fonte fake |
| Latência de Whisper em CPU maior que o áudio | `TranscriptionPipeline` | Fila cresce | Fila limitada por fonte (`Channel` bounded, 8 itens); descarta o mais antigo com log |
| Prompt grande demais no resumo de reunião longa | `SummaryService` | Estoura contexto do LLM | Resumo em duas passagens (blocos de ~6000 caracteres → resumos parciais → resumo final); definido nas tasks da etapa (e) |
| `Microsoft.Toolkit.Uwp.Notifications` em app não empacotado | `ToastNotifier` | Toast pode falhar sem AppUserModelID | Falha de toast só é logada; teste manual no checklist de aceite |
| Whisper.net.Runtime e CPU sem AVX | `WhisperTranscriber` | Falha ao carregar | Captura de exceção na inicialização, `IsAvailable=false`, log |
| Windows com notificações desligadas ou modo Foco | `ToastNotifier` | Perguntas não aparecem | Perguntas continuam salvas no SQLite e no `.md` final |
| Gravar conversa de terceiros | produto | Risco legal/ético | Fora do escopo técnico; o ícone vermelho cumpre o requisito de indicação |

---

## Tech Decisions

| Decision | Choice | Rationale |
| -------- | ------ | --------- |
| Targets | Domain e Application em `net8.0`; demais `net8.0-windows10.0.17763.0` | Garante em compilação que as camadas internas não tocam Windows; toast exige o TFM windows |
| Logging na Application | `ILogger<T>` de `Microsoft.Extensions.Logging.Abstractions` | Está na lista `Microsoft.Extensions.*` e Application poderia ficar sem pacote nenhum, mas então o log da degradação ficaria só na borda. Confirmado: "Pode usar o ILogger" |
| Tray | `NotifyIcon` do WinForms (framework) | Evita pacote novo; `UseWindowsForms` é referência de framework, não NuGet. Confirmado: "O que for mais fácil" |
| Ports extras | `INotifier`, `ISummaryFileWriter`, `ICaptureIndicator` | Sem eles Application não faz toast, arquivo nem ícone sem depender de infra; ver AD-001 |
| Convenção de nomes | Variáveis, parâmetros e campos privados em camelCase; métodos públicos em PascalCase com verbo no infinitivo (`FetchSegments`, `CalculateOffset`) | O briefing mostra `fetchUser`, mas métodos em camelCase em C# violam a convenção do compilador/analyzers. Confirmado: "PascalCase melhor" |
| Segmentação de fala | Por silêncio (RMS) com teto de 15 s, sem VAD externo | Sem dependência nova; Whisper recebe frases curtas |
| LLM | Ollama `/api/chat`, `stream:false`, modelo configurável | Simples e testável com `HttpMessageHandler` fake |
| Persistência | SQL parametrizado direto, sem ORM, `CREATE IF NOT EXISTS` | Escopo mínimo; schema novo |
| Testes | xUnit com fakes escritos à mão; Infrastructure testada com SQLite em memória e `HttpMessageHandler` fake; NAudio/Whisper/toast só por teste manual | Sem dependências extras; hardware não é testável em CI |
| Intervalo de sugestão | `PeriodicTimer(7 min)` padrão em `SuggestionWorker`; a lógica de cada ciclo vive em `SuggestionCycle` e é testada sem timer | A regra fica em camada que os testes alcançam |

---

## Spec coverage

| Requisito | Onde |
| --------- | ---- |
| CUE-01 | `MeetingSession`, `*CaptureSource`, `UtteranceSegmenter`, `TranscriptionPipeline`, `WhisperTranscriber`, `TrayHost` |
| CUE-02 | `SuggestionCycle`, `SuggestionInterval`, `QuestionNormalizer`, `OllamaClient`/`LoopbackGuard`, `SuggestionWorker` |
| CUE-03 | `SummaryService`, `SummaryMarkdown`, `MarkdownFileWriter`, `SqliteMeetingRepository` |
| CUE-04 | `Program`, `TrayHost`, `FileLoggerProvider`, `LoopbackGuard`, tratamento de exceções |
