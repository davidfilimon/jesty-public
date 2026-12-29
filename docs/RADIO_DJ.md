# Radio DJ

Radio DJ is an optional spoken FM-style host between queued tracks on Jesty
Web/Desktop, iOS and Android. It uses library metadata, listening history, an optional local LLM
(Ollama) for scripts, and a local Chatterbox Turbo voice server. Everything runs
on your machine; no API key is required.

## Quick start (Docker)

The base stack stays unchanged. The optional overlay adds a `chatterbox` voice
server and an `ollama` container:

1. From a repo checkout run the setup helper (or in the folder with
   `docker-compose.yml`):

   ```bash
   sh scripts/radio-dj-setup.sh --check   # hardware preflight only
   sh scripts/radio-dj-setup.sh           # checks, downloads and starts the stack
   ```

   On a fresh install, `scripts/docker-setup.sh --with-radio-dj` runs the same
   helper after creating `.env`. The helper checks RAM, free disk, the NVIDIA
   GPU/VRAM and Docker's GPU runtime, picks CPU or CUDA automatically, starts
   the overlay and pulls the Ollama model only when the machine can handle it
   (`--no-llm` skips it, clears `RadioDj__LlmUrl` for the app and keeps built-in
   scripts without Ollama retries; `--llm-model=llama3.2:1b` uses a smaller
   model). It downloads the overlay and `radio-dj-voices/` when they are missing,
   and persists the chosen image/device/GPU/LLM settings in
   `radio-dj-gpu-override.yml` (a custom `RADIO_DJ_TTS_IMAGE` already in `.env`
   is kept).

2. Or start the overlay manually (the bundled `radio-dj-voices/jesty-dj.wav` is
   a usable default; replace it with your own 10–30 s dry recording and update
   `ref_text` in `radio-dj-voices/voices.json`):

   ```bash
   docker compose -f docker-compose.yml -f docker-compose.radio-dj.yml up -d
   docker compose -f docker-compose.yml -f docker-compose.radio-dj.yml exec ollama ollama pull llama3.2:3b
   ```

3. Open the admin panel → **Setup** → **Radio DJ**. The card shows live status
   (**Not configured / Unreachable / Ready**), a **Check again** button and a
   copyable setup command. Pick the station name, voice file(s), and style, then
   press **Preview voice** to hear the result.
4. In the listener's Profile → **Radio DJ**, enable the feature, choose how
   often it speaks (after every song, or every 2–15 songs), and optionally
   upload a short custom voice recording (up to 10 seconds) with its transcript.
   The toggle stays disabled until the server reports the voice server ready.

The first synthesis downloads the Chatterbox weights into the
`jesty-chatterbox-hf` volume, so it can take a few minutes. If you run without
the bundled overlay, point `RadioDj__TtsUrl` (or `RADIO_DJ_TTS_URL`) at any
OpenAI-compatible `/v1/audio/speech` endpoint and set `RadioDj__TtsVoice` to a
voice name that server knows.

### GPU

The default image is CPU-only. `scripts/radio-dj-setup.sh` chooses:

- **≥ 10 GB VRAM**: Chatterbox CUDA + Ollama on GPU;
- **6–10 GB VRAM**: Chatterbox CUDA + Ollama on CPU;
- **< 6 GB VRAM** (including 4 GB cards): CPU-only by default, because the
  standard Chatterbox CUDA image can run out of memory there. A low-VRAM
  patched image can be forced with `--gpu --force` (and setting its image via
  `RADIO_DJ_TTS_IMAGE`).

The script stores the CUDA image, device and GPU reservation in
`radio-dj-gpu-override.yml`; include it when running Compose manually so the
CUDA settings persist:

```bash
docker compose -f docker-compose.yml -f docker-compose.radio-dj.yml \
  -f radio-dj-gpu-override.yml up -d
```

Without the script, uncomment the `deploy` blocks in
`docker-compose.radio-dj.yml`, pass `RADIO_DJ_TTS_IMAGE=ghcr.io/doguitar/chatterbox-tts-openai:cuda`
and `RADIO_DJ_TTS_DEVICE=cuda:0` (or put them in `.env`). Docker needs
`nvidia-container-toolkit` for either.

### Idle GPU sleep

By default, `docker-compose.radio-dj.yml` runs `radio-dj-voices/idle-proxy.py`
in front of Chatterbox on port `8004`:

- Health probes (`/health`, `/v1/models`, `/api/model-info`) answer `200 OK`
  without touching CUDA, so laptops with NVIDIA Runtime D3 stay powered off at
  0 W (`suspended`) when nobody is listening (and CPU-only servers release RAM).
- Real synthesis requests wake the Chatterbox worker on demand and stop it again
  after `RADIO_DJ_IDLE_TIMEOUT_SECONDS` (default `300` seconds; set `0` to keep
  the worker loaded continuously). The first request after a stop includes the
  worker startup time, so keep `RADIO_DJ_WORKER_STARTUP_TIMEOUT` (default `75`
  seconds) below `RADIO_DJ_TIMEOUT_SECONDS` (default `90` seconds).
- The worker is launched with `python3 /app/server.py`, with `TTS_HOST=127.0.0.1`
  and `TTS_PORT` pointing at an internal port (`8005` by default). For
  `devnen/Chatterbox-TTS-Server`, set
  `RADIO_DJ_WORKER_CMD="uvicorn server:app --host 127.0.0.1 --port 8005"`.
- `scripts/radio-dj-setup.sh` downloads or updates
  `radio-dj-voices/idle-proxy.py` alongside the voice files before starting the
  overlay; manual Compose installs get it from the repository checkout.
- Jesty's admin GPU monitor checks `/sys/bus/pci/devices/*/power/runtime_status`
  before calling NVML so polling the dashboard does not wake a sleeping GPU.

## Voices and styles

- **Voice rotation** — put several cloned voices in `radio-dj-voices/voices.json`
  and list their aliases separated by commas under Admin → **Default voice
  file(s)**. Each new break rotates to the next configured voice.
- **Voice style** — `balanced`, `energetic`, or `smooth` changes the LLM's tone
  and the script pacing. It can also be set from the environment with
  `RADIO_DJ_STYLE`.
- **Pronunciation hints** — map tricky artist names, abbreviations, or symbols
  before they are sent to the voice server with
  `RADIO_DJ_PRONUNCIATIONS`, for example:

  ```env
  RADIO_DJ_PRONUNCIATIONS=T.I.=T I;SZA=Sizza
  ```

  Years (`1985` → “nineteen eighty five”), `&`, `%`, `feat.`, `DJ`, `FM`, `TV`,
  common initialisms (`EDM`, `BPM`, `USA`, `UK`, `NYC`, `MTV`, `FYI`, `aka`, `etc.`)
  and stylised artist/title spellings (`In Da Club` → “In duh Club”,
  `Juice WRLD` → “Juice World”, `The Weeknd`, `P!nk`, `SZA`, `B.U.G. Mafia` →
  “Bee You Gee Mafia”, `A$AP` → “Ay sap”, `JPEGMAFIA` → “Jay peg Mafia”) are
  expanded automatically. Your `RADIO_DJ_PRONUNCIATIONS` entries still run first
  and can override any built-in hint.
- **Natural delivery** — the LLM may use one native Chatterbox Turbo delivery
  tag (`[laugh]`, `[chuckle]`, `[gasp]`, or `[sigh]`) per break when it truly
  fits; other bracketed stage directions are stripped. Scripts stay short
  (18–30 words, 1–2 sentences) so Chatterbox renders them in one natural chunk,
  and TTS temperature defaults to `0.7` to reduce stumbles on artist names.
- **Script variety** — recent introductions are remembered per listener and
  passed back to the LLM so it does not reuse the same opening every break.
- **Audio mastering** — when FFmpeg is available the server trims silence,
  adds FM warmth around 165 Hz, tames synthetic sibilance at 6.5 kHz, applies
  a light broadcast EQ/compressor, normalises the voice to -16 LUFS, and pads
  the clip before it reaches the browser. If FFmpeg is missing the raw voice
  clip is used.
- **Per-listener custom voice** — each listener can upload 2–10 seconds of
  clean speech plus its exact transcript in Profile → Radio DJ, then switch
  between the server's default voice and their own. The server trims and
  converts the upload to mono WAV with FFmpeg, keeps it private to that account,
  and sends it to Chatterbox as a one-shot clone. Both the bundled
  `chatterbox-tts-openai` image and `devnen/Chatterbox-TTS-Server` are supported
  (the latter via `/upload_reference` + JSON `/tts`). If the custom voice fails,
  the break falls back to the server's default voice.
- **Mixing** — the next track starts under the host at 18% as a subtle radio
  bed, then ramps smoothly to full level when the break ends; quiet tracks also
  lower the host clip proportionally to their unapplied ReplayGain so the voice
  does not jump out over a quiet master. The browser adds a gentle safety
  EQ/compressor on top of the mastered clip.
- **Preview** — Profile → Radio DJ and Admin → Setup → Radio DJ both have a
  preview button that uses the same voice/style pipeline as real breaks.
- **Listening parties** — while hosting a party, the host publishes its active
  Radio DJ clip (id, script, voice and elapsed position) in the party state.
  Guests with Radio DJ enabled download the same clip from
  `/api/radio-dj/clips/{clipId}` and play it at the host's position, with their
  music ducked the same way. Guests with Radio DJ turned off hear the party
  music only; they never get a different voice. Guests do not generate their
  own breaks, and the voice stays shared only while both users are in the same
  active party.

## Environment variables

The compose overlay maps these optional variables:

| Variable | Default | Purpose |
| --- | --- | --- |
| `RADIO_DJ_TTS_URL` | `http://chatterbox:8004` | OpenAI-compatible speech endpoint |
| `RADIO_DJ_TTS_MODEL` | `tts-1` | Model name sent to the voice server |
| `RADIO_DJ_TTS_VOICE` | `jesty-dj.wav` | One voice or a comma-separated rotation list |
| `RADIO_DJ_TTS_IMAGE` | `ghcr.io/doguitar/chatterbox-tts-openai:cpu` | Chatterbox image (`:cuda` for NVIDIA) |
| `RADIO_DJ_TTS_DEVICE` | `cpu` | `cuda:0` with the CUDA image |
| `RADIO_DJ_LLM_URL` | `http://ollama:11434` | Local LLM endpoint (OpenAI-compatible `/v1/chat/completions`) |
| `RADIO_DJ_LLM_MODEL` | `llama3.2:3b` | Ollama model for scripts |
| `RADIO_DJ_STATION_NAME` | `Jesty FM` | Name spoken in the scripts |
| `RADIO_DJ_STYLE` | `balanced` | `balanced`, `energetic`, or `smooth` |
| `RADIO_DJ_PRONUNCIATIONS` | *(empty)* | `from=to` pairs separated by `;` |
| `RADIO_DJ_TIMEOUT_SECONDS` | `90` (overlay) | Per-request LLM/TTS timeout (app accepts 5–180); CPU mode needs a longer window |
| `RADIO_DJ_IDLE_TIMEOUT_SECONDS` | `300` | Stop the idle Chatterbox worker after this many seconds; `0` keeps it loaded |
| `RADIO_DJ_WORKER_STARTUP_TIMEOUT` | `75` | How long the idle proxy waits for the Chatterbox worker to answer |
| `RADIO_DJ_WORKER_CMD` | *(auto)* | Override the worker command, e.g. `"uvicorn server:app --host 127.0.0.1 --port 8005"` |

Additional appsettings keys (also usable as environment variables, e.g.
`RadioDj__TtsTemperature=0.9`):

| Key | Default | Purpose |
| --- | --- | --- |
| `RadioDj:MasterAudio` | `true` | Run FFmpeg mastering on synthesized clips |
| `RadioDj:FfmpegPath` | `ffmpeg` | FFmpeg executable |
| `RadioDj:TtsTemperature` | `0.7` | Forwarded to TTS when the server supports it |
| `RadioDj:TtsExaggeration` | *(unset)* | Forwarded to TTS (0.25–2.0) |
| `RadioDj:TtsCfgWeight` | *(unset)* | Forwarded to TTS (0–1) |
| `RadioDj:TtsSpeed` | *(unset)* | Forwarded to TTS (0.5–2) |
| `RadioDj:TimeoutSeconds` | `30` | Per-request LLM/TTS timeout (5–180; overlay sets `90`) |

Only enable the extra `Tts*` parameters for your voice server if it documents
them; unknown fields may be ignored or rejected. The bundled Chatterbox image
uses the generation settings in `radio-dj-voices/voices.json`.

## Status probe

`GET /api/radio-dj/status` checks the configured voice server with a short,
cached GET probe (`/health`, `/v1/models`, or `/api/model-info` for
`devnen/Chatterbox-TTS-Server`) and returns `ready`, `ttsReachable` and
`llmReachable` alongside the older `enabled` / `ttsConfigured` flags. It never
POSTs to `/v1/audio/speech`, so opening Profile or the admin panel does not
start GPU inference. Clients only enable the listener toggle when `ready` is
true (falling back to `enabled && ttsConfigured` against older servers).

## Notes

- Radio DJ is available on Web/Desktop, iOS and Android. Custom voice uploads
  and the default/custom selection live in Profile → Radio DJ on Web/Desktop;
  the selected voice is stored per account on the server, so it also applies on
  phones signed in to the same account.
- If the LLM is slow or unavailable, the server falls back to built-in
  templates. If TTS fails, the break stays silent and music continues normally.
- The client prefetches the next break well before the current track ends and
  retries a failed prefetch after a short cooldown instead of staying silent for
  the whole track.
