# CVC-RealtimeInterpreter

Windows 11 assistant for church interpreters, built with C#, .NET 10, and WPF.

## Current milestone

The foundation provides two production projects, a WPF-UI Gallery-style shell with collapsible left-side navigation, English/Traditional Chinese labels, sentence-aligned sample text, theme selection, shared text sizing, and automatically saved preferences. Home is the main page. Settings itself opens General (appearance, language, text size, storage) and toggles its group; AI is its only child. All pages retain their state. Buttons use WPF-UI controls; standard types such as ComboBox, RadioButton, and Slider use the library's styles.

**Stage 1 live transcription and translation are connected. Stage 2 speech output is now available.** General settings lists Windows recording inputs and audio outputs, and remembers selected endpoints. Home Start connects the selected STT/translation services and captures the selected input. Audio is uploaded to STT while running; text is sent to translation. In Stage 2, completed English translations are sent to the assigned speech provider and played through the selected output; Windows default follows the system's current default output. Each sentence shows queued, generating, playing, played, or failed status; failed speech can be retried. No audio recording is saved. Changing input stops the run and retains its transcript; press Start to use the new input. Device loss preserves the selection/history and requires an explicit Start. There is no automatic fallback to another microphone.

Home's input meter measures samples received by this app. After configuring AI, selecting the mixer input, and pressing Start, speak into the mixer microphone: the bar should move with the signal and fall during silence. The status distinguishes **Receiving audio · signal detected**, **Receiving audio · silence**, and **No audio received**. Packet arrival expires after one second without data; Stop, input changes, and device loss clear the meter. A moving bar confirms signal, not speech intelligibility or translation quality.

Sample text is synthetic. Starting a fresh run replaces the displayed text after local configuration/key checks succeed. Stop immediately stops capture, then allows up to five seconds for final text/translation. Unfinished source segments are dropped on timeout with a warning. **Transcripts currently exist only in memory; continuous saving, recovery, and Word/text/HTML exports are not implemented.** Chrome capture, Scripture matching, global shortcuts, and configuration import/export also remain pending. Stage 1 remains the default; Stage 2 is an explicit choice.

Settings → AI has **Service assignments** and **Provider connections** tabs. OpenAI and Azure Speech templates are included; additional named connections can use OpenAI, Azure Speech, or OpenAI-compatible formats. Add model identifiers/capabilities and select a provider/model independently for STT, translation, and speech generation. No services are assigned by default. Tags describe configured capabilities; custom models are user-declared and unverified, and an Azure template does not mean its live adapter exists. Clear assignments before deleting a referenced provider/model. Configuration saves automatically; API keys save separately in Windows Credential Manager for the current user. Editing a key replaces it; use Remove key to delete it. Use **Test settings** to connect speech recognition and send a short translation probe before live use; this may incur a small API charge. **Test STT with audio file** decodes a selected audio file locally to 24 kHz mono PCM16 and sends it to the assigned live STT service only; files are limited to 2 minutes and 30 MB. This uploads the selected audio and may incur provider charges. **Test speech playback** generates and plays a short English phrase using the assigned speech service, which may incur provider charges. Model discovery remains pending.

## Try live Stage 1

1. In **Settings → AI → Provider connections**, select OpenAI and enter your own API key. The account needs API billing/credit and access to the selected models; a ChatGPT subscription alone is not API credit.
2. In **Service assignments**, select OpenAI / `gpt-live-transcribe` for STT and OpenAI / `gpt-4.1` for translation. Stage 1 does not require a speech-generation assignment or key. For Stage 2, assign OpenAI / `gpt-4o-mini-tts` to speech generation and use **Test speech playback** to confirm generation and the Windows output device. OpenAI-compatible Chat Completions translation endpoints are also supported; Azure STT/translation and compatible STT adapters are not implemented yet.
3. In **Settings → General**, select the Windows recording device connected to your mixer and the audio output for AI speech (or **Windows default**). Return Home, choose **Stage 1 · Display only** or **Stage 2 · AI speech**, and press **Start**. Check the input meter, Traditional Chinese source, and American English translation. In Stage 2, verify each sentence's status progresses to **Played**; use **Retry speech** for failures. Partials use an ellipsis and are replaced in the same sentence pair. The current pair has a background highlight. Scrolling up pauses following; **Return to live** follows the newest line again.
4. Disconnect the network briefly. Home should show automatic reconnection; outage audio is discarded. Authentication, quota, rate-limit, and invalid-model errors require **Retry AI** after correction. Translation failures preserve Mandarin and mark affected English unavailable; missed translations are not replayed. Retry reloads keys/settings and reconnects while preserving history. Provider/key/model changes otherwise apply on the next Start.
5. Press **Stop**. The meter/capture must stop immediately and finalized text must remain. Starting a fresh session clears the previous display. Do not rely on this milestone to preserve service transcripts after closing.

The first adapters follow [OpenAI Realtime transcription](https://developers.openai.com/api/docs/guides/realtime-transcription) and [Chat Completions](https://developers.openai.com/api/reference/resources/chat/subresources/completions/methods/create). Windows requests 24 kHz mono PCM16 from WASAPI. Client phrase detection commits after 500 ms of quiet or four seconds of continuous audio; these are initial technical heuristics, not a guaranteed linguistic sentence detector. Silence-only buffers are cleared. English partial requests are coalesced/throttled, final requests take precedence for each pair, and superseded partial responses cannot overwrite final English. Confidence is not fabricated.

The eight-second display target and 90% read-aloud usability goal are **not yet measured**. Verify model access, input levels, phrase boundaries, mixed Mandarin/English, names, Scripture references, and long-session behavior with the interpreter before service use. Automatic NIV substitution is not implemented; Scripture currently receives ordinary live translation. Live requests incur the selected providers' charges, including partial translation requests.

Input is predominantly Mandarin with occasional English words. Confidence reporting/highlighting is an optional enhancement, not a provider requirement. Supported connection formats are the initial extensibility scope; provider plugins are deferred. See `docs/product-discovery.md` for confirmed decisions and open setup details.

## Structure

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

Provider previews use synthetic assignments and an in-memory credential store. UI checks cover independent role selection, localization, custom models, protected deletion, password editing, credential failures, and exclusion of secrets from settings. A separate native storage check uses one temporary synthetic credential, verifies create/update/read/delete, and removes it in cleanup without reading existing provider keys:

```powershell
dotnet run --project src/CVC.RealtimeInterpreter.Desktop -- --check-credential-store artifacts/credential-check.json
```

These previews check client layout and visual states; actual window dragging, resizing, minimize/maximize, and close behavior still require runtime checks. Normal startup fits the initial window dimensions to the Windows work area.

## Settings

Preferences are saved to `%ProgramData%/CVC-RealtimeInterpreter/settings.json` when changed. The app displays a warning if permissions or storage prevent saving; do not run as administrator just to hide such failures. An installer/data-directory permission policy remains to be designed.

A missing file uses defaults without creating a file. An invalid file produces a warning and remains untouched on load; changing a preference subsequently writes a validated replacement. Settings are written through a temporary file and then replaced. No service data or credentials are part of this schema.

## Next integration work

Validate the live pipeline with the church's actual audio interface and account/model access. Evaluate quality, latency, silence/noise sensitivity, and costs on representative church speech, including Mandarin with English words. Continuous transcript saving/recovery and exports remain essential before service use. Speech generation/playback, browser capture, and Scripture workflow follow. Preserve the service boundaries and coding style in `docs/architecture.md`.
