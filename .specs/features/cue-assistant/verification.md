# cue-assistant verification

**Verdict**: FAIL
**Proofs**: `proofs.md` at bc972df
**Verifier**: independent sub-agent (author != verifier)

## Checks

| Check | Test | Holds |
| --- | --- | --- |
| C1 | walk - start capture on real hardware, red icon, Me and System segments in SQLite | not verifiable here - needs real WASAPI devices and a Whisper model; walk not done by this Verifier |
| C2 | walk - toast "O que são verticalizadas?" and summary-path toast | not verifiable here - needs a real Windows toast and Ollama; walk not done by this Verifier |
| C3 | `MeetingSessionTests` `StartOpensSessionAndLightsIndicator` | yes - asserts active, both sources started, indicator `[true]`, meeting Active |
| C4 | `MeetingSessionTests` `StopClosesSessionAndClearsIndicator` | yes - asserts inactive, both stopped, indicator `[true,false]`, meeting Ended |
| C5 | `PcmConverterTests` `Converts48kStereoTo16kMono16Bit` | yes - length 16000 +-2 for 1 s of 48k stereo, peak 9000..10500 |
| C6 | `TranscriptionPipelineTests` `PersistsSegmentWithSourceAndOffset` | yes for the pipeline (text, source, offset, meeting id); the offset origin is untested (see F1) |
| C7 | `MeetingSessionTests` `MissingModelNotifiesAndDoesNotCapture` | yes - exact toast message, nothing started, no indicator, Error log |
| C8 | `MeetingSessionTests` `SourceFailureKeepsOtherSourceRunning` | no - covers start failure of Me, then a Fail of the only live source; no case where one source fails mid-capture and the other keeps delivering |
| C9 | `SuggestionCycleTests` `SendsSegmentsFromInterval` | yes for the cycle (only new segments, both sources, tagged); the "interval has passed" timing in `SuggestionWorker.ExecuteAsync` is not tested (see F3) |
| C10 | `SuggestionCycleTests` `NoNewSegmentsSkipsCycle` | yes - single LLM request across empty, new, repeat |
| C11 | `SuggestionIntervalTests` `OutOfRangeFallsBackToSeven` | yes - 0, 4, 11 give 7 min and `WasCorrected`; 5, 7, 10 in the sibling test; the Program.cs wiring and warning log are untested |
| C12 | `SuggestionCycleTests` `ShowsAtMostThreeInOneToast` | yes - 5 returned, exact first 3 in one toast, 3 persisted |
| C13 | `SuggestionCycleTests` `PromptNamesThreeCategories` | yes - the three category strings in the system prompt |
| C14 | `SuggestionCycleTests` `PersistsBeforeToast` | yes - event log order `persist, persist, toast` |
| C15 | `SuggestionCycleTests` `DropsDuplicateQuestion` | yes - case and punctuation and whitespace variant dropped across cycles |
| C16 | `SuggestionCycleTests` `LlmFailureSkipsCycle` | yes for "offline"; the "slow" case is in `LlmTimeoutSkipsCycle`, which the proof does not select |
| C17 | `LoopbackGuardTests` `RejectsRemoteHost` | yes - 4 remote hosts at the guard; my extra forms all behaved (see own examples) |
| C18 | `SummaryMarkdownTests` `SectionsInOrder` | yes - five headings present and in order |
| C19 | `SummaryServiceTests` `AppendsQuestionsSection` | yes - heading after Termos, questions in `ShownAt` order (input was reversed) |
| C20 | `SummaryServiceTests` `WritesFileAndPersists` | no - uses `InMemoryRepository`; proves only that `SaveSummaryAsync` is called, not that meeting, segments, questions and summary reach SQLite (see F4) |
| C21 | `SummaryServiceTests` `NotifiesFilePath` | yes - notification message equals the written path |
| C22 | `SummaryServiceTests` `LlmOfflineWritesTranscriptFallback` | yes - notice, both transcript lines, no `## Contexto`, `IsFallback` |
| C23 | `SummaryServiceTests` `WriteFailureIsLoggedAndSwallowed` | yes - two Error logs, no throw, no toast |
| C24 | walk - run `Cue.Host`, open tray menu, see 3 items | not verifiable here - needs a desktop tray; walk not done by this Verifier |
| C25 | `AllowedPackagesTests` `OnlyApprovedPackagesAreReferenced` | no - proves only the package allowlist; it does not prove "no connection beyond loopback" (the HttpClient grep test is not the selected one, and the client follows redirects, see F2) |
| C26 | `SuggestionWorkerTests` `SwallowsCycleException` | yes - repository throws, `RunOnceAsync` does not throw, Error logged |
| C27 | `MeetingSessionTests` `ShutdownStopsActiveSession` | yes for `DisposeAsync`; the tray `ExitAsync` path is not exercised (see F5) |
| C28 | `MeetingSessionTests` `StartWhileActiveIsIgnored` | yes - one meeting, indicator `[true]` |
| C29 | `MeetingSessionTests` `EmptySessionSkipsSummary` | yes - no summary request, log contains "sessão vazia" |
| C30 | `TranscriptionPipelineTests` `SkipsEmptyText` | yes - whitespace text gives no segment (only the `"  "` case; `""` not named) |
| C31 | `EndToEndTests` `FullCycleProducesSegmentsQuestionsAndSummary` | yes - real SQLite and file writer, 2 segments, toast, six headings, path toast |

## Own examples (throwaway, deleted)

- LoopbackGuard: `localhost.evil.com`, `127.0.0.1.nip.io`, `localhost@evil.com`, `127.0.0.1@evil.com`, `foo.localhost`, `localhost.`, `file:///`, `[::ffff:8.8.8.8]` rejected. `evil.com@127.0.0.1`, `2130706433`, `0177.0.0.1`, `0x7f.1`, `[::ffff:127.0.0.1]`, `[::1%eth0]` accepted, and `Uri.Host` normalizes them to a real loopback address, so no bypass. `ftp://127.0.0.1` and `127.0.0.2` accepted (harmless, still loopback). The scheme is not checked.
- SuggestionInterval: -1, 11, `int.MinValue`, `int.MaxValue` fall back to 7 with `WasCorrected`; 5 and 10 accepted. Holds.
- QuestionNormalizer: `"  O QUE?? "` gives `o que`; tab and double space collapse; accents are kept (`Ação!` gives `ação`); `a-b` gives `ab`; `???` gives `""` (see F9).
- UtteranceSegmenter: 34 silent frames inside speech do not cut, 35 (700 ms) cut; 749 voiced frames do not emit, 750 (15 s) emit exactly 240000 samples, the next utterance starts at 00:00:15; 4 voiced frames (80 ms) are silently dropped; leading silence offset is correct. Holds.

## Findings

| Finding | Evidence | Fix | Closed |
| --- | --- | --- | --- |
| F1 (Major) Segment `StartOffset` is per-source sample count, not session time. WASAPI loopback delivers no packets while nothing plays, so System offsets run behind real time and drift against Me; Me and System also start at different instants. Segments sorted by offset (suggestion prompt, summary, fallback transcript) interleave wrongly. No test names this. | `UtteranceSegmenter.cs:19,38-40,49` (`consumedSamples` counts only delivered samples); `MeetingSession.cs:137` one segmenter per source; C6 test feeds a literal offset | Offset from a session clock (`clock.UtcNow - meeting.StartedAt` at utterance start) or pad loopback silence; add a test with a gap between packets | 5df6d64 (offsets from arrival time; test OffsetFollowsArrivalTime...) |
| F2 (Major) `OllamaClient` follows HTTP redirects, so a loopback server answering 30x can send the request to a non-loopback host, which contradicts AC "no connection beyond loopback" and CUE-04 AC2. Proxy settings are also default. | `OllamaClient.cs:15` `new SocketsHttpHandler()` with default `AllowAutoRedirect=true`; no `AllowAutoRedirect`/`UseProxy` anywhere in `src` | `new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false }`; add a fake-handler test that a 302 to a remote host is not followed | f0c8343 (AllowAutoRedirect=false, UseProxy=false; test DefaultHandlerFollowsNoRedirectsAndUsesNoProxy) |
| F3 (Minor) The suggestion timer is global (`PeriodicTimer` from app start), not "since last analysis" in the session. A capture started 1 min before a tick triggers a cycle after 1 min; the interval rule (CUE-02 AC1) has no test (C9 tests only the cycle). | `SuggestionWorker.cs:50-52`; `SuggestionWorkerTests` has no timing case | Reset or compare against last-analysis time per session; test with a fake clock/timer | c45466c (TickAsync per-session interval; test TickRunsOnlyAfterAFullInterval...) |
| F4 (Minor) C20 proves persistence only through the in-memory fake; the criterion says SQLite for meeting, segments, questions and summary. `SqliteMeetingRepositoryTests` covers it separately but the check does not select it. | `SummaryServiceTests.cs` `WritesFileAndPersists` uses `InMemoryRepository` | Point C20 at a test over the real `SqliteMeetingRepository` (the E2E test could assert the summary row) | c45466c (E2E asserts the SQLite summary row; C31 covers it) |
| F5 (Major) "Sair" fails to exit when stopping throws. `CloseSessionAsync` does not guard `SaveMeetingAsync`/`ListSegmentsAsync`; an exception propagates from `StopAsync`, `ExitAsync` never reaches `lifetime.StopApplication()`, and the only trace is the `Fire` log, so the tray app cannot be quit from the menu. | `MeetingSession.cs:157-170`; `TrayHost.cs:122-126` (`await Session.StopAsync` before `StopApplication`, no try/finally) | try/finally in `ExitAsync` (and guard repository calls in `CloseSessionAsync`); test the exit path with a throwing repository | f0c8343 (try/finally in ExitAsync, guarded close; test StopSurvivesRepositoryFailureAfterCaptureEnds) |
| F6 (Minor) C8 does not hold CUE-01 AC7: no test where a source fails during capture while the other continues to produce segments. | `MeetingSessionTests.cs` `SourceFailureKeepsOtherSourceRunning`; `MeetingSession.cs:139-140` `OnSourceFailed` only logs | Fail Me mid-capture, keep emitting on System, assert System segments persist | f0c8343 (test MidCaptureFailureOfOneSourceKeepsTheOtherCapturing) |
| F7 (Minor) C25 is a package allowlist; it does not hold the "no non-loopback connection" claim, and a second grep test exists but is not what the proof selects. | `AllowedPackagesTests.cs` `OnlyApprovedPackagesAreReferenced`; see F2 | Select the network test and add a redirect/proxy test (ties to F2) | f0c8343 (redirect/proxy test added; C25 remains an allowlist plus a source scan, not a runtime proof) |
| F8 (Minor) A non-integer `Suggestions:IntervalMinutes` (e.g. `"7.5"`, `"abc"`) makes `GetValue<int>` throw while resolving `SuggestionInterval`, so `SuggestionWorker` cannot start, which can stop the host at startup instead of using 7 min with a warning. Wiring untested. | `Program.cs:68` `GetValue("Suggestions:IntervalMinutes", 7)` | Parse with `int.TryParse`, fall back to 7 and log | f0c8343 (int.TryParse, fallback to 7 with warning) |
| F9 (Minor) `QuestionNormalizer` maps punctuation-only text to `""`, so the first `"???"` is shown and persisted as a question. | own example: `"???"` gives `""`; `SuggestionCycle.cs:150` does not filter empty keys | Skip questions whose normalized form is empty | f0c8343 (empty normalized questions dropped; test PunctuationOnlyQuestionIsDropped) |
| F10 (Minor) Race: a suggestion cycle in flight when Stop runs can persist a question after the summary read `ListQuestionsAsync`, so `## Perguntas sugeridas` may miss it. The worker does not take the session gate. | `SuggestionWorker.cs:28-36`, `MeetingSession.cs:96-107` | Run the cycle under the session gate or cancel it on stop | 0f1a4a2 (SessionToken cancels the cycle; test StoppingTheSessionCancelsACycleInFlight) |
| F11 (Minor) If the tray UI thread throws during `RunUi`, `uiReady` is never set and `StartAsync` blocks host startup forever. | `TrayHost.cs:45-52,83-88` | Set `uiReady` in a finally or time-bound the wait | f0c8343 (RunUi guarded, uiReady always set) |
| F12 (Info) Walks C1, C2, C24 were not done by this Verifier; they need real WASAPI devices, a Whisper model, Ollama and a tray. proofs.md marks them Walked by the orchestrator/author, which is not independent. | `proofs.md` rows C1, C2, C24 | A human independent of the author performs the walks | |
| F13 (Info) Utterances under 100 ms of voiced audio (fewer than 5 frames) are dropped silently; short answers like "sim" can be lost. Not in the spec. | `UtteranceSegmenter.cs:16,81`; own example with 4 voiced frames emitted 0 | Document in the spec or lower the threshold | |
