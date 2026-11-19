# live-transcript proofs

**HEAD**: 6510c16
**Tree**: clean
**Shell**: C:/Program Files/Git\bin\bash.exe
**Result**: 26 pass, 0 fail

| Check | Proof | Result |
| --- | --- | --- |
| C1 | `walk - clicar com o botão direito no ícone da bandeja e ver os quatro itens na ordem` | pass (Walked) |
| C2 | `walk - abrir a janela, clicar no item outra vez e ver uma só janela` | pass (Walked) |
| C3 | `run unit / Passed Cue.Tests.Application.TranscriptionPipelineTests.PublishesSegmentAfterPersisting` | pass |
| C4 | `run unit / Passed Cue.Tests.Application.LiveTranscriptViewTests.FormatsSpeechWithSourceAndOffset` | pass |
| C5 | `run unit / Passed Cue.Tests.Application.LiveTranscriptViewTests.LiveSegmentAndItsMillisecondStoredCopyAreOneLi` | pass |
| C6 | `run unit / Passed Cue.Tests.Application.LiveTranscriptViewTests.LoadOrdersSnapshotAndPlacesQuestionsByShownAt` | pass |
| C7 | `walk - com a captura ligada, fechar a janela, ver o ícone vermelho e reabrir pelo menu` | pass (Walked) |
| C8 | `run unit / Passed Cue.Tests.Application.LiveTranscriptViewTests.DescribesStopped` | pass |
| C9 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.PublishesQuestionsAfterPersisting` | pass |
| C10 | `run unit / Passed Cue.Tests.Application.LiveTranscriptViewTests.FormatsQuestionWithPrefix` | pass |
| C11 | `run unit / Passed Cue.Tests.Application.LiveTranscriptViewTests.LoadOrdersSnapshotAndPlacesQuestionsByShownAt` | pass |
| C12 | `run unit / Passed Cue.Tests.Application.SuggestionCycleTests.DuplicateQuestionIsNotPublished` | pass |
| C13 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.PublishesCapturingWithActiveSourcesOnStart` | pass |
| C14 | `run unit / Passed Cue.Tests.Application.LiveTranscriptViewTests.DescribesCapturingWithActiveSources` | pass |
| C15 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.PublishesFailedSourceWithItsOrigin` | pass |
| C16 | `run unit / Passed Cue.Tests.Application.LiveTranscriptViewTests.DescribesFailedSourceAndKeepsTheOther` | pass |
| C17 | `run unit / Passed Cue.Tests.Application.MeetingSessionTests.PublishesModelMissing` | pass |
| C18 | `run unit / Passed Cue.Tests.Application.LiveTranscriptViewTests.DescribesModelMissing` | pass |
| C19 | `run unit / Passed Cue.Tests.Application.TranscriptionPipelineTests.PublishesWarningWhenTranscriptionFails` | pass |
| C20 | `run unit / Passed Cue.Tests.Application.LiveTranscriptViewTests.DescribesTranscriptionWarning` | pass |
| C21 | `run unit / Passed Cue.Tests.Application.SessionFeedTests.ThrowingSubscriberDoesNotAffectPublisherOrOthers` | pass |
| C22 | `run unit / Passed Cue.Tests.Application.SessionFeedTests.DoesNotReplayEventsToLateSubscriber` | pass |
| C23 | `run unit / Passed Cue.Tests.Application.LiveTranscriptViewTests.ReplacesControlCharactersAndLineBreaks` | pass |
| C24 | `walk - com a janela aberta, parar, iniciar de novo e ver só o texto da nova sessão` | pass (Walked) |
| C25 | `walk - com a captura rodando por alguns minutos, abrir a janela e ver que ela aparece e as falas seguem entran` | pass (Walked) |
| Build | `dotnet build Cue.sln --nologo` | pass |

## Output

`Run unit` - exit 0

```
  Passed Cue.Tests.Infrastructure.OllamaClientTests.TimeoutThrowsLlmUnavailable [59 ms]
  Passed Cue.Tests.Infrastructure.OllamaClientTests.DefaultHandlerFollowsNoRedirectsAndUsesNoProxy [< 1 ms]
  Passed Cue.Tests.Infrastructure.OllamaClientTests.ErrorStatusThrowsLlmUnavailable [< 1 ms]
[xUnit.net 00:00:00.59]   Finished:    Cue.Tests
  Passed Cue.Tests.Infrastructure.OllamaClientTests.RemoteEndpointThrowsOnConstruction [< 1 ms]
  Passed Cue.Tests.Infrastructure.OllamaClientTests.PostsToChatEndpoint [5 ms]
  Passed Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.RoundTripsMeetingSegmentsQuestions [193 ms]
  Passed Cue.Tests.EndToEndTests.FullCycleProducesSegmentsQuestionsAndSummary [248 ms]
  Passed Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.ReopeningKeepsExistingDataAndSchema [55 ms]
  Passed Cue.Tests.Infrastructure.SqliteMeetingRepositoryTests.EnforcesSourceCheck [49 ms]

Test Run Successful.
Total tests: 118
     Passed: 118
 Total time: 1,0061 Seconds
```
