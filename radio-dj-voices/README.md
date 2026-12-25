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

The `*.wav` recordings are ignored by git; `voices.json` and this README stay
tracked so the setup is reproducible.
