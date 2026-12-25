# Radio DJ voices

This folder is mounted as `/config` in the optional Chatterbox Turbo container
from `docker-compose.radio-dj.yml`.

1. Put a clean reference recording here as `jesty-dj.wav` (or `.mp3` / `.flac`
   / `.m4a` if you convert it; the server's reference setup expects WAV by
   default). Use 10–30 seconds of dry speech with no music or reverb.
2. Edit `voices.json` and update `ref_text` to the exact text spoken in the
   recording. Keeping the reference and transcript aligned gives the most
   natural cloning.
3. To rotate between several host voices, add aliases here and list them,
   comma-separated, in the admin panel under **Default voice file(s)**, for
   example `jesty-dj.wav, jesty-night.wav`.

`idle-proxy.py` is the small auto-sleep HTTP proxy that
`docker-compose.radio-dj.yml` runs in front of Chatterbox (mounted at
`/config`). It answers health checks without starting the worker and wakes the
worker only for real synthesis requests, then stops it after the idle timeout.

Keep `idle-proxy.py` here so the `/config` mount can find it; the setup helper
downloads it when missing. The `*.wav` recordings are ignored by git; `voices.json`,
`idle-proxy.py` and this README stay tracked so the setup is reproducible.
