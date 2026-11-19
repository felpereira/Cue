# Live Transcript Window Design

**Spec**: `.specs/features/live-transcript/spec.md`
**Status**: Approved - 2026-11-19 - user: "Design aprovado"

---

## Architecture Overview

A janela é só uma visão. Application ganha um canal de eventos em memória (`SessionFeed`) que os três pontos que já persistem dados passam a avisar: o pipeline depois de gravar um segmento, o ciclo de sugestões depois de gravar uma pergunta, e a sessão quando o estado da captura muda. Nada novo é gravado em disco.

```mermaid
flowchart LR
    TP[TranscriptionPipeline] -->|segmento gravado| FEED[SessionFeed]
    SC[SuggestionCycle] -->|pergunta gravada| FEED
    MS[MeetingSession] -->|estado da captura| FEED
    FEED -->|eventos| CTRL[LiveTranscriptController]
    REPO[(IMeetingRepository)] -->|snapshot ao abrir| CTRL
    CTRL --> VIEW[LiveTranscriptView: linhas, ordem, dedup]
    VIEW --> FORM[LiveTranscriptForm WinForms]
    TRAY[TrayHost: Ver transcrição ao vivo] --> FORM
```

Decisões:

- **AD-003 - SessionFeed no Application, sem buffer de texto.** O feed só repassa eventos e guarda o último estado da captura. Ele não guarda falas, então janela fechada não retém texto (spec, Edge Cases). Quem precisa do histórico lê o `IMeetingRepository`.
- **AD-004 - Janela fechada é janela descartada.** "Fechar" fecha e descarta o formulário e cancela a assinatura dos eventos. Reabrir lê de novo o snapshot do SQLite. Para o usuário é o comportamento "esconder" da spec: captura e processo continuam, e o texto volta ao reabrir.
- **AD-005 - Abrir na parada mostra "Captura parada".** Uma janela já aberta mantém o texto da sessão que acabou (spec) e limpa quando a captura recomeça. Uma janela aberta com a captura parada não carrega a sessão anterior (CUE-05 critério 6).
- **AD-006 - Ordem e deduplicação ficam fora do WinForms.** Uma classe pura `LiveTranscriptView` recebe snapshot e eventos, ordena, remove duplicados e entrega linhas de texto. O formulário só desenha o que recebe, o que deixa a lógica testável sem UI.

---

## Revisão: modo de exibição (`LiveWindow:Display`)

User: "uma configuração para mostrar as 2 ou somente a melhorada". `TranscriptDisplayMode` (`Both`, `ImprovedOnly`) é lido por `TranscriptDisplay.Parse` e entregue em `LiveWindowOptions`. `LiveTranscriptView` recebe o modo: em `Both` mostra o original e, ao melhorar, acrescenta abaixo `↳ texto melhorado`; em `ImprovedOnly` mantém a fala oculta até `Upgrade`. O original só é conhecido se a view viu a fala antes da melhoria (o SQLite guarda só o texto atual).

---

## Code Reuse Analysis

### Existing Components to Reuse

| Component | Location | How to Use |
| --------- | -------- | ---------- |
| `IMeetingRepository.ListSegmentsAsync` / `ListQuestionsAsync` | `src/Cue.Application/Ports/IMeetingRepository.cs` | Snapshot da sessão ativa ao abrir a janela |
| `TranscriptionPipeline` | `src/Cue.Application/TranscriptionPipeline.cs` | Ponto onde o segmento é gravado; passa a avisar o feed |
| `SuggestionCycle.ShowNewQuestionsAsync` | `src/Cue.Application/SuggestionCycle.cs` | Já descarta duplicadas antes de gravar; avisa o feed depois de gravar |
| `MeetingSession` | `src/Cue.Application/MeetingSession.cs` | Já conhece fontes ativas, falha de fonte e modelo ausente |
| `TrayHost` | `src/Cue.Host/TrayHost.cs` | Thread STA e `marshal` da UI; ganha o item de menu |
| Formato `[Source hh:mm:ss] texto` | `SuggestionCycle.BuildTranscript` | Mesmo formato na janela |
| `FakeCaptureSource`, `FakeTranscriber`, `InMemoryRepository`, `ListLogger` | `tests/Cue.Tests/Application/Fakes.cs` | Testes do feed e da sessão |

### Integration Points

| System | Integration Method |
| ------ | ------------------ |
| Application | `SessionFeed` injetado como parâmetro opcional (`SessionFeed? feed = null`) em `TranscriptionPipeline`, `SuggestionCycle` e `MeetingSession`, para os testes existentes continuarem compilando e passando |
| Host | `TrayHost` abre `LiveTranscriptForm` na thread de UI; DI registra `SessionFeed` como singleton |
| SQLite | Só leitura, pelos métodos que já existem. Schema inalterado |

---

## Components

### SessionFeed

- **Purpose**: Canal de eventos em memória entre quem produz dados e a janela.
- **Location**: `src/Cue.Application/SessionFeed.cs`
- **Interfaces**:
  - `event Action<TranscriptSegment> SegmentAdded`
  - `event Action<SuggestedQuestion> QuestionAdded`
  - `event Action<CaptureStatus> StatusChanged`
  - `CaptureStatus Status { get; }` - último estado, para uma janela recém-aberta
  - `void PublishSegment(TranscriptSegment)`, `PublishQuestion(SuggestedQuestion)`, `PublishStatus(CaptureStatus)`
- **Behavior**: Cada assinante roda dentro de `try/catch`. Exceção de um assinante é registrada em log e não chega a quem publica. A publicação nunca bloqueia a captura.
- **Dependencies**: `Microsoft.Extensions.Logging.Abstractions` (já em Application), Domain.

### CaptureStatus

- **Purpose**: Estado que a linha de estado da janela exibe.
- **Location**: `src/Cue.Application/CaptureStatus.cs`
- **Shape**: record com `CaptureState State` (`Stopped`, `Capturing`, `ModelMissing`), `IReadOnlySet<AudioSource> ActiveSources`, `IReadOnlySet<AudioSource> FailedSources`, `string? Warning`, `DateTimeOffset? MeetingStartedAt`.
- **Reuses**: `AudioSource` do Domain.

### LiveTranscriptView

- **Purpose**: Junta snapshot e eventos numa lista ordenada de linhas, sem duplicadas.
- **Location**: `src/Cue.Application/LiveTranscriptView.cs`
- **Interfaces**:
  - `void Load(IReadOnlyList<TranscriptSegment>, IReadOnlyList<SuggestedQuestion>, DateTimeOffset meetingStartedAt)`
  - `void Add(TranscriptSegment)` / `void Add(SuggestedQuestion)`
  - `IReadOnlyList<ViewLine> Lines` - cada linha tem tipo (`Speech`, `Question`), instante e texto já formatado
  - `string Describe(CaptureStatus)` - texto da linha de estado
  - `void Clear()`
- **Behavior**:
  - Fala: `[Me 00:03:12] texto`. Pergunta: `? texto`, posicionada pelo instante `ShownAt - meetingStartedAt`.
  - Chave de fala `(Source, StartOffset)`; chave de pergunta `(Text, ShownAt)`. Repetição é ignorada, o que resolve a corrida entre o snapshot e os eventos que chegam durante a leitura.
  - Texto vindo do Whisper ou do LLM tem caracteres de controle trocados por espaço e quebras de linha achatadas, para a janela mostrar só texto puro em uma linha por item.
- **Dependencies**: Domain.

### LiveTranscriptForm

- **Purpose**: Janela WinForms que desenha as linhas e a linha de estado.
- **Location**: `src/Cue.Host/LiveTranscriptForm.cs`
- **Interfaces**: `Show()` pela thread de UI; fecha por conta própria ao fechar.
- **Behavior**:
  - `RichTextBox` somente leitura (não interpreta RTF ao usar `AppendText`) e um `Label` de estado no rodapé. Pergunta em cor distinta; fala na cor padrão.
  - Ao abrir: assina o feed antes de ler o snapshot e guarda os eventos que chegam; lê o snapshot com `Task.Run` para não travar a UI; carrega no `LiveTranscriptView`; aplica os eventos guardados; desenha.
  - Cada evento ao vivo chega por `marshal.BeginInvoke`, sem bloquear quem publicou. A rolagem vai para a linha nova.
  - `FormClosed`: cancela assinaturas e descarta o `LiveTranscriptView` (AD-004).
  - Sessão ativa nova (estado vira `Capturing` com outro `MeetingStartedAt`): limpa e recarrega.
  - Aberta com a captura parada: mostra "Captura parada" e nenhuma fala (AD-005).
- **Dependencies**: `SessionFeed`, `IMeetingRepository`, `MeetingSession`, WinForms (já em uso).

### Mudanças em componentes existentes

| Componente | Mudança | Critérios |
| ---------- | ------- | --------- |
| `TranscriptionPipeline` | Depois de `AppendSegmentAsync`, `feed?.PublishSegment`. No `catch` de transcrição, `feed?.PublishStatus` com `Warning` por origem. | CUE-05.3, CUE-07.4 |
| `SuggestionCycle` | Depois de cada `AppendQuestionAsync`, `feed?.PublishQuestion`. Perguntas descartadas por duplicidade nunca chegam ao feed. | CUE-06.1, CUE-06.3 |
| `MeetingSession` | Publica `CaptureStatus` ao abrir (fontes ativas e `MeetingStartedAt`), ao fechar (`Stopped`), em `ModelMissing`, e em falha de fonte. A falha de fonte passa a ter identidade: cada fonte recebe seu próprio manipulador de `Failed` em vez de um só compartilhado. A mensagem de log "Audio source failed during capture" continua igual. | CUE-05.6, CUE-07.1 a 07.3 |
| `TrayHost` | Novo item "Ver transcrição ao vivo" entre "Parar captura" e "Sair". Abre a janela ou traz a aberta para frente. | CUE-05.1, CUE-05.2 |
| `Program.cs` | `services.AddSingleton<SessionFeed>()` | - |

---

## Data Models

Nenhuma tabela nem coluna nova. Os tipos novos são de memória: `CaptureStatus` e `ViewLine`.

---

## Error Handling Strategy

| Error Scenario | Handling | User Impact |
| -------------- | -------- | ----------- |
| Assinante do feed lança exceção | `SessionFeed` captura, registra em log e segue | Nenhum na captura |
| Leitura do snapshot falha ao abrir | Log de erro e a janela abre com a linha de estado "Não foi possível carregar o histórico"; eventos ao vivo continuam | Janela sem histórico, ao vivo funcionando |
| Janela fechada durante um evento em voo | `BeginInvoke` verifica `IsDisposed` antes de tocar nos controles | Nenhum |
| `LiveTranscriptForm` falha ao criar | `Fire` do `TrayHost` já registra e não derruba o processo | Menu sem efeito, captura intacta |

---

## Tech Decisions

| Decision | Choice | Rationale |
| -------- | ------ | --------- |
| Feed por eventos em vez de polling no SQLite | Eventos no `SessionFeed` | Texto aparece quando persiste, sem consulta periódica |
| Feed opcional nos construtores | Parâmetro `SessionFeed? feed = null` no fim da lista | Não quebra os 90 testes existentes |
| Formulário não é testado por unidade | Lógica em `LiveTranscriptView`; formulário fica fino e verificado por caminhada | Evita um framework de UI de teste, que seria dependência nova |
| Sem dependência nova | `RichTextBox`, `Label` e `Form` do WinForms | Spec: Out of Scope "Nova dependência" |
| Fechar descarta a janela | Descarta e relê o snapshot ao reabrir | Janela fechada não retém texto |

---

## Tests (visão geral)

- `LiveTranscriptViewTests`: formato `[Me 00:03:12] texto`; pergunta entre as falas pelo instante; snapshot mais evento repetido gera uma linha só; caracteres de controle e quebras de linha viram espaço; `Describe` para cada estado, incluindo fonte falha, "Captura parada" e "Modelo de transcrição ausente".
- `SessionFeedTests`: assinante que lança exceção não afeta o publicador nem os outros assinantes; `Status` guarda o último estado.
- Testes de integração Application: o pipeline publica segmento depois de gravar; o ciclo publica pergunta depois de gravar e não publica duplicada; a sessão publica `Capturing`, `Stopped`, `ModelMissing` e a falha de fonte com a origem certa.
- Caminhada manual (C-walk): abrir a janela, ver fala `Me`, tocar áudio e ver `System`, ver `?` no toast e na janela, fechar e reabrir sem parar a captura, remover o modelo e ver o aviso. O formulário em si não tem teste automático, e essa caminhada é o único jeito de provar a tela.

---

## Requirement Coverage

| Requirement | Componentes |
| ----------- | ----------- |
| CUE-05 (1, 2, 5) | `TrayHost`, `LiveTranscriptForm` |
| CUE-05 (3, 4, 6) | `SessionFeed`, `TranscriptionPipeline`, `LiveTranscriptView`, `LiveTranscriptForm` |
| CUE-06 | `SuggestionCycle`, `SessionFeed`, `LiveTranscriptView` |
| CUE-07 | `MeetingSession`, `TranscriptionPipeline`, `CaptureStatus`, `LiveTranscriptView.Describe` |
| Edge cases | `SessionFeed` (sem buffer), `LiveTranscriptView` (sanitização), `LiveTranscriptForm` (snapshot fora da UI, limpa ao recomeçar) |
