# live-transcript verification

**Verdict**: FAIL
**Proofs**: `proofs.md` at cf51d9a (HEAD at verification: 5f0a4a1)
**Verifier**: independent sub-agent (author != verifier)

Scope note: C1, C2, C7, C24 and C25 are walk checks. The Handoff says they were NOT walked, and `proofs.md` still prints `pass (Walked)` for them. They are not verified here. Nobody has seen the window, the tray menu or the real captured speech. Everything about `LiveTranscriptForm` and `TrayHost` was judged by reading the code only. The suite was run once (115 pass).

## Checks

| Check | Test | Holds |
| --- | --- | --- |
| C1 | walk - tray menu order (no automated test; `TrayHost.cs:103` builds the order) | not verified - walk not done |
| C2 | walk - one window on a second click (no automated test; `TrayHost.cs:135-152` looks right by reading) | not verified - walk not done |
| C3 | `TranscriptionPipelineTests` `PublishesSegmentAfterPersisting` | yes - checks `Segments.Contains` at publish time, and source, offset and text |
| C4 | `LiveTranscriptViewTests` `FormatsSpeechWithSourceAndOffset` | yes - exact string for 192 s |
| C5 | `LiveTranscriptViewTests` `EventAlreadyInSnapshotIsIgnored` | no - passes the same object twice, so it cannot see that a stored segment loses sub-millisecond offset precision and the live copy is not recognised (finding 1) |
| C6 | `LiveTranscriptViewTests` `LoadOrdersSnapshotAndPlacesQuestionsByShownAt` | yes - unsorted input, exact ordered list, question between two speeches |
| C7 | walk - close and reopen (no automated test; the form is disposed on close, `LiveTranscriptForm.cs:69-77`) | not verified - walk not done |
| C8 | `LiveTranscriptViewTests` `DescribesStopped` | yes for the text; "no speech" is a form property that only the walk would show (not done) |
| C9 | `SuggestionCycleTests` `PublishesQuestionsAfterPersisting` | yes - checks persisted-at-publish and order |
| C10 | `LiveTranscriptViewTests` `FormatsQuestionWithPrefix` | yes - exact `? ...` and Kind Question |
| C11 | `LiveTranscriptViewTests` `LoadOrdersSnapshotAndPlacesQuestionsByShownAt` | yes - a ShownAt-minus-start bug would misplace the question |
| C12 | `SuggestionCycleTests` `DuplicateQuestionIsNotPublished` | yes - case and punctuation variant is dropped and the new question is published |
| C13 | `MeetingSessionTests` `PublishesCapturingWithActiveSourcesOnStart` | yes - state, active set, empty failed set, MeetingStartedAt |
| C14 | `LiveTranscriptViewTests` `DescribesCapturingWithActiveSources` | yes - exact string, input given out of order |
| C15 | `MeetingSessionTests` `PublishesFailedSourceWithItsOrigin` | yes - Me failed, System still active; it does not cover failure after Stop (finding 3) |
| C16 | `LiveTranscriptViewTests` `DescribesFailedSourceAndKeepsTheOther` | yes - exact string |
| C17 | `MeetingSessionTests` `PublishesModelMissing` | yes - state and no source started |
| C18 | `LiveTranscriptViewTests` `DescribesModelMissing` | yes - exact string |
| C19 | `TranscriptionPipelineTests` `PublishesWarningWhenTranscriptionFails` | yes for the warning text and for continuing, but it never asserts `State == Capturing` or that the other status fields survive; the read-modify-write at `TranscriptionPipeline.cs:87` is untested (finding 2) |
| C20 | `LiveTranscriptViewTests` `DescribesTranscriptionWarning` | yes - exact string |
| C21 | `SessionFeedTests` `ThrowingSubscriberDoesNotAffectPublisherOrOthers` | yes - thrower first, second still receives, error logged |
| C22 | `SessionFeedTests` `DoesNotReplayEventsToLateSubscriber` | yes at feed level; "window closed retains nothing" depends on the form unsubscribing, which is only covered by the walk |
| C23 | `LiveTranscriptViewTests` `ReplacesControlCharactersAndLineBreaks` | yes for CR, LF, TAB and BEL; the U+2028/U+2029 branch at `LiveTranscriptView.cs:110` has no case |
| C24 | walk - restart with the window open (no automated test; `StartView` at `LiveTranscriptForm.cs:134-142` looks right by reading) | not verified - walk not done |
| C25 | walk - open the window with a large session (no automated test) | not verified - walk not done |

## Findings

| Finding | Evidence | Fix | Closed |
| --- | --- | --- | --- |
| [Major] A segment that arrives live and then in the snapshot is shown twice. The snapshot rounds `StartOffset` to whole milliseconds, the live event keeps full ticks, so the dedup key `(Source, StartOffset)` differs. Both lines print the same `[Me 00:00:12] oi`. This is exactly the snapshot-versus-live race the view exists to absorb (C5, CUE-05 AC 3 and 4). | `LiveTranscriptView.cs:43` keys on the raw TimeSpan. `SqliteMeetingRepository.cs:42` stores `(long)TotalMilliseconds`, and `:79` reads it back. A throwaway test did `view.Add(live 12.3456789 s)` then `Load([stored 12.345 s])` and got 2 lines instead of 1 (run at HEAD, file deleted). C5's test (`LiveTranscriptViewTests.cs:72-85`) passes the same object twice, so it stays green. | Key speech on `(Source, whole milliseconds of StartOffset)` (or truncate in `PublishSegment`), and make C5's test load a copy whose offset is truncated to milliseconds. | c55d4a4 - dedup key is now whole milliseconds; C5 re-pointed to LiveSegmentAndItsMillisecondStoredCopyAreOneLine |
| [Minor] Lost update on the capture status. The pipeline does `feed.Status with { Warning }` with no lock, while `MeetingSession.PublishCapturing` holds `statusLock`. If a source fails between the pipeline's read and its publish, the pipeline publishes the old active and failed sets, so the failed source disappears from the status line (CUE-07 AC 2). The same unlocked write can reorder the posted events on the UI. | `TranscriptionPipeline.cs:87` against `MeetingSession.cs:198-210`. No test runs the two at once. | Move the warning into `MeetingSession` (a method that takes `statusLock`), or give `SessionFeed` an atomic update, and add a test where a source fails during a warning. | c55d4a4 - SessionFeed.UpdateStatus/PublishWarning build the next status under one lock; test WarningKeepsTheFailedSourcesPublishedBeforeIt |
| [Minor] A source failure that is already running when the session stops can publish `Capturing` after `Stopped`, leaving the window on "Capturando". `OnSourceFailed` tests `IsActive` outside any lock, then publishes. `CloseSessionAsync` publishes `Stopped` and only then sets `Ended`, so the guard is not a real guard. | `MeetingSession.cs:192-195` and `:222`. C15's test only fails a source while the session is open. | Decide and publish under `statusLock` with a stopping flag set before `Stopped` goes out, and add a test that fails a source after `StopAsync`. | c55d4a4 - the failure path only updates a status still in Capturing, decided inside the feed lock; the in-flight race itself has no deterministic test, checked by reading |
| [Minor] A snapshot-load error from an old session can show "Não foi possível carregar o histórico" on a new session. The success path checks `generation`, the `catch` path does not. | `LiveTranscriptForm.cs:160-168` against `:153`. The form has no automated test. | Capture `loadGeneration` in the catch block and ignore the error when it is not current. | c55d4a4 - the catch checks the load generation |
| [Minor] `MeetingSession.PublishCapturing` runs every subscriber while holding `statusLock`, and `OnSourceFailed` runs on the audio thread. The form's own handler only calls `BeginInvoke`, so it is fine today, but a slow subscriber would stall source failure handling. It also breaks the design note that publishing never blocks. | `MeetingSession.cs:205-209`. | Build the `CaptureStatus` under the lock and call `PublishStatus` after releasing it (keep ordering with a sequence number if needed). | c55d4a4 - the status is built inside the feed lock and subscribers run after it is released; the form reads feed.Status, not the event argument |
| [Minor] If every source fails to start, the window shows only "Captura parada". The failed origins in `failedSources` are never published, so the reason is invisible. | `MeetingSession.cs:138-146` publishes `CaptureStatus.Stopped`. Covered only by `AllSourcesFailingToStartPublishesStopped`, which asserts the state and nothing about the failed sources. | Publish a `Stopped` status that carries `FailedSources`, and have `Describe` show them; or record this as accepted in the spec. | c55d4a4 - Stopped now carries FailedSources and Describe shows them; test extended, DescribesStoppedWithFailedSources added |
| [Major] The five walk checks (C1, C2, C7, C24, C25) are unproven. The Handoff says "NÃO FEITA", and `proofs.md` marks all five `pass (Walked)`. The window, the tray item, close and reopen, restart with the window open and the large-session behaviour have never been seen running. The form's snapshot generation logic, `IsDisposed` handling and BeginInvoke ordering are verified by reading only. | `tasks.md` Handoff `**Walked:**` line against `proofs.md` lines 10, 11, 16, 33 and 34. | The user walks the five checks on a real machine, and the Handoff `**Walked:**` line is rewritten with what was seen. Do not close this by commit alone. | |
