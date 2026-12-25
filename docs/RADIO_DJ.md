# Radio DJ

Radio DJ is an optional spoken FM-style host between queued tracks on Jesty
Web/Desktop, iOS and Android. It uses library metadata, listening history, an optional local LLM
(Ollama) for scripts, and a local Chatterbox Turbo voice server. Everything runs
on your machine; no API key is required.

## Quick start (Docker)

The base stack stays unchanged. The optional overlay adds a `chatterbox` voice
server and an `ollama` container:

1. Put a clean reference recording at `radio-dj-voices/jesty-dj.wav` (10–30
   seconds of dry speech, no music or reverb). Edit `radio-dj-voices/voices.json`
   so `ref_text` matches what is spoken in the clip. See
   [`radio-dj-voices/README.md`](../radio-dj-voices/README.md) for adding more
   voices.
2. Start the stack:

   ```bash
   docker compose -f docker-compose.yml -f docker-compose.radio-dj.yml up -d
   docker compose -f docker-compose.yml -f docker-compose.radio-dj.yml exec ollama ollama pull llama3.2:3b
   ```

3. Open the admin panel → **Setup** → **Radio DJ**. Pick the station name, voice
   file(s), and style, then press **Preview voice** to hear the result.
4. In the listener's Profile → **Radio DJ**, enable the feature, choose how
   often it speaks (after every song, or every 2–15 songs), and optionally
   upload a short custom voice recording (up to 10 seconds) with its transcript.

The first synthesis downloads the Chatterbox weights into the
`jesty-chatterbox-hf` volume, so it can take a few minutes. If you run without
the bundled overlay, point `RadioDj__TtsUrl` (or `RADIO_DJ_TTS_URL`) at any
OpenAI-compatible `/v1/audio/speech` endpoint and set `RadioDj__TtsVoice` to a
voice name that server knows.

### GPU

The default image is CPU-only. For NVIDIA GPUs use the CUDA image and device:

```bash
RADIO_DJ_TTS_IMAGE=ghcr.io/doguitar/chatterbox-tts-openai:cuda \
RADIO_DJ_TTS_DEVICE=cuda:0 \
docker compose -f docker-compose.yml -f docker-compose.radio-dj.yml up -d
```

Uncomment the `deploy` blocks in `docker-compose.radio-dj.yml` to reserve the
GPU for `chatterbox` and/or `ollama`.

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
  RADIO_DJ_PRONUNCIATIONS=T.I.=T I;A$AP=A S A P;SZA=Sizza
  ```

  Years (`1985` → “nineteen eighty five”), `&`, `%`, `feat.`, `DJ`, `FM`, `TV`,
  common initialisms (`EDM`, `BPM`, `USA`, `UK`, `NYC`, `MTV`, `FYI`, `aka`, `etc.`)
  and stylised artist/title spellings (`In Da Club` → “In duh Club”,
  `Juice WRLD` → “Juice World”, `The Weeknd`, `P!nk`, `SZA`) are expanded
  automatically. Your `RADIO_DJ_PRONUNCIATIONS` entries still run first and can
  override any built-in hint.
- **Script variety** — recent introductions are remembered per listener and
  passed back to the LLM so it does not reuse the same opening every break.
- **Audio mastering** — when FFmpeg is available the server trims silence,
  applies a light broadcast EQ/compressor, normalises the voice to -16 LUFS,
  and pads the clip before it reaches the browser. If FFmpeg is missing the raw
  voice clip is used.
- **Per-listener custom voice** — each listener can upload 2–10 seconds of
  clean speech plus its exact transcript in Profile → Radio DJ, then switch
  between the server's default voice and their own. The server trims and
  converts the upload to mono WAV with FFmpeg, keeps it private to that account,
  and sends it to Chatterbox as a one-shot clone. Both the bundled
  `chatterbox-tts-openai` image and `devnen/Chatterbox-TTS-Server` are supported
  (the latter via `/upload_reference` + JSON `/tts`). If the custom voice fails,
  the break falls back to the server's default voice.
- **Mixing** — the music ducks to 22% with a short ramp while the host speaks;
  the browser adds a gentle safety EQ/compressor on top of the mastered clip.
- **Preview** — Profile → Radio DJ and Admin → Setup → Radio DJ both have a
  preview button that uses the same voice/style pipeline as real breaks.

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

Additional appsettings keys (also usable as environment variables, e.g.
`RadioDj__TtsTemperature=0.9`):

| Key | Default | Purpose |
| --- | --- | --- |
| `RadioDj:MasterAudio` | `true` | Run FFmpeg mastering on synthesized clips |
| `RadioDj:FfmpegPath` | `ffmpeg` | FFmpeg executable |
| `RadioDj:TtsTemperature` | *(unset)* | Forwarded to TTS when the server supports it |
| `RadioDj:TtsExaggeration` | *(unset)* | Forwarded to TTS (0.25–2.0) |
| `RadioDj:TtsCfgWeight` | *(unset)* | Forwarded to TTS (0–1) |
| `RadioDj:TtsSpeed` | *(unset)* | Forwarded to TTS (0.5–2) |
| `RadioDj:TimeoutSeconds` | `30` | Per-request LLM/TTS timeout (5–90) |

Only enable the extra `Tts*` parameters for your voice server if it documents
them; unknown fields may be ignored or rejected. The bundled Chatterbox image
uses the generation settings in `radio-dj-voices/voices.json`.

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
