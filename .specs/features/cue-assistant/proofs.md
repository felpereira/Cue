# cue-assistant proofs

**HEAD**: 9d2a289
**Tree**: clean
**Shell**: C:/Program Files/Git\bin\bash.exe
**Result**: 32 pass, 0 fail

| Check | Proof | Result |
| --- | --- | --- |
| C1 | `walk - iniciar a captura, falar ao microfone e tocar áudio no sistema; ver ícone vermelho e segmentos Me e Sys` | pass (Walked) |
| C2 | `walk - com transcrição contendo "verticalizadas", ver o toast "O que são verticalizadas?" e, ao parar, o toast` | pass (Walked) |
| C3 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.StartOpensSessionAndLightsIndicator` | pass |
| C4 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.StopClosesSessionAndClearsIndicator` | pass |
| C5 | `run unit / Passed Cue.Tests.Infrastructure.PcmConverterTests.Converts48kStereoTo16kMono16Bit` | pass |
| C6 | `run unit / Passed Cue.Tests.Application.TranscriptionPipelineTests.PersistsSegmentWithSourceAndOffset` | pass |
| C7 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.MissingModelNotifiesAndDoesNotCapture` | pass |
| C8 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.SourceFailureKeepsOtherSourceRunning` | pass |
| C9 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.SendsSegmentsFromInterval` | pass |
| C10 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.NoNewSegmentsSkipsCycle` | pass |
| C11 | `run unit / Passed Cue.Tests.Domain.SuggestionIntervalTests.OutOfRangeFallsBackToSeven` | pass |
| C12 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.ShowsAtMostThreeInOneToast` | pass |
| C13 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.PromptNamesThreeCategories` | pass |
| C14 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.PersistsBeforeToast` | pass |
| C15 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.DropsDuplicateQuestion` | pass |
| C16 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.LlmFailureSkipsCycle` | pass |
| C17 | `run unit / Passed Cue.Tests.Infrastructure.LoopbackGuardTests.RejectsRemoteHost` | pass |
| C18 | `run unit / Passed Cue.Tests.Domain.SummaryMarkdownTests.SectionsInOrder` | pass |
| C19 | `run unit / Passed Cue.Tests.Application.SummaryServiceTests.AppendsQuestionsSection` | pass |
| C20 | `run unit / Passed Cue.Tests.Application.SummaryServiceTests.WritesFileAndPersists` | pass |
| C21 | `run unit / Passed Cue.Tests.Application.SummaryServiceTests.NotifiesFilePath` | pass |
| C22 | `run unit / Passed Cue.Tests.Application.SummaryServiceTests.LlmOfflineWritesTranscriptFallback` | pass |
| C23 | `run unit / Passed Cue.Tests.Application.SummaryServiceTests.WriteFailureIsLoggedAndSwallowed` | pass |
| C24 | `walk - iniciar o Cue.Host, abrir o menu da bandeja e ver os três itens` | pass (Walked) |
| C25 | `run unit / Passed Cue.Tests.Host.AllowedPackagesTests.OnlyApprovedPackagesAreReferenced` | pass |
| C26 | `run unit / Passed Cue.Tests.Host.SuggestionWorkerTests.SwallowsCycleException` | pass |
| C27 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.ShutdownStopsActiveSession` | pass |
| C28 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.StartWhileActiveIsIgnored` | pass |
| C29 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.EmptySessionSkipsSummary` | pass |
| C30 | `run unit / Passed Cue.Tests.Application.TranscriptionPipelineTests.SkipsEmptyText` | pass |
| C31 | `run unit / Passed Cue.Tests.EndToEndTests.FullCycleProducesSegmentsQuestionsAndSummary` | pass |
| Build | `dotnet build Cue.sln --nologo` | pass |

## Output

`Run unit` - exit 0

```
  Passed Cue.Tests.Infrastructure.OllamaClientTests.TimeoutThrowsLlmUnavailable [63 ms]
  Passed Cue.Tests.Infrastructure.OllamaClientTests.DefaultHandlerFollowsNoRedirectsAndUsesNoProxy [< 1 ms]
  Passed Cue.Tests.Infrastructure.OllamaClientTests.ErrorStatusThrowsLlmUnavailable [< 1 ms]
  Passed Cue.Tests.Infrastructure.OllamaClientTests.RemoteEndpointThrowsOnConstruction [< 1 ms]
  Passed Cue.Tests.Infrastructure.OllamaClientTests.PostsToChatEndpoint [3 ms]
  Passed Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.RoundTripsMeetingSegmentsQuestions [212 ms]
[xUnit.net 00:00:00.54]   Finished:    Cue.Tests
  Passed Cue.Tests.EndToEndTests.FullCycleProducesSegmentsQuestionsAndSummary [153 ms]
  Passed Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.ReopeningKeepsExistingDataAndSchema [56 ms]
  Passed Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.EnforcesSourceCheck [56 ms]

Test Run Successful.
Total tests: 90
     Passed: 90
 Total time: 0,9617 Seconds
```
