# Product Discovery: CVC-RealtimeInterpreter

Last updated: 2026-12-01. These are discovery notes; implementation authorization is recorded separately in the conversation. Latest confirmed choices supersede earlier alternatives. Continue discussion in English even when the user writes in Chinese.

## Product Goal and Users

Assist the church's human English interpreter during its second Sunday Mandarin worship service. Both Sunday services have substantially similar content. Currently, the interpreter hears the speaker through a dedicated headset and speaks through a dedicated microphone into attendees' headsets.

The final goal is Mandarin audio input and English audio output, with a bilingual screen allowing the interpreter to monitor, immediately interrupt AI speech, and interpret a portion personally. The interpreter operates the app themselves.

## 1. Confirmed Decisions

### Product Boundary, Platform, and AI

- Product: **CVC-RealtimeInterpreter**, supporting **Windows 11**.
- The app handles capture, display, playback controls, settings, and records. External AI accessed with a user-supplied API key provides transcription, translation, and speech generation.
- STT, translation, and speech generation have **independent provider selections**. They may use the same provider or different providers; one provider is no longer required to handle all three.
- The app includes built-in providers. Settings also provides a place to **add providers**, with capability **tags** identifying the functions each provider supports, including STT, translation, and speech generation.
- A separate area in settings assigns a provider to each of the three functions. Specific built-in providers, defaults, and details of user-added connections remain open.
- Start with **supported API/connection formats**; installing provider plugins is deferred. A saved connection contains its name, connection type, endpoint, and separately secured credentials. Each service selects a **provider and model**, and one connection can be reused across services without duplicating credentials.
- Capability tags reflect the connection type and its models rather than unrestricted provider-level labels. Validate provider/model compatibility when assigning services. Confidence remains optional.
- Cloud processing is acceptable, subject to selecting privacy terms the church accepts. Internet at church is reliable.
- Remember provider API keys securely on the computer; exclude them from configuration exports.
- Legacy settings, model configuration, and API-key migration from earlier app versions are out of scope. The user explicitly chose to ignore old versions; migration work and backward-compatibility verification are not required for the service-based settings redesign.
- Add **Groq API support for STT**, independently of translation and speech generation. The initial implementation offers `whisper-large-v3-turbo` and `whisper-large-v3` with a Groq key per model entry. It adapts file requests into growing partial/final phrase updates; chunk timing and the resulting request cost/rate limits are technical choices requiring real-speech validation, not new quality guarantees.
- Expected usage: 10 sessions × 90 minutes, approximately **900 minutes/month**. The previous **TWD 600 monthly budget is withdrawn**; no replacement limit is set.

### Stages and Session Control

- **Stage 1:** Display Mandarin transcription with corresponding English translation. The interpreter can read English or interpret from Mandarin.
- **Stage 2:** Retain the display and send synthesized English into the existing interpretation audio system alongside the human microphone; listeners keep the same headsets.
- Stage 1 remains available after Stage 2 arrives. The per-session Stage selector was replaced by enabling services: leaving a service's model unselected in Settings → AI disables it.
- Manual **Start/Stop** controls. With the mode switch removed, the services run according to which models are selected: STT only is display of Mandarin, plus translation adds English, plus TTS sends synthesized English audio when finalized translations are ready.
- Cover announcements, prayers, Scripture readings, testimonies, and sermons. Speech is **predominantly Mandarin, with occasional English words within Mandarin speech**. Preserve those words in the source transcript; general multilingual services or full English sermons have not been requested.
- Prioritize the main speaker during overlapping speech rather than attempt to transcribe every voice.

### Audio Devices

- Select input and output in settings. The mixer is the primary source; Chrome/YouTube is an occasional backup/test source.
- Browser input captures only that browser's audio, not all system audio or the interpreter's microphone.
- Input switching is manual, without automatic fallback.
- Remember selected devices. Require replacement selection when a saved device is unavailable.
- Allow device changes during sessions without ending the record.
- Output disconnection mutes AI audio; require explicit **Resume AI** after selecting a replacement.
- No dedicated audio-test feature.
- Show a live input-level meter on Home and distinguish arriving audio packets, received silence, and no audio received. Device loss indicates unavailable input. This measures the app's captured samples without recording or uploading audio; it does not require a separate test mode.

### Live Display and Quality

- Interpreter's monitor only; no public projection.
- Two columns align **each Mandarin sentence with its English translation**, leaving vertical space between sentence pairs.
- Mandarin uses **Traditional Chinese**. Normal English uses **American English** spelling and wording; NIV quotations retain official wording.
- Continuously scrolling history, manual review, and **Return to live**.
- Current sentence: **background highlight**.
- **Confidence is an optional enhancement**, not a required feature or a condition for selecting/using a provider. Transcription and translation must work without confidence scores. If confidence-based marking is implemented and usable confidence information is available, mark affected Mandarin/English with a different **text color**, visible together with the current-line highlight. Do not invent scores or treat unavailable confidence as evidence of high or low confidence.
- Sentence-sized segments. Show partial segments early with an **ellipsis only**, then replace them with finalized versions.
- Display target: within **8 seconds from the end of a short spoken phrase**, both Mandarin and English appear. Partial text counts. Long continuous sentences update progressively.
- Approximately **90% of normal content should be readable aloud without correction**. Detailed evaluation criteria are deferred; this goal is not yet validated.
- A single text-size control adjusts both columns.

### Stage 2 Playback and Intervention

- Speak finalized English segments only, as soon as ready. No review window, approval per sentence, or live editing.
- Single **Mute / Resume AI** on-screen control and configurable **global keyboard shortcut**. Warn when shortcut registration fails.
- Mute immediately, even mid-sentence. Transcription and translation continue silently.
- The interpreter chooses whether to mute or speak over AI; their microphone does not automatically mute playback.
- Resume discards interrupted and older queued audio and starts with the **newest available finalized sentence**.
- For automatic stale skipping, finish the sentence already playing, discard stale queued content, and resume recent content. Manual mute remains immediate.
- Default stale threshold: **15 seconds**, adjustable in settings and exported/imported.
- No strict 8-second speech target; establish acceptable speech delay through testing.
- Standard **American English** male/female voice chosen in settings; default **male**. No automatic voice matching or switching.
- Individual speaker voice imitation and adjustable speech speed are deferred.

### Scripture and Preparation

- Pre-service form: optional sermon topic and list of Bible references, e.g. `John 3:16–21`. Pasted Scripture text is not required.
- Match the **original Chinese Union Version (和合本)**, not its revised version.
- Automatically identify readings among pre-entered passages. Use official **NIV** on screen and in speech only for high-confidence matches.
- This conservative Scripture-matching rule is separate from optional STT/translation confidence reporting; making provider confidence optional does not permit uncertain passage substitution.
- Automatically use normal translation for paraphrase, commentary, uncertain/incorrect matching, or passages not pre-entered. No whole-Bible identification or manual passage-selection fallback.
- No initial custom terminology/names list or first-service transcript-review/notes workflow.

### Interface and Configuration

- English and Traditional Chinese interface options. Default follows Windows: either Chinese variant selects Traditional Chinese; unsupported languages fall back to English.
- Themes: **System / Dark / Light**, default **System**.
- Save settings automatically.
- Settings includes provider management (built-in and user-added providers with capability tags) and a separate service-assignment area for STT, translation, and speech generation. Exact page layout remains unspecified.
- Active configuration lives under `C:\ProgramData\CVC-RealtimeInterpreter`.
- Export/import all user-adjustable settings, including theme, locale, text size, devices, voice, shortcut, stale threshold, non-secret provider configuration, and service assignments. Exclude API keys and service records. Details of transferring provider configurations and resolving missing implementations remain open.
- Check imported device and shortcut availability on the destination computer; require reselection where necessary.

### Records and Exports — Both Stages

- Continuously save finalized Mandarin and English for crash/power-loss recovery. Do not save audio or temporary partial segments.
- Store locally under `C:\ProgramData\CVC-RealtimeInterpreter`, indefinitely until manually deleted.
- Date/time filenames; exact syntax remains unspecified.
- Stop automatically produces **Word, plain-text, and HTML** files. Word was originally the priority; all three are now required.
- Content consists only of transcript/translation pairs: no date/topic header or segment timestamps.
- Word/HTML use two sentence-aligned columns and a fixed printer-friendly light appearance. Preserve low-confidence text-color markings if the optional marking feature supplies them.
- Plain text: Mandarin followed by English, blank line between pairs, and `[Low confidence]` before affected segments if optional confidence marking is available. Missing confidence must not prevent saving or exporting.
- Preserve Mandarin-only segments with an **English translation unavailable** marker when translation failed.
- No in-app record browser or deletion; manage records through File Explorer.

### Stop, Recovery, and Save Failures

- Stop immediately ends capture and playback; allow up to **5 seconds** for the final partial segment to finalize.
- If finalization times out, omit the partial segment, save completed segments, and warn.
- Recover finalized data after a crash. Do not generate exports automatically; provide **Save recovered session** for manual export to all three formats.
- Each export saves independently. Save successful formats and offer **Retry** for failures.
- Continuous-save failure produces a prominent warning; live transcription, translation, and speech continue.
- Retain unsaved finalized text in memory and save it after the user presses **Retry**. Do not retry storage automatically.
- On Stop with unsaved text, retain it and offer **Retry saving**, **Save to another folder**, or **Discard unsaved text**. Confirm discard. Unsaved memory is vulnerable to process exit/crash.

### Connection and Provider Failures

- Internet loss: warn prominently, preserve history, mute AI, and automatically reconnect.
- Discard outage speech; no audio buffer/backlog recovery. Resume live transcription/translation automatically, but keep AI audio muted until explicit resume.
- Speech-generation failure: bilingual display continues; AI audio stays muted until user resumes.
- Translation failure: Mandarin continues and affected English is marked unavailable. Recovery resumes new live content without retrying missed translations.
- Missing/invalid API keys for required selected services block Start with corrective guidance. Exact stage-specific validation with independent provider assignments remains to be specified.
- Exhausted provider credit: preserve history, mute AI, alert, and wait for explicit **Retry** after resolution instead of repeated retries.

## 2. Proposed Recommendations — Not Yet Decisions

2026-12-05 已授權的上下文、斷句與品質驗收改善另見 [講道口譯品質規格](interpretation-quality-spec.md)。

- Obtain a clean, separate mixer feed without disturbing the interpreter's headset path.
- Validate candidate providers for each function on representative church speech for quality, latency, Mandarin with occasional English words, privacy, and operating cost. Treat confidence reporting as a bonus rather than a prerequisite.
- Additional metadata such as confidence availability could help distinguish models; its presentation is not yet decided. Live STT must still support partial results regardless of optional confidence reporting.
- Validate only the services required by the selected stage, keeping unused provider profiles from blocking a session. The exact behavior is not yet confirmed.
- Confirm a permitted source and usage terms for official NIV text.
- Evaluate the 90% usability goal with recordings and bilingual interpreter review; detailed scoring rules were explicitly deferred.

## 3. Open Questions and Technical Validation

- **Hardware:** AUX availability, connectors, signal level, clean main-speaker mix, audio interface/adapter, and physical output routing alongside the human microphone.
- **Built-in providers:** Which providers/models ship initially, which capabilities they expose, and what defaults (if any) are selected for each function? Validate quality, privacy terms, credential storage, account setup, rate limits, and costs separately.
- **Adding providers:** Supported connection types and compatible endpoints are the initial scope; plugins are deferred. Additional authentication schemes, model discovery, and provider-specific fields need validation as live adapters are integrated.
- **Capability verification:** Built-in model metadata can constrain selections; custom-model capability declarations still need verification against the actual endpoint. Account availability is not established by a tag.
- **Provider lifecycle:** Rules for editing/removing an assigned provider, changing assignments during a session, imported missing providers, stage-specific Start validation, and recovery when one service fails. Automatic provider fallback has not been agreed.
- **Scripture:** Text access/usage rights; accurate original-CUV-to-NIV matching and transitions into commentary.
- **Timing/optional confidence:** Phrase boundaries, segment finalization, precise stale-age measurement, and queue behavior when no sufficiently recent sentence exists. If optional confidence marking is added, establish meaningful criteria and provider support without making it a prerequisite.
- **Capture:** Windows 11 browser-only capture and selection when several Chrome windows/tabs play audio; realistic main-speaker prioritization from the church feed.
- **Persistence:** Internal recovery format, filename syntax/collisions, ProgramData permissions, and closing with unsaved text.
- **Quality:** Detailed scoring and realistic speech-delay targets; verify the 8-second display target and 90% usability goal through testing.
- **Scope:** Songs/music are not included in confirmed transcription scope. Installation/update approach and detailed visual design remain unspecified.

### Working Assumptions

- A mixer AUX output is probably available; this has not been verified.
- Pre-entered Bible references can be resolved to appropriate texts, subject to access, rights, and implementation validation.
- Candidate AI providers can support the intended workflow; this remains unvalidated on church speech. Windows capture and a live input meter exist, but actual church mixer/driver validation remains outstanding.

### Implementation status — live AI increment

The user authorized live AI processing while preparing their own API key. Stage 1 connects the selected OpenAI live STT and OpenAI/compatible translation assignments to the Windows recording input and bilingual history. Stage 2 synthesizes finalized English with an OpenAI-compatible speech endpoint, plays through the selected Windows output, and shows per-sentence status with retry; mixer routing, immediate mute/resume, and stale-queue skipping remain pending. This is an implementation increment, not confirmation of all outstanding product choices. Automatic Scripture substitution, Chrome capture, continuous transcript saving/recovery, and exports also remain pending. Initial phrase thresholds, partial-request throttling, playback delay, and provider/model access must be validated on real church speech; the eight-second and 90% targets have not been proven. See `README.md` for setup, supported adapter limits, and a manual validation checklist.

## Trade-offs and Superseded Choices

- More speech context improves translation but adds delay. Partial text supports fast display; audio waits for finalization.
- Live editing, a 2-second review window, and a separate Interpret myself action were discussed and **removed**. Human intervention now uses one Mute / Resume AI control.
- Automatic stale skipping finishes the playing sentence; manual mute interrupts immediately.
- Newest-sentence resume and live-only outage recovery intentionally omit older content to avoid accumulating delay.
- Manual male/female voice selection replaces automatic speaker classification/switching. Individual imitation is a later-stage feature.
- Sentence-pair alignment replaces the briefly discussed paragraph layout.
- Predominantly Mandarin with occasional English words replaces the earlier Mandarin-only input description.
- Independent service assignments, built-in providers, and user-added providers replace the earlier single-provider-for-all-functions restriction.
- Settings → AI is now organized by service (STT, Translation, TTS). Each section manages its own models and selection, a model needed by several services is added once per service (with a Copy to shortcut), models come from the built-in catalog except for OpenAI-compatible connections, and the catalog decides whether a prompt can be configured. This replaces the separate connection/assignment tabs and user-declared capability tags.
- Supported connection formats first, with plugins deferred, is now confirmed. Provider/model selection is separate from shared connection credentials.
- Provider confidence and low-confidence marking are optional bonuses, replacing their earlier required status. This does not change the conservative Scripture-matching rule.
- The API-based product boundary does not remove cloud privacy, cost, or reliability dependencies. The TWD 600 budget was withdrawn.
- Continuous saving protects records; continuing interpretation through disk failures prioritizes the live service while leaving unsaved memory at risk.
- High-confidence NIV substitution reduces wrong-passage output but may miss correct readings; normal translation is the fallback.
