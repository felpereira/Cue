# cue-assistant proofs

**HEAD**: 025901f
**Tree**: clean
**Shell**: C:/Program Files/Git\bin\bash.exe
**Result**: 4 pass, 28 fail

| Check | Proof | Result |
| --- | --- | --- |
| C1 | `walk - iniciar a captura, falar ao microfone e tocar áudio no sistema; ver ícone vermelho e segmentos Me e Sys` | pass (Walked) |
| C2 | `walk - com transcrição contendo "verticalizadas", ver o toast "O que são verticalizadas?" e, ao parar, o toast` | pass (Walked) |
| C3 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.StartOpensSessionAndLightsIndicator` | **no test ran** |
| C4 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.StopClosesSessionAndClearsIndicator` | **no test ran** |
| C5 | `run unit / Passed Cue.Tests.Infrastructure.PcmConverterTests.Converts48kStereoTo16kMono16Bit` | **no test ran** |
| C6 | `run unit / Passed Cue.Tests.Application.TranscriptionPipelineTests.PersistsSegmentWithSourceAndOffset` | **no test ran** |
| C7 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.MissingModelNotifiesAndDoesNotCapture` | **no test ran** |
| C8 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.SourceFailureKeepsOtherSourceRunning` | **no test ran** |
| C9 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.SendsSegmentsFromInterval` | **no test ran** |
| C10 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.NoNewSegmentsSkipsCycle` | **no test ran** |
| C11 | `run unit / Passed Cue.Tests.Domain.SuggestionIntervalTests.OutOfRangeFallsBackToSeven` | **no test ran** |
| C12 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.ShowsAtMostThreeInOneToast` | **no test ran** |
| C13 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.PromptNamesThreeCategories` | **no test ran** |
| C14 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.PersistsBeforeToast` | **no test ran** |
| C15 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.DropsDuplicateQuestion` | **no test ran** |
| C16 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.LlmFailureSkipsCycle` | **no test ran** |
| C17 | `run unit / Passed Cue.Tests.Infrastructure.LoopbackGuardTests.RejectsRemoteHost` | **no test ran** |
| C18 | `run unit / Passed Cue.Tests.Domain.SummaryMarkdownTests.SectionsInOrder` | **no test ran** |
| C19 | `run unit / Passed Cue.Tests.Application.SummaryServiceTests.AppendsQuestionsSection` | **no test ran** |
| C20 | `run unit / Passed Cue.Tests.Application.SummaryServiceTests.WritesFileAndPersists` | **no test ran** |
| C21 | `run unit / Passed Cue.Tests.Application.SummaryServiceTests.NotifiesFilePath` | **no test ran** |
| C22 | `run unit / Passed Cue.Tests.Application.SummaryServiceTests.LlmOfflineWritesTranscriptFallback` | **no test ran** |
| C23 | `run unit / Passed Cue.Tests.Application.SummaryServiceTests.WriteFailureIsLoggedAndSwallowed` | **no test ran** |
| C24 | `walk - iniciar o Cue.Host, abrir o menu da bandeja e ver os três itens` | pass (Walked) |
| C25 | `run unit / Passed Cue.Tests.Host.AllowedPackagesTests.OnlyApprovedPackagesAreReferenced` | **no test ran** |
| C26 | `run unit / Passed Cue.Tests.Host.SuggestionWorkerTests.SwallowsCycleException` | **no test ran** |
| C27 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.ShutdownStopsActiveSession` | **no test ran** |
| C28 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.StartWhileActiveIsIgnored` | **no test ran** |
| C29 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.EmptySessionSkipsSummary` | **no test ran** |
| C30 | `run unit / Passed Cue.Tests.Application.TranscriptionPipelineTests.SkipsEmptyText` | **no test ran** |
| C31 | `run unit / Passed Cue.Tests.EndToEndTests.FullCycleProducesSegmentsQuestionsAndSummary` | **no test ran** |
| Build | `dotnet build Cue.sln --nologo` | pass |

## Output

`Run unit` - exit 0

```
  Aprovado Cue.Tests.Application.SuggestionCycleTests.AllDuplicatesProduceNoToast [< 1 ms]
  Aprovado Cue.Tests.Infrastructure.OllamaClientTests.TimeoutThrowsLlmUnavailable [65 ms]
  Aprovado Cue.Tests.Infrastructure.OllamaClientTests.ErrorStatusThrowsLlmUnavailable [< 1 ms]
  Aprovado Cue.Tests.Infrastructure.OllamaClientTests.RemoteEndpointThrowsOnConstruction [< 1 ms]
  Aprovado Cue.Tests.Infrastructure.OllamaClientTests.PostsToChatEndpoint [4 ms]
  Aprovado Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.RoundTripsMeetingSegmentsQuestions [218 ms]
[xUnit.net 00:00:00.54]   Finished:    Cue.Tests
  Aprovado Cue.Tests.EndToEndTests.FullCycleProducesSegmentsQuestionsAndSummary [154 ms]
  Aprovado Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.ReopeningKeepsExistingDataAndSchema [55 ms]
  Aprovado Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.EnforcesSourceCheck [45 ms]

Execução de Teste Bem-sucedida.
Total de testes: 83
     Aprovados: 83
Tempo total: 0,9676 Segundos
```
