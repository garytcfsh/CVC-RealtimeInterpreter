# Handoff: service-based AI settings redesign

Status: implemented and verified locally, **not committed** (branch `master`, base commit `93e811e`). Working tree has about 32 changed/new files. Review `git status` and commit in focused pieces if desired.

## Scope update — 2026-12-01

The user explicitly excluded legacy settings and credential migration: ignore old versions and their configuration. Migration fixes, compatibility guarantees, and migration verification are not required for this redesign. Migration code described below remains existing implementation history, not an outstanding acceptance requirement.

## Verification already done

Run from the repository root:

- `dotnet build CVC.RealtimeInterpreter.slnx -c Release --no-restore` → 0 warnings, 0 errors
- `dotnet test tests/CVC.RealtimeInterpreter.Core.Tests -c Release --no-restore` → 111 passed, including Groq HTTP/chunking/settings and STT-only diagnostic regressions
- `dotnet format CVC.RealtimeInterpreter.slnx --verify-no-changes --no-restore` → clean
- `dotnet artifacts/bin/CVC.RealtimeInterpreter.Desktop/release/CVC-RealtimeInterpreter.dll --render-preview artifacts/preview-groq-verified` → all PASS lines and 74 PNGs, including four Groq settings previews (artifacts are git-ignored)

Home "Not enabled / Missing …" previews are now implemented, with 24 dedicated cases covering three service states, two interface languages, two themes, and two window sizes. The renderer verifies bound messages, Start availability, empty-transcript guidance, and clipping. Return to live moved beside Start/Stop to fix a clipped setup hint in the small English view. See `README.md` for image filename suffixes.

Not verified: real OpenAI/Groq/Azure calls. Legacy Windows Credential Manager migration is also unverified but explicitly out of scope.

## What was requested and delivered

1. **Settings → AI reorganized by service.** The old "Service assignments" + "Provider connections" tabs are gone. There are now three tabs: STT, Translation, TTS. Each tab owns its own list of models (add / edit / delete / copy) and an optional "use this model" checkbox.
2. **Catalog-only models.** Models are picked from the built-in catalog. Only the OpenAI-compatible connection type accepts a free-text model ID. The catalog decides whether a prompt field exists and which kind.
3. **Per-entry endpoint and API key.** Each model entry has its own name, endpoint and key (Credential Manager, keyed by entry GUID). "Copy to STT/Translation/TTS" creates an independent entry and copies the key.
4. **Prompts.** STT transcription prompt, translation system instructions, TTS speech instructions. Blank = catalog default (the text that used to be hard-coded; TTS default is "send nothing"). Adapters now receive the prompt.
5. **Collapsible page notices.** Top message of Home, General and AI collapses to an icon (`CollapsibleNotice`).
6. **Stage 1/2 mode removed; services optional.** No model ticked = service off. Home shows three status blocks: STT "Not enabled" (Start disabled and a hint in the empty transcript area), Translation "Missing STT" when selected without STT, TTS "Missing translation" when selected without translation; unselected shows "Not enabled". Speech playback runs automatically when TTS is enabled.

## Architecture changes

### Core (`src/CVC.RealtimeInterpreter.Core`)
- `Providers/ProviderConfiguration.cs`: new model. `ProviderConfiguration` has `Stt`, `Translation`, `SpeechGeneration` as `ServiceSection` (`Models: ServiceModel[]`, `ActiveId: Guid?`). `ServiceModel` = Id, Name, ConnectionType, Endpoint, ModelId, Prompt?, KeySourceId?. `ProviderModel` (catalog) = Id, Capabilities, Streaming, PromptKind, DefaultPrompt. `Resolve(role)` returns `ResolvedService(Entry, Model, Prompt)` with the default prompt applied. `Validate()` enforces: catalog model (except OpenAI-compatible), service supported by connection type, unique entry GUIDs across all sections, ActiveId belongs to its section, prompt only if model supports it and ≤ 4000 chars, endpoint rules (HTTPS or loopback HTTP, no userinfo/query/fragment; blank allowed while editing).
- `Providers/ProviderCatalog.cs`: catalog + `Find(type, role, modelId)` + default prompt constants. `CreateDefaults()` is now empty (no built-in profiles).
- `Providers/LiveAiContracts.cs`: `PreparedLiveAiServices.Translation` is now `ITranslationService?`.
- `Providers/LiveAiServiceFactory.cs`: resolves STT (required) and translation (only if a translation model is active), reads one key per entry, and dispatches OpenAI realtime or Groq chunked STT. `OpenAiRealtimeTranscription`, `OpenAiTranslationService`, `OpenAiSpeechSynthesisService` accept an optional prompt (`prompt` / system message / `instructions`). `OpenAiSpeechSynthesisServiceFactory` resolves `SpeechGeneration.Active`.
- `Providers/LiveAiSettingsChecker.cs`: skips the translation probe when translation is null.
- `Transcripts/LiveInterpretationSession.cs`: `translationEnabled` flag; with no translation service the English side stays empty and nothing is queued.
- `Configuration/AppSettings.cs`: `SchemaVersion` is now 2. `Configuration/JsonSettingsStore.cs` loads via `JsonObject` and upgrades schema 1 through `Configuration/LegacySettingsMigration.cs`.
- Legacy migration rules: keep the previously assigned model per service and every compatible-catalog model of user-added connections; drop non-assigned models of built-in connections and any model not resolvable via the catalog; each new entry gets `KeySourceId` = old profile GUID. The actual key copy happens at Desktop startup (see below).

### Desktop (`src/CVC.RealtimeInterpreter.Desktop`)
- `ViewModels/ProviderSettingsViewModel.cs` (rewritten): owns `Sections`, applies edits (`Apply` → validate → save), key queue/flush/remove, copy, delete (deletes key), test commands (Test settings, STT file test, speech playback), localized labels. `InitializeCredentialsAsync` also runs `MigrateLegacyKeysAsync` (copy key from `KeySourceId` to the new entry, clear marker, save, delete legacy key).
- `ViewModels/ServiceSectionViewModel.cs`, `ServiceModelViewModel.cs`: per-tab and per-card view models. `ServiceAssignmentViewModel.cs` was deleted.
- `ViewModels/MainViewModel.Services.cs` (new): `ServiceStatuses`, `SttEnabled`, `TranslationEnabled`, computed `IsSpeechMode` (TTS active and translation enabled), `RefreshServiceStatus()` (called on provider change and language change). `MainViewModel.Audio.cs`: `CanStartAudio` requires `SttEnabled`. `MainViewModel.cs`: `IsSpeechMode`/`IsDisplayOnly`/Stage labels removed; added `NoticeCollapseLabel`/`NoticeExpandLabel`; `PreviewNotice` and `EmptyNotice` rewritten.
- Views: `Views/Controls/CollapsibleNotice.xaml(.cs)` (new); `Views/Pages/AiSettingsPage.xaml(.cs)` (3 tabs, per-card `PasswordBox`); `HomePage.xaml` (mode radios removed, status blocks added); `SettingsPage.xaml` (notice).
- `Diagnostics/PreviewRenderer.cs`: preview data and `VerifyProviderSettingsAsync` rewritten for the new model (tabs, prompts, custom model, copy, credential failure/removal, deletion, unselected services, notice collapse). Preview PNG names changed to `-services` / `-scrolled`.

### Tests (`tests/CVC.RealtimeInterpreter.Core.Tests`)
- `ProviderConfigurationTests.cs` rewritten (validation, prompts, resolve, persistence, schema-1 migration).
- `OpenAiLiveProcessingTests.cs`: factory/prompt/translation-optional tests. `LiveInterpretationSessionTests.cs`: `Without_a_translation_service_...`.
- There is no Desktop view-model test project; Desktop behavior is covered only by the preview renderer assertions.

### Docs updated
`README.md`, `docs/architecture.md` (Provider Configuration section rewritten), `docs/product-discovery.md` (decisions). Some architecture headings still say "Stage 1 implementation increment"; wording is historical and could be tidied.

## Decisions made (user was unavailable for some)

- Option A: keep OpenAI-compatible with free-text model ID; all other types catalog-only.
- Historical implementation choice: legacy models outside the catalog and unassigned built-in models are dropped on migration. Superseded as a requirement by the user's decision to ignore legacy migration entirely.
- Deleting the active model leaves the service off (no blocking), with a status message.
- First model added to a service becomes active automatically.
- Blank prompt → catalog default (TTS: nothing sent).
- Stale-audio threshold now sits in the STT tab and the voice selector in the TTS tab (placement is a judgment call).

## Known gaps / suggested next steps

Groq STT is now connected through provider-neutral `LiveAiServiceFactory`, `ChunkedTranscriptionConnection`, and `GroqTranscriptionClient`. Settings offers both Whisper catalog models and a prefilled Groq endpoint, with separate credentials and a notice about chunk updates, prompt limits, and per-request minimum billing. Audio-file tests prepare STT alone. README documents setup and validation limits. Legacy migration remains out of scope. Real Groq calls and church-speech quality/latency/cost validation are still outstanding.

1. Add a Desktop view-model test project if the team wants coverage beyond the renderer.
2. Still unimplemented: Azure runtime adapters, compatible STT adapter, model discovery, config import/export, continuous transcript saving and exports.
3. Review AI-page notice wording if needed; it currently describes the supported STT, translation, and speech APIs.
4. Line endings: git warns LF→CRLF on a few files; `dotnet format` passes, so leave as is unless the repo enforces otherwise.
5. Remove `docs/handoff-service-models.md` after handoff if you do not want it committed.
