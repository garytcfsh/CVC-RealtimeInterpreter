# Application Architecture

Status: agreed architectural direction; foundation implementation has started with user approval. See [README.md](../README.md) for implemented features and remaining integration work. Product behavior is recorded in [product-discovery.md](product-discovery.md).

## Technology and Project Boundaries

Use **C#**, **.NET 10**, and **WPF**, with two production projects. Test projects may be added separately under `tests/`.

| Project | Responsibilities | Dependencies |
| --- | --- | --- |
| `CVC.RealtimeInterpreter.Desktop` | WPF views, presentation ViewModels, localization, themes, navigation, dialogs, and startup composition | Core, WPF-UI, CommunityToolkit.Mvvm |
| `CVC.RealtimeInterpreter.Core` | Session orchestration, transcripts, AI adapters, audio services, Scripture matching, persistence, exports, settings, and platform abstractions | Framework-independent libraries; CommunityToolkit.Mvvm where useful |

Dependency direction is **Desktop → Core**. Core must never reference Desktop, WPF, WPF-UI, or presentation-specific types. CommunityToolkit.Mvvm is permitted in both projects, but permission to use it does not move screen-specific behavior into Core.

Desktop owns the composition root: it selects implementations and registers dependencies at startup. Use constructor injection for required collaborators. Avoid global service locators, static mutable session state, and a global messenger as the primary workflow mechanism.

## Proposed Directory Structure

Create directories when their responsibilities are implemented; this is not a requirement to create empty scaffolding.

```text
src/
  CVC.RealtimeInterpreter.Desktop/
    Views/
    ViewModels/
    Resources/
      Localization/
      Themes/
    Composition/
  CVC.RealtimeInterpreter.Core/
    Sessions/
    Transcripts/
    Audio/
    Translation/
    Speech/
    Scripture/
    Records/
    Configuration/
    Providers/
    Platforms/
      Windows/
tests/
docs/
```

Organize each feature around its own contracts, models, and implementation. Avoid generic `Helpers` or `Managers` folders that accumulate unrelated behavior. Keep modules within the two production projects until a concrete need justifies more assemblies.

## Desktop Shell and Control Styling

Follow the local WPF-UI Gallery's navigation-shell concept: a FluentWindow title bar, collapsible left-side NavigationView, and independently constructed Home, General settings, and AI settings pages. Home is a main menu item. Settings is both a navigable footer item opening General and an expandable group with AI as its only child; do not duplicate General as a child. Clicking the Settings label uses the library's native expansion toggle and page navigation. Selecting AI reveals its parent, but selecting General must not force the group open and prevent a header click from collapsing it. The hamburger control expands/collapses the pane. Labels follow the selected interface language, including 主頁 and 設定.

Desktop composition supplies a page provider with retained page instances. Changing pages must preserve the shared transcript and preferences. Window chrome, navigation, and theme integration stay in the shell; transcript scrolling belongs to Home, and preference controls belong to Settings.

General contains theme, language, shared transcript text size, audio input/output selection and refresh, and storage information. AI uses three selectable service summary cards to switch its editor content (models, prompts, tests), voice selection, and stale-audio preferences; do not duplicate the card navigation with a tab strip. Page information lives in a tooltip on the information icon immediately beside the shell page title. Tooltips use opaque backgrounds and pixel-aligned text without scaling animations. General settings keep controls within the viewport and scroll all the way to storage information. Preserve option-list and option-object identities during localization: update observable display labels in place so changing languages cannot clear a selector or overwrite an unrelated preference. Audio options are matched by endpoint ID; suppress transient ComboBox nulls while rebuilding device lists and retain an unavailable placeholder for a missing remembered endpoint.

Use WPF-UI controls where provided, including `ui:Button`, `ui:TextBlock`, `CardControl`, `InfoBar`, and `NumberBox`. Where the library styles an existing WPF type, such as ComboBox, RadioButton, Slider, or ScrollViewer, retain that type with WPF-UI's styles. Custom styles must preserve the library base style instead of replacing its templates with native defaults.

Keep semantic theme brushes at application scope so pages hosted by the navigation frame resolve the same colors as the shell. Direct previews must initialize normal WPF load/unload behavior and allow pane animations to settle before rendering.

## Build Output and Publishing

Centralize generated files under the repository's `artifacts/` directory, while keeping build outputs separate by project, configuration, target framework, and runtime where applicable.

- Configure the SDK's artifacts output layout through `UseArtifactsOutput` in a root `Directory.Build.props` when implementation starts.
- Keep each project's binaries under `artifacts/bin/<project>/<pivot>/` and intermediate files under `artifacts/obj/<project>/<pivot>/`. The SDK pivot distinguishes applicable configuration, framework, and runtime variants.
- Never point both projects, or Core's portable and Windows targets, at the same exact build or intermediate directory.
- Desktop references Core through `ProjectReference`; the build copies the required Core assembly and runtime dependencies into Desktop's output. Do not add manual merging or DLL-copy scripts for this relationship.
- Publish Desktop for distribution into one complete application directory under `artifacts/publish/`, including its required dependencies. Publish variants remain separated by configuration/framework/runtime as applicable.
- Exclude generated `artifacts/` contents from Git.
- Keep runtime user records and configuration under `ProgramData/CVC-RealtimeInterpreter`, independent of build and publish directories.

This policy centralizes output locations without sharing intermediate files or mixing incompatible build variants. It does not yet select an installer or deployment mechanism.

## Portable Core and Platform Implementations

Follow the reference repository's shared-library/platform concept without copying its unrelated build rules or dependencies.

- Build Core for portable `net10.0` and a Windows-specific .NET 10 target. Choose the exact Windows SDK/API baseline during audio validation; the supported product OS remains Windows 11.
- Explicitly exclude Windows source files and packages from the portable target. A `Platforms` folder in a normal class library does not automatically control compilation.
- Shared interfaces expose application concepts, not native handles, WPF objects, or provider SDK response types.
- Place Windows audio capture/playback, credential storage, storage-location resolution, and global-shortcut integration under `Platforms/Windows/`.
- Desktop supplies window lifecycle information where required. Window attachment and presentation threading remain in Desktop; native service details remain behind Core contracts.
- Add other platform implementations and build targets only when required. Do not require mobile workloads merely to build the first Windows release.
- Resolve ProgramData through the Windows platform implementation rather than embedding a Windows path in portable logic.

The portable Core target must build independently of the desktop UI. Future platforms can reuse shared processing, but will still require their own UI and platform adapters. Browser capture remains a feasibility item.

## Implemented Audio Input Boundary

`AudioInputController` owns selected-endpoint capture, serializes lifecycle operations, and publishes framework-independent snapshots. `IAudioInputBackend` supplies device discovery/change notifications and creates `IAudioCaptureSource` instances. Desktop dispatches state updates onto the UI thread; the controller has no WPF dependency.

`Platforms/Windows/WindowsAudioInputBackend` uses pinned NAudio.Wasapi 3.3.0 and shared-mode WASAPI capture. Its package is referenced only by the Windows target. Endpoint enumeration, device activation, and capture startup run off the UI thread. Native notification callbacks schedule refresh work without enumerating or disposing audio resources on the callback thread. The source owns its recorder and endpoint, and asynchronous disposal releases both on Stop/close.

The selected endpoint ID is an optional setting, compatible with existing schema-1 files. No default input is selected automatically. A missing endpoint remains selected and unavailable. Reconnection refreshes availability but does not start capture; selecting a replacement stops the previous input and requires Start. Stop rejects late packets and prevents an in-flight device open from starting capture afterward.

Audio callbacks expose short-lived spans and explicit PCM/float format metadata. `AudioSignalMeter` computes peak magnitude without retaining sample buffers, supporting little-endian PCM 8/16/24/32-bit and float 32/64-bit. Desktop polls measurements at 10 Hz and displays a logarithmic level bar, separately indicating packet arrival, silence, and absent packets. Arrival expires after one second. Each source has its own meter so Stop, device loss/replacement, and late callbacks cannot leave a stale reading. Invalid formats/nonfinite samples show an unavailable level rather than claiming silence.

The live Stage 1 session bridges these callbacks to a bounded provider queue without blocking capture for network I/O. It uploads audio only during an active connected run and does not save recordings. Home identifies the cloud-processing and in-memory-transcript limits. Real mixer/driver validation remains necessary; deterministic diagnostics use fake devices/providers and do not open microphones or call paid APIs.

## Replaceable Service Boundaries

The following interface names are illustrative; finalize signatures during implementation.

| Boundary | Example contract | Responsibility |
| --- | --- | --- |
| Input | `IAudioCaptureSource` | Device/browser capture, audio frames, and source status |
| Output | `IAudioPlaybackService` | Selected-device playback and cancellation |
| Recognition | `ILiveTranscriptionConnection` | Streaming audio, explicit finalization, partial/final Mandarin segments |
| Translation | `ITranslationService` | English results associated with source segment IDs |
| Synthesis | `ISpeechSynthesisService` | Generate audio from finalized approved text and selected voice |
| Scripture | `IScriptureTextSource`, `IScriptureMatcher` | Resolve permitted texts and identify pre-entered readings |
| Records | `ISessionStore`, `ITranscriptExporter` | Recovery persistence and independent format exports |
| Platform | `ICredentialStore`, `IGlobalShortcutService`, `IStorageLocations` | OS-specific credentials, shortcuts, and directories |

Recognition, translation, and synthesis remain separate contracts and independently select providers. The same provider can serve multiple roles, but no shared provider is required. Provider adapters translate SDK results/errors into application-owned models. Replacing a provider should not require rewriting views, records, or queue policy.

Input recognition must handle predominantly Mandarin with occasional English words while preserving the source wording and the Traditional Chinese display requirement. General multilingual recognition is not an agreed requirement.

Confidence reporting is optional, including any associated highlighting. A provider without confidence remains eligible; unknown confidence must remain distinct from high or low confidence, and must not block processing or exports. Do not invent confidence values or treat recognition confidence as proof of translation accuracy. Conservative Scripture matching is a separate policy and still falls back to normal translation for uncertain matches.

## Provider Configuration and Service Models — Specification

Per-service model configuration, validation, secure credential storage, and OpenAI-compatible Stage 1 and speech-generation adapters are implemented. Azure runtime adapters remain pending.

- Settings → AI is organized by service using three selectable summary cards: Speech recognition (STT), Translation, and Speech generation (TTS). Each service editor manages its own list of models with create/read/update/delete and an optional selected model. A service with no selected model is not enabled: STT off blocks Start, translation needs STT, and TTS needs translation. AI settings reports selected models and dependency states as status blocks (Not enabled / Missing STT / Missing translation); Home retains session status and transcript setup guidance; there is no Stage mode switch.
- A model that should serve several services is added once per service; **Copy to** creates an independent entry with the same endpoint and key in another section.
- Models come from the built-in catalog, which also decides whether a prompt field is shown. OpenAI-compatible connections are the only type that accepts a free-text model identifier.
- Keep configuration, catalog metadata, and selection separate from WPF views and provider SDK objects. Desktop presents and edits configuration; Core validates/resolves choices and creates supported live implementations through `ILiveAiServiceFactory`.
- Store credentials through the credential abstraction rather than exportable configuration. Configuration transfer includes non-secret settings and selections; handling unsupported/missing adapters on the destination remains open.

### Confirmed Modeling and Current Implementation

`ProviderConfiguration` holds three `ServiceSection` values (`Stt`, `Translation`, `SpeechGeneration`). A section contains `ServiceModel` entries and an `ActiveId`. A `ServiceModel` stores a stable GUID, display name, connection type (OpenAI, Azure Speech, OpenAI-compatible, or Groq), endpoint, model identifier, and an optional prompt. Entry GUIDs are unique across all sections because each entry owns its credential. `ProviderModel` describes supported services, native streaming or chunked transcription, and prompt kind/default text. STT accepts a native streaming model or an explicitly chunked adapter; Groq is marked chunked rather than claiming native streaming. Nothing is selected by default.

Catalog prompt kinds are transcription context (`gpt-live-transcribe` and Groq Whisper), translation instructions (`gpt-4.1` and compatible Chat Completions models), and speech style instructions (`gpt-4o-mini-tts`); Azure models have none. A blank prompt uses the catalog default (TTS has no default and sends nothing). Groq has a separate short Mandarin context default; its prompt is a spelling/context hint with a provider limit of 224 tokens. Core rejects a prompt for a model that does not support one. Azure identifiers `standard-realtime` and `neural-tts` represent service-default families rather than deployment names. Catalog entries are configuration aids, not selected providers or proven church-speech quality. Model/workflow references: [OpenAI realtime STT](https://developers.openai.com/api/docs/models/gpt-live-transcribe), [Groq speech API](https://console.groq.com/docs/speech-to-text), [GPT-4.1](https://developers.openai.com/api/docs/models/gpt-4.1), [speech-generation workflow](https://developers.openai.com/api/docs/guides/text-to-speech), and [Azure Speech SDK](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/speech-sdk).

Settings automatically save valid edits; a new entry can have a blank endpoint, and an OpenAI-compatible entry a blank model, until configured. Core rejects models outside the catalog (except compatible), models for the wrong service, duplicate identifiers, and a selection that is not in its section. Deleting the selected model leaves that service unselected. Endpoints use HTTPS or loopback HTTP and cannot contain embedded credentials, query parameters, or fragments. `LiveAiSettingsChecker` provides an explicit preflight that connects speech recognition and submits a short translation request; this may incur a small provider charge and does not check speech generation. `LiveAudioTranscriptionTest` streams bounded PCM chunks through the same transcription connection used by microphone capture, allowing file-based STT diagnostics without translation; the desktop decodes supported audio locally and limits test files to two minutes and 30 MB. Supported connection formats are the confirmed initial scope; loadable plugins are deferred.

Settings schema 2 introduced this model. **Scope decision (2026-12-01): legacy settings and key migration are not required; ignore old versions rather than spend further implementation or verification effort on compatibility.** Existing code still upgrades schema 1 files in memory through `LegacySettingsMigration`: assigned models and every compatible-catalog model of user-added connections are kept, each entry records its former connection as `KeySourceId`, and the next save writes schema 2. Startup copies legacy keys to the new entries and deletes the old keys after requesting a settings save. This describes existing code, not a verified migration guarantee or a remaining requirement.

`WindowsProviderCredentialStore` implements `IProviderCredentialStore` using Windows Credential Manager. Keys are scoped to the signed-in Windows user and entry GUID, separate from shared ProgramData settings. Password input is debounced per entry, errors are shown, and pending writes are awaited on close. Saved keys are never read back into the UI, and leaving the page clears typed-but-unsaved editors. Removing a key is explicit; deleting an entry deletes its current user's key; copying reads the key only to store it under the new entry. Other Windows users' credentials are not managed by deletion. See the [Credential Manager API](https://learn.microsoft.com/en-us/windows/win32/api/wincred/nf-wincred-credwritew).

### Open Provider Design Questions

- Additional live adapters, API compatibility, account/model availability, church-speech quality, and additional provider templates.
- Additional authentication fields, model discovery, and verification of custom-model capability declarations.
- Azure adapters and future Stage 2 routing to an external mixer. Stage 1 prepares a snapshot on Start; speech settings apply to the next speech generation.
- End-to-end playback recovery beyond per-sentence retry. Stage 1 validates required roles independently; no automatic provider fallback is implemented or confirmed.

## Session Ownership and Data Flow

The [interpretation quality spec](interpretation-quality-spec.md) adds a portable `SemanticTranscriptBuffer` between STT updates and session transcript handling in both STT-only and translated live sessions. It merges adjacent finalized transport phrases, splits complete prefixes at punctuation or selected Mandarin clause transitions, and keeps unfinished tails under distinct IDs. A plausible terminal full stop can settle after a 12-second wait for continuation. Unfinished text stays provisional regardless of elapsed time or character count. An empty audio commit does not break the sentence. Normal completion flushes recognized text within the existing Stop timeout; cancellation/failure drops provisional content. Source-order discontinuities break the group. STT audio-file diagnostics retain provider output. A trailing Mandarin full stop stays provisional until the next adjacent finalized phrase or the deadline. Matching suffix/prefix text can be trimmed at a phrase seam. This heuristic does not establish semantic completeness.

`TranscriptionUpdate.PreviousContext` carries up to three earlier finalized Mandarin segments, capped at 400 characters each, selected by source sequence under the session lock when a translation request is dequeued. It excludes provisional and future sources. Context comes from the same transcript history, so new runs clear it while history-preserving retries keep it. `OpenAiTranslationService` separates context and current source in JSON with an explicit instruction boundary; context is untrusted speech and must not be retranslated. The adapter independently bounds supplied context. No extra model call or automatic correction is introduced. Existing final-source/final-English gating prevents provisional groups from entering speech playback.

Core owns the session lifecycle and coordinates:

1. Capture audio from the selected source.
2. Receive partial and finalized Mandarin text.
3. Translate segments and apply high-confidence Scripture substitution when appropriate.
4. Publish paired text/status updates to the presentation layer and persist finalized records.
5. When speech generation is enabled (selected, with translation enabled), synthesize finalized English text and schedule playback in sentence order. Display queued/generating/playing/played/failed status per sentence, and allow retry after a speech failure.

Use stable session/segment IDs and revisions so delayed provider responses update the correct sentence. Partial and finalized state must be explicit. Translation failures remain associated with their Mandarin segments.

Represent capture, translation, playback, connection, and persistence status separately. A single session-state flag cannot express, for example, successful live translation while disk saving has failed.

Core enforces ordering, stale-content rules, mode selection, and cancellation. ViewModels invoke operations and present state; they must not implement a second playback queue or session policy.

## Concurrency, Playback, and Failure Isolation

- Keep capture, network processing, playback, and persistence off the UI thread. Desktop marshals presentation updates onto its dispatcher.
- Use explicit asynchronous lifetimes, cancellation, and bounded audio/speech queues. Specify overload behavior so slow generation cannot accumulate unlimited audio.
- Use a streaming provider connection with short-lived input buffers. Do not retain outage audio or save recordings.
- Hold-to-mute silences output samples while playback time and the speech queue continue; release restores subsequent audio without replay. Stop, device replacement, and session changes cancel playback work, and late synthesis responses must not restart it.
- Resume selects the newest finalized sentence. Automatic stale skipping finishes the currently playing sentence before dropping stale queued content.
- Stop ends capture/playback immediately, then permits at most five seconds of finalization before saving completed segments.
- Isolate failures: storage errors must not stop interpretation; translation errors must not stop available Mandarin transcription; synthesis errors must not remove the bilingual display.
- Encode product-specific recovery rules explicitly. Connectivity can reconnect automatically, while exhausted credit and failed saving require user Retry; recovered audio requires explicit Resume.

Retain unsaved finalized text in memory according to product requirements. Bounded transport queues must not silently discard that text; report storage/memory limitations explicitly.

## Persistence, Exports, and Settings

- Use an internal recovery representation separate from Word, plain-text, and HTML outputs. The specific storage technology is not yet selected.
- Export each format from the same finalized transcript model. An individual export failure must not block other formats.
- Resolve the Windows data directory to `ProgramData/CVC-RealtimeInterpreter`; validate required permissions during implementation.
- Version settings and recovery schemas so later updates can migrate existing data.
- Save settings automatically using a strategy that avoids partially written configuration files.
- Store each provider's credentials through the credential abstraction. Exclude them from settings exports, recovery records, and diagnostic logs.
- Validate configuration imports before applying them, including device availability and shortcut conflicts.

## Coding Style

### C#

Use four-space indentation, nullable reference types, and Allman braces. Control-flow bodies always use braces, including single statements. Put `if`, `else`, `for`, `foreach`, `while`, `switch`, `try`, `catch`, and `finally` on separate lines from their bodies; do not compress statements onto one line.

```csharp
if (canResume)
{
    ResumePlayback();
}
else
{
    ShowUnavailableState();
}
```

Use PascalCase for types, methods, and public properties; camelCase for parameters and local variables; and `Async` suffixes for asynchronous methods. Prefer explicit service dependencies and typed errors over hidden global state.

### XAML

Use four-space indentation and **one attribute per line**, including short elements. Keep the element name on its own opening line when attributes are present. Avoid long inline bindings; expand complex bindings into property elements when that improves readability.

```xml
<Button
    Content="Resume AI"
    Command="{Binding ResumeCommand}"
    Margin="8,0,0,0" />
```

Keep interaction rules in ViewModels/Core. Code-behind may handle view-only concerns, such as scrolling, focus, and window integration. Bind semantic status to theme resources rather than storing WPF brushes in Core.

Pin stable package versions. Record formatting rules in tooling configuration when implementation starts; review XAML attribute layout explicitly if tooling cannot enforce it.

## Verification and Outstanding Technical Choices

### Stage 1 implementation increment

`LiveInterpretationSession` in Core owns the capture-to-provider lifecycle and immutable transcript updates. Desktop composes provider-neutral `LiveAiServiceFactory`, the Windows credential store, a redirect-disabled shared HTTP client, and `TraditionalChineseNormalizer`; the view dispatches changes without blocking Core's state lock. A run freezes prepared provider/model/key choices. Settings remain editable and apply at the next Start; explicit Retry reconnects with newly read credentials while retaining history.

STT uses OpenAI `gpt-live-transcribe` over a transcription WebSocket or Groq Whisper through `ChunkedTranscriptionConnection` and `GroqTranscriptionClient`. Translation uses Chat Completions (OpenAI or compatible endpoints); Azure runtime adapters remain pending. STT is required to start; translation is optional (`PreparedLiveAiServices.Translation` is null when no translation model is selected, and the session shows Mandarin only without queueing translation work). Groq connection setup checks model access through its authenticated model endpoint without sending audio. Account availability/quota still depends on actual service responses.

`ChunkedTranscriptionConnection` depends on `IChunkTranscriptionClient`, not Groq-specific HTTP objects. It keeps at most a four-second PCM phrase, snapshots a growing partial at two seconds, and finalizes on the shared 500 ms pause/four-second detector. Stable IDs, revisions, and source order replace partial text within one pair; final phrases do not overlap. A single worker holds at most two waiting snapshots, skips superseded partial requests/results, and propagates typed errors through both finalization and the update stream. Backpressure supports bounded file tests; the live capture queue still aborts/reconnects on overload. Dispose cancels work and releases queued audio. Empty final transcripts retract earlier previews. Full sentence alignment and boundaries must be evaluated on real speech.

`GroqTranscriptionClient` posts bounded in-memory PCM16 WAV payloads to `audio/transcriptions`, with the selected Whisper model, `language=zh`, an optional context prompt, and JSON text output. Its HTTP requests have an eight-second deadline and bounded responses. Groq supports only STT in the built-in catalog; it cannot be copied to translation/TTS. The settings card explains chunk updates, the 224-token prompt limit, and the ten-second minimum billed per request. Partial snapshots increase billed audio and request rate; no cost or eight-second display guarantee is inferred from provider speed claims. `LiveAudioTranscriptionTest` prepares only the STT section so unrelated selected services cannot block its key validation.

Windows WASAPI requests PCM16 mono at 24 kHz. The capture callback copies at most twelve packets into a bounded channel; it never blocks for network I/O. Overflow invalidates the attempt and reconnects rather than growing a backlog. No packets are accepted during reconnect. OpenAI uses a 700 ms pause or an eight-second maximum, with an earlier relative-energy pause preferred near the maximum. Groq uses 500 ms quiet/four-second maximum phrases. The timing and linguistic quality need real-audio validation. STT deltas retain sentence identity; commit-event source order prevents out-of-order completions from reordering history. Windows normalization enforces Traditional Chinese without changing spoken English words.

One translation worker coalesces pending revisions by sentence in a bounded queue. Partial requests are throttled to 700 ms per sentence; final revisions replace queued partials. Late partial translations cannot overwrite a finalized pair. Translation failures preserve source text and mark unavailable English. Authentication/quota/rate-limit/configuration errors pause translation requests until Retry; transient failures allow later live text without replaying missed history. There is no automatic provider fallback. STT connectivity retries with capped backoff; terminal errors await user Retry.

Stop rejects capture packets immediately, stops the device, and gives provider/translation finalization at most five seconds. Timeout cancels work, removes unfinished source pairs, and marks incomplete translations unavailable. Manual input device switching stops the run and retains history; reconnecting hardware alone does not start capture. Session text remains in memory until explicitly exported with Home → Save text. PlainTextTranscriptExporter formats a snapshot of finalized Mandarin and finalized English in sentence order; Desktop writes UTF-8 text through a same-directory temporary file before replacing the destination. TTS uses the OpenAI-compatible Audio Speech API and returns WAV audio for Windows playback through the selected output device; General settings supports Windows default or a specific endpoint, and the AI settings page can explicitly test and play a short phrase. Continuous saving/recovery, Word/HTML exports, Individual browser-tab capture, Scripture matching, and global shortcuts remain unimplemented product requirements.

Adapters use typed safe error codes and do not expose provider response bodies, authorization headers, or source text in diagnostics. Fake transports, HTTP handlers, and capture sources test protocol configuration, partial/final races, ordering, failure isolation, reconnect/outage behavior, and Stop. Native WPF previews use only fake services/keys and also exercise the real Windows Traditional Chinese normalizer. Live latency/accuracy and the actual mixer driver still require user-assisted validation.

Test Core independently using fake audio/provider/platform services. Prioritize sentence identity/order, mute/resume races, stale queues, partial failures, Stop timeout, recovery, and independent exports. Use controlled clocks for timing tests. Add Windows integration checks for actual capture, device loss, and shortcuts.

Provider adapters/model configuration, capability verification, service selections, browser capture mechanics, Scripture access, recovery storage format, exact build targets, and deployment remain technical-validation decisions. Future provider tests must include independent service resolution, mismatched capabilities, optional/missing confidence, Mandarin with English words, and missing credentials/imported adapters. This document prepares replacement boundaries without claiming these capabilities have already been proven.

### Windows application loopback input

The Windows backend enumerates recording endpoints plus playback audio sessions on active render endpoints. App inputs reuse the portable device/controller boundary with `app-audio:<pid>:<UTC start ticks>` identities. NAudio 3.3.0 `WithProcessLoopback` / `BuildAsync` captures the selected process tree at PCM16 mono 24 kHz. A one-second source-lifetime check reports process exit; startup also validates the process instance. Session enumeration skips inaccessible/exited processes and isolates playback endpoint failures from microphone enumeration. Refresh is explicit for new apps, and app restart requires reselection. Browser capture is at process level, potentially across tabs sharing an audio process; individual-tab capture remains unimplemented.

### Phrase and word playback progress

`IAudioPlaybackProgressService` extends the existing playback contract with per-play callbacks; providers that implement only `IAudioPlaybackService` remain usable without live word highlighting. Windows polls the WASAPI output clock every 50 ms using the output format's byte rate. `AudioPlaybackTimeline` separately records source-buffer mute decisions, clips cumulative muted ranges to rendered audio, and prevents clock resets/read-ahead from rewinding or prematurely advancing displayed progress. Natural completion advances to the consumed WAV duration; cancellation/failure does not complete future words.

`SpeechTextProgress` owns portable word/phrase state. The current WAV synthesis response supplies no alignment timestamps, so positions are explicitly estimated from text weights and audio duration. Unicode words, apostrophe contractions, hyphenated words, original punctuation, and whitespace are retained. Punctuation and a small set of phrase starters bound groups at six words. A mute interval overlapping any played portion of an estimated word marks the whole word; marks persist after release. `Finish` removes active shading and rejects later callbacks without marking the remainder played. This supersedes the earlier mute/resume proposal: hold-to-mute silences samples while the timeline continues, and release restores subsequent audio without replay.

Desktop dispatches per-play progress onto its UI thread and ignores cancelled/stale text updates. The segment retains the progress object; `SpeechTextBlock` updates existing inline runs rather than replacing transcript rows at every tick. Semantic theme resources supply phrase shading and completed-word colors; strikethrough supplies an additional non-color marker. Normal speech status lines are hidden, while failure explanations and Retry remain available. A tooltip documents estimated alignment and the partial-word mute rule. Transcript English remains unchanged for later export. Playback progress and muted ranges remain in memory only.

Speech eligibility uses `TranscriptSegment.IsTranslationFinal` separately from finalized Mandarin. Final STT can retain a previous partial English translation while its final translation is pending; that retained text must not be synthesized. Core sets translation-final only after accepting the final translation and clears it for unavailable translations. This keeps the spoken text and the word-progress display on the same final English revision. The preview runner now includes a controlled live partial → final transition with delayed final translation, synthesis request checks, loaded WPF word-color updates, mute/release strikes, and cancellation; it does not call providers or open audio hardware.
