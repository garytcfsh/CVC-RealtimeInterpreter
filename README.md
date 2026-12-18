# CVC-RealtimeInterpreter

Windows 11 assistant for church interpreters, built with C#, .NET 10, and WPF.

## Current milestone

Live speech prepares the next sentence while the current sentence plays. At most two sentences can be generating or holding audio, including the playing sentence; playback remains ordered. This removes repeated generation waits between sentences, but does not accelerate the voice or guarantee that output keeps up with every speaker.

The foundation provides two production projects, a WPF-UI Gallery-style shell with collapsible left-side navigation, English/Traditional Chinese labels, sentence-aligned sample text, theme selection, shared text sizing, and automatically saved preferences. Home is the main page. Settings itself opens General (appearance, language, text size, storage) and toggles its group; AI is its only child. All pages retain their state. Buttons use WPF-UI controls; standard types such as ComboBox, RadioButton, and Slider use the library's styles.

**Live transcription, translation, and speech output are connected, and each is optional.** Which services run is decided in Settings → AI: a service with no model selected is not enabled. Home shows a compact floating group (STT, Translate, TTS) without reserving transcript space. Drag its grip to reposition it across the window, including the title bar; click a module to inspect its selected model and edit its supported prompt. Save updates the shared AI settings; Close discards the dialog draft. STT/translation changes apply on the next session, and TTS changes on the next speech generation. STT without a model shows "Not enabled" and Start is unavailable; Translation shows "Missing STT" when it is selected but STT is not; TTS shows "Missing translation" when it is selected but translation is not enabled. With STT only, Home shows the Mandarin text alone; with translation too, English appears beside it; with TTS as well, completed English translations are sent to the selected speech model and played through the selected output. There is no separate mode switch. General settings lists Windows recording inputs and audio outputs, and remembers selected endpoints; Windows default follows the system's current default output. Each sentence shows queued, generating, playing, played, or failed status when speech is enabled; failed speech can be retried. No audio recording is saved. Changing input stops the run and retains its transcript; press Start to use the new input. Device loss preserves the selection/history and requires an explicit Start. There is no automatic fallback to another microphone. The message at the top of each page shrinks to a small icon with its collapse button and expands again from that icon.

Home's input meter measures samples received by this app. After configuring AI, selecting the mixer input, and pressing Start, speak into the mixer microphone: the bar should move with the signal and fall during silence. The status distinguishes **Receiving audio · signal detected**, **Receiving audio · silence**, and **No audio received**. Packet arrival expires after one second without data; Stop, input changes, and device loss clear the meter. A moving bar confirms signal, not speech intelligibility or translation quality.

Sample text is synthetic. Starting a fresh run replaces the displayed text after local configuration/key checks succeed. Stop immediately stops capture, then allows up to five seconds for final text/translation. Unfinished source segments are dropped on timeout with a warning. **Home → Save text exports completed Mandarin and finalized English to a UTF-8 `.txt` file, with a blank line between pairs. Partial text is omitted. Choose a destination in the save dialog; failures retain the transcript for retry. Transcripts otherwise remain in memory; continuous saving, recovery, and Word/HTML exports are not implemented.** Individual browser-tab capture, Scripture matching, global shortcuts, and configuration import/export also remain pending.

Settings → AI has three tabs: **Speech recognition (STT)**, **Translation**, and **Speech generation (TTS)**. Each tab lists its own models with add, edit, and delete, and a **Use this model** checkbox. At most one model per service is ticked; ticking none leaves that service not enabled. New models are picked from the built-in list (OpenAI, Groq STT, Azure Speech); OpenAI-compatible connections also accept a free-text model ID. Every model card has its own name, endpoint, API key, and, when the model supports it, a prompt (transcription prompt, translation instructions, or speech style instructions; blank uses the built-in default). To use one model for several supported services, add it in each section or use **Copy to**, which creates an independent entry with the same endpoint and key. Nothing is selected by default, and an Azure entry does not mean its live adapter exists. Deleting the selected model leaves that service not enabled. Configuration saves automatically; API keys save separately in Windows Credential Manager for the current user. Editing a key replaces it; use Remove key to delete it. Settings saved by earlier versions are upgraded on first load (assigned models and user-added connections are kept; their keys are copied to the new entries). Use **Test settings** (in the Translation section) to connect speech recognition and send a short translation probe before live use; this may incur a small API charge. **Test STT with audio file** (STT section) decodes a selected audio file locally to 24 kHz mono PCM16 and sends it to the selected STT service only; files are limited to 2 minutes and 30 MB. This uploads the selected audio and may incur provider charges. **Test speech playback** (TTS section) generates and plays a short English phrase using the selected speech service, which may incur provider charges. Model discovery remains pending.

## Try live transcription and translation

1. In **Settings → AI → Speech recognition (STT)**, add OpenAI · `gpt-live-transcribe`, enter your own API key, and keep **Use this model** ticked. The account needs API billing/credit and access to the selected models; a ChatGPT subscription alone is not API credit.
2. In **Translation**, add OpenAI · `gpt-4.1` (or **Copy to Translation** from the STT card, then check its model) with the key. Translation is optional; without it Home shows Mandarin only. For speech output, add OpenAI · `gpt-4o-mini-tts` in **Speech generation** (it requires translation) and use **Test speech playback** to confirm generation and the Windows output device. OpenAI-compatible Chat Completions translation endpoints are also supported; Azure STT/translation and compatible STT adapters are not implemented yet.
3. In **Settings → General**, select the Windows recording device connected to your mixer and the audio output for AI speech (or **Windows default**). Return Home, confirm the three status blocks show the services you expect, and press **Start**. Check the input meter, Traditional Chinese source, and American English translation. When TTS is enabled, verify each sentence's status progresses to **Played**; use **Retry speech** for failures. Partials use an ellipsis and are replaced in the same sentence pair. The current pair has a background highlight. Scrolling up pauses following; **Return to live** follows the newest line again.
4. Disconnect the network briefly. Home should show automatic reconnection; outage audio is discarded. Authentication, quota, rate-limit, and invalid-model errors require **Retry AI** after correction. Translation failures preserve Mandarin and mark affected English unavailable; missed translations are not replayed. Retry reloads keys/settings and reconnects while preserving history. Provider/key/model changes otherwise apply on the next Start.
5. Press **Stop**. The meter/capture must stop immediately and finalized text must remain. Starting a fresh session clears the previous display. Do not rely on this milestone to preserve service transcripts after closing.

The first adapters follow [OpenAI Realtime transcription](https://developers.openai.com/api/docs/guides/realtime-transcription) and [Chat Completions](https://developers.openai.com/api/reference/resources/chat/subresources/completions/methods/create). Windows requests 24 kHz mono PCM16 from WASAPI. OpenAI audio commits after 700 ms of quiet, at a relative pause near the eight-second limit, or at the limit itself. Groq uses a 500 ms pause or a four-second limit. Text sentence assembly runs separately. Silence-only buffers are cleared. English partial requests are coalesced/throttled, final requests take precedence for each pair, and superseded partial responses cannot overwrite final English. Confidence is not fabricated.

The eight-second display target and 90% read-aloud usability goal are **not yet measured**. Verify model access, input levels, phrase boundaries, mixed Mandarin/English, names, Scripture references, and long-session behavior with the interpreter before service use. Automatic NIV substitution is not implemented; Scripture currently receives ordinary live translation. Live requests incur the selected providers' charges, including partial translation requests.

## Use Groq for speech recognition

In **Settings → AI → Speech recognition (STT)**, choose **Groq · whisper-large-v3-turbo** or **Groq · whisper-large-v3**, click **Add**, enter your Groq API key, and enable **Use this model**. The endpoint is filled as `https://api.groq.com/openai/v1`. Obtain your key from the [Groq console](https://console.groq.com/keys). Groq entries support STT only in this release; translation and speech generation remain independently selectable services with their own keys.

Groq's [speech API](https://console.groq.com/docs/speech-to-text) accepts files rather than a Realtime transcription socket. The adapter builds WAV requests entirely in memory from the existing 24 kHz mono PCM16 input. It requests Mandarin (`language=zh`) and preserves available English words; the normalizer still displays Traditional Chinese. Each phrase gets one partial refresh after roughly two seconds, then a final request after a 500 ms pause or four-second phrase limit. A partial replaces its own sentence pair; final phrases do not overlap. These are initial heuristics, not a guarantee of linguistic sentence boundaries. Superseded partial responses are ignored, and an empty final retracts its temporary pair. No audio files are written.

At most two snapshots wait behind the active HTTP request. File tests apply backpressure; live capture retains its existing bounded queue and reconnects if the service cannot keep up. Network failures discard unsent snapshots and outage audio; authentication, quota, and rate-limit errors require manual Retry. Stop keeps the existing five-second finalization limit. API requests have an eight-second timeout.

**Cost/limits:** Groq bills a minimum of ten seconds per transcription request. Partial refreshes resend growing phrase audio, so billed audio can substantially exceed the session duration. Account request/audio limits may also prevent sustained live use. Check your [Groq limits](https://console.groq.com/docs/rate-limits) before service use. Prompts are context/spelling hints, not chat instructions; keep them concise and in the audio's language (Groq's limit is 224 tokens). A blank prompt uses a short Mandarin church vocabulary default. Accuracy, latency, boundary quality, and actual charges need validation on church speech.

**Test STT with audio file** uses this same adapter and prepares STT alone; selected translation/TTS services do not require keys for that diagnostic. **Test settings** checks Groq model access through `GET /models/{model}` before any audio is uploaded, then probes translation only if enabled. A successful access check does not guarantee remaining transcription quota. Developer tests and visual previews use fake HTTP/services and never read your Groq key or call the real service.

Input is predominantly Mandarin with occasional English words. Confidence reporting/highlighting is an optional enhancement, not a provider requirement. Supported connection formats are the initial extensibility scope; provider plugins are deferred. See `docs/product-discovery.md` for confirmed decisions and open setup details.

## Structure

### Interpretation quality

Adjacent STT phrases share a text buffer in both live modes. Sentence punctuation and selected Mandarin clause transitions can commit the complete prefix while keeping an unfinished tail. A plausible sentence-ending full stop can settle after 12 seconds without a continuation. Incomplete text stays provisional across audio chunks and flushes when input normally ends. Temporary text/English stays provisional, and TTS waits for finalized source and English. Normal input completion flushes completed STT text; cancellation or network failure drops provisional text. Trailing Mandarin full stops can wait for the next phrase; matching overlap at a phrase seam can be removed. Unfinished text may remain provisional longer than punctuated sentences.

Translation receives up to three preceding finalized Mandarin segments (400 characters each), separated from the current source and explicitly treated as context, not instructions. New runs clear context; retries retaining history keep same-session context. Default church vocabulary hints and conservative translation instructions reduce opportunities for misinterpretation but do not correct uncertain recognition automatically. Existing custom prompts are preserved. See [the quality spec and manual audio comparison protocol](docs/interpretation-quality-spec.md). Actual recognition accuracy and end-to-end delay still require a human-checked reference and provider-backed testing.

- `src/CVC.RealtimeInterpreter.Desktop/`: WPF-UI views and CommunityToolkit.Mvvm ViewModels; startup composition.
- `src/CVC.RealtimeInterpreter.Core/`: portable settings, transcript models, AI contracts, and isolated Windows platform services.
- `tests/`: portable Core tests.
- `docs/`: [product discovery](docs/product-discovery.md) and [architecture](docs/architecture.md).
- `artifacts/`: ignored build, intermediate, and publish output separated by project and build variant.

Core targets portable .NET 10 and Windows 11 (.NET Windows SDK baseline 10.0.22000.0). Windows implementations and the pinned NAudio.Wasapi dependency are excluded from the portable build.

## Development

Install the .NET 10 SDK selected by `global.json` and use Windows 11 for the desktop app. No mobile workloads are needed. Commands run from the repository root:

```powershell
dotnet restore CVC.RealtimeInterpreter.slnx
dotnet build CVC.RealtimeInterpreter.slnx
dotnet test tests/CVC.RealtimeInterpreter.Core.Tests
dotnet run --project src/CVC.RealtimeInterpreter.Desktop
dotnet format CVC.RealtimeInterpreter.slnx --verify-no-changes --no-restore
```

Build also restores dependencies automatically. Tests validate settings persistence, invalid/corrupt configuration, device selection, disconnect/reconnect policy, permission failures, late callbacks, and Stop during startup. Formatting rules live in `.editorconfig`; review XAML for one attribute per line.

For hardware validation, connect the mixer through an appropriate Windows audio interface, select that recording input in Settings → General, then Start/Stop on Home. Allow desktop microphone access in Windows privacy settings if denied. Check that unplugging the interface stops capture and that reconnecting does not restart it. A mixer AUX connector and signal level still need verification; an AUX socket alone is not a Windows recording device.

A read-only developer check enumerates real Windows inputs without opening capture:

```powershell
dotnet run --project src/CVC.RealtimeInterpreter.Desktop -- --inspect-audio-inputs artifacts/audio-inputs.json
```

To publish a framework-dependent Windows x64 application:

```powershell
dotnet publish src/CVC.RealtimeInterpreter.Desktop -c Release -r win-x64 --self-contained false
```

Run the Desktop executable from its output or publish directory; its Core dependency is copied automatically.

## Direct visual previews

Generate PNGs of the actual WPF views without Computer Use or opening a visible window:

```powershell
dotnet run --project src/CVC.RealtimeInterpreter.Desktop -- --render-preview artifacts/preview
```

The renderer uses synthetic text, fake audio/provider services, and an in-memory settings store. It does not read or change user settings, capture real audio, or call AI services. It renders Light/Dark Home, General, and AI views at 900×620 and 1280×850, Traditional Chinese examples, collapsed-sidebar examples, capturing/disconnected/access-denied states, and live/reconnecting/quota/missing-key states. An invisible WPF presentation source initializes normal control lifecycles before direct PNG rendering. Regression checks exercise navigation, language switching, preserved preferences/device selection, fake capture controls, actual Traditional Chinese conversion, live updates, and history scrolling. PNGs stay under ignored `artifacts/`.

Dedicated Home previews also cover **Not enabled**, **Missing STT**, and **Missing translation** in both languages, themes, and window sizes. Checks verify service availability, the Start button, and rendered empty-transcript guidance, including full text height and viewport bounds. Selectable model summary cards in AI settings switch between the three service editors without a second tab strip. Every page has an information tooltip beside its title. Tooltips use opaque backgrounds, untransformed text, and pixel alignment. General settings stack labels above fluid-width controls and scroll to the final storage section. Home stacks compact input and AI speech output meters beside the session controls to give transcripts more space. Microphone, application, and speaker icons identify routing; names and signal details appear in tooltips, while input failures remain visible. Hold the mute button or F8 while the app window is active to temporarily silence AI speech output; release to restore current playback. Transcription and translation continue, muted speech is not replayed, and leaving the window or Home clears held mute state. Application icons load asynchronously from the selected process instance, with a generic app fallback for unavailable icons. Start remains available when STT is selected even if translation is off; dependent TTS stays disabled. Return to live shares the Start/Stop toolbar to keep setup guidance visible in smaller windows. Service-state image names end in `-services-not-enabled.png`, `-services-missing-stt.png`, or `-services-missing-translation.png`.

Groq STT settings previews end in `-groq-stt.png`. They verify both catalog models, the default endpoint, prompt editing/defaults, localization, separate credentials, and the chunk/billing guidance using fake credentials only.

Provider previews use synthetic model entries and an in-memory credential store. UI checks cover per-service model management, prompts, custom models, copying between services, localization, deletion, password editing, credential failures, and exclusion of secrets from settings. A separate native storage check uses one temporary synthetic credential, verifies create/update/read/delete, and removes it in cleanup without reading existing provider keys:

```powershell
dotnet run --project src/CVC.RealtimeInterpreter.Desktop -- --check-credential-store artifacts/credential-check.json
```

These previews check client layout and visual states; actual window dragging, resizing, minimize/maximize, and close behavior still require runtime checks. Normal startup fits the initial window dimensions to the Windows work area.

## Settings

Preferences are saved to `%ProgramData%/CVC-RealtimeInterpreter/settings.json` when changed. The app displays a warning if permissions or storage prevent saving; do not run as administrator just to hide such failures. An installer/data-directory permission policy remains to be designed.

A missing file uses defaults without creating a file. An invalid file produces a warning and remains untouched on load; changing a preference subsequently writes a validated replacement. Settings are written through a temporary file and then replaced. No service data or credentials are part of this schema.

## Next integration work

Validate the live pipeline with the church's actual audio interface and account/model access. Evaluate quality, latency, silence/noise sensitivity, and costs on representative church speech, including Mandarin with English words. Continuous transcript saving/recovery and exports remain essential before service use. Speech generation/playback, individual browser-tab capture, and Scripture workflow follow. Preserve the service boundaries and coding style in `docs/architecture.md`.

### Application audio input (Windows 11)

Settings → General → Audio input also lists `App · process-name (PID …)` entries from Windows playback audio sessions. Play sound in the target app, press Refresh, select its entry, and press Start on Home. Microphones and mixer recording inputs remain available in the same selector. Application capture uses WASAPI process loopback, including the selected process and its child processes, rather than the entire speaker mix. A browser may expose an audio service process shared by several tabs; this is not individual-tab selection. Inactive but unexpired sessions remain listed during pauses. System sounds and this interpreter's own process are excluded.

Selections identify the process instance, including its start time. Restarted apps require Refresh and reselection; a reused PID cannot silently select another process. Process exit stops capture. Some protected or inaccessible applications cannot be captured. Validate real Chrome/Edge playback and isolation from a second app on the target computer; automated tests do not establish native driver behavior.

### Speech progress in the transcript

English speech progress is shown directly in the transcript: a shaded short phrase marks the current position, green words have played, and green words with strikethrough were silenced by the app's hold-to-mute control. Normal queued/generating/playing/played status lines are replaced by these text styles; failures retain their explanation and Retry button. The English text tooltip explains the styles and timing limits. Release mute to hear subsequent audio; muted words retain their strikes and are not replayed.

The current Audio Speech response contains a WAV without word timestamps. Word boundaries are **estimates**, weighted by word length and punctuation over the audio duration, not acoustic alignment. Phrase grouping uses punctuation, common conjunctions/prepositions, and a six-word maximum. Contractions and hyphenated words stay whole; original spaces and punctuation are preserved. If mute overlaps any estimated portion of a word, that whole word is struck. Position comes from the WASAPI output clock; muted intervals come from the actual source buffers silenced by this app, so read-ahead does not prematurely mark future words. This does not detect hardware mute, Windows mixer mute, or prove that a person heard the output.

Stop, input changes, and a new session cancel speech and clear the current-phrase shading while retaining already recorded word styles in the remaining history. Retrying failed speech begins a fresh progression. Native preview diagnostics include light/dark phrase progress and muted words at normal and large transcript sizes, without opening audio hardware or calling providers.

Run `dotnet run --project src/CVC.RealtimeInterpreter.Desktop -- --render-module-preview artifacts/module-status-preview` for focused light/dark Home previews and checks for module dragging, missing selections, and prompt saving using synthetic settings.
