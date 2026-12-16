#!/usr/bin/env python3
"""
Offline audio feature extraction for Jesty.

The server stores the result and uses it for the "mood" controls on Home.
Features are intentionally simple and local: tempo, energy, brightness,
acousticness and a valence estimate derived from the detected key mode and
the spectral/tempo profile. An EBU R128-style gated loudness and peak are
measured too, so clients can normalise playback volume (ReplayGain-style).
No external service and no genre tags are needed, so tracks that predate
this feature can be analysed as well.

Requires ffmpeg (already installed by the server installer) and numpy:

    python3 -m pip install numpy

Usage:

    python3 analyze-audio.py --library /var/lib/jesty/music --output /tmp/features.json
"""

from __future__ import annotations

import argparse
import json
import math
import os
import subprocess
import sys
import time

try:
    import numpy as np
except ImportError:  # pragma: no cover - exercised on a fresh install
    print("numpy is required for audio analysis: python3 -m pip install numpy", file=sys.stderr)
    raise SystemExit(2)

SAMPLE_RATE = 22_050
FRAME = 2_048
HOP = 512
MAX_SECONDS = 120
MEL_BANDS = 26
MFCC_COUNT = 13
PROGRESS_PREFIX = "[jesty] "
# Checkpointing keeps a cancelled or killed run from throwing away everything it
# already decoded. Writing the small JSON file every half minute is cheap.
CHECKPOINT_EVERY = 25
CHECKPOINT_SECONDS = 30.0
AUDIO_EXTENSIONS = {
    ".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".opus", ".wma", ".aiff", ".aif",
}
MAJOR_PROFILE = np.array(
    [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88],
    dtype=np.float64,
)
MINOR_PROFILE = np.array(
    [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17],
    dtype=np.float64,
)


def clamp(value: float, low: float = 0.0, high: float = 1.0) -> float:
    return max(low, min(high, value))


def mel_filterbank(sample_rate: int, frame_size: int, bands: int) -> np.ndarray:
    """Triangular filters on the mel scale, HTK-style."""

    def hz_to_mel(hz: float) -> float:
        return 2595.0 * math.log10(1.0 + hz / 700.0)

    def mel_to_hz(mel: float) -> float:
        return 700.0 * (10.0 ** (mel / 2595.0) - 1.0)

    points = np.linspace(hz_to_mel(40.0), hz_to_mel(sample_rate / 2.0), bands + 2)
    bins = np.floor((frame_size + 1) * np.array([mel_to_hz(point) for point in points]) / sample_rate)
    bins = np.clip(bins.astype(int), 0, frame_size // 2)

    filters = np.zeros((bands, frame_size // 2 + 1), dtype=np.float64)
    for band in range(1, bands + 1):
        left, center, right = bins[band - 1], bins[band], bins[band + 1]
        center = max(center, left + 1)
        right = max(right, center + 1)
        for index in range(left, center):
            filters[band - 1, index] = (index - left) / max(1, center - left)
        for index in range(center, right):
            filters[band - 1, index] = (right - index) / max(1, right - center)
    return filters


def dct_matrix(count: int, bands: int) -> np.ndarray:
    """Orthonormal DCT-II, the last step of a mel-cepstrum."""
    matrix = np.zeros((count, bands), dtype=np.float64)
    for row in range(count):
        scale = math.sqrt(1.0 / bands) if row == 0 else math.sqrt(2.0 / bands)
        for column in range(bands):
            matrix[row, column] = scale * math.cos(
                math.pi * row * (2 * column + 1) / (2 * bands)
            )
    return matrix


MEL_FILTERS = mel_filterbank(SAMPLE_RATE, FRAME, MEL_BANDS)
DCT_MATRIX = dct_matrix(MFCC_COUNT, MEL_BANDS)


def timbre(magnitude: np.ndarray) -> tuple[list[float], list[float]]:
    """MFCC mean and deviation over the frames: the timbre the six scalars miss."""
    # einsum instead of @: Accelerate's BLAS reports spurious divide-by-zero/
    # overflow flags on Apple silicon even though these products stay finite.
    mel = np.maximum(np.einsum("ij,jk->ik", np.square(magnitude), MEL_FILTERS.T), 1e-10)
    coefficients = np.einsum("ij,jk->ik", np.log(mel), DCT_MATRIX.T)
    return (
        [round(float(value), 3) for value in coefficients.mean(axis=0)],
        [round(float(value), 3) for value in coefficients.std(axis=0)],
    )


def biquad_coefficients(sample_rate: int) -> list[tuple[np.ndarray, np.ndarray]]:
    """BS.1770 K-weighting: a +4 dB high shelf at 1.5 kHz and a 38 Hz high-pass.

    The coefficients are derived for whatever sample rate the decoder uses,
    instead of reusing the fixed 48 kHz table.
    """
    shelf_gain = 4.0
    shelf_q = 0.7
    shelf_fc = 1_500.0
    a = 10.0 ** (shelf_gain / 40.0)
    w0 = 2.0 * math.pi * shelf_fc / sample_rate
    alpha = math.sin(w0) / (2.0 * shelf_q)
    cos_w0 = math.cos(w0)
    sqrt_a = math.sqrt(a)
    shelf_b = np.array([
        a * ((a + 1.0) + (a - 1.0) * cos_w0 + 2.0 * sqrt_a * alpha),
        -2.0 * a * ((a - 1.0) + (a + 1.0) * cos_w0),
        a * ((a + 1.0) + (a - 1.0) * cos_w0 - 2.0 * sqrt_a * alpha),
    ]) / ((a + 1.0) - (a - 1.0) * cos_w0 + 2.0 * sqrt_a * alpha)
    shelf_a = np.array([
        1.0,
        2.0 * ((a - 1.0) - (a + 1.0) * cos_w0) / ((a + 1.0) - (a - 1.0) * cos_w0 + 2.0 * sqrt_a * alpha),
        ((a + 1.0) - (a - 1.0) * cos_w0 - 2.0 * sqrt_a * alpha) / ((a + 1.0) - (a - 1.0) * cos_w0 + 2.0 * sqrt_a * alpha),
    ])

    highpass_q = 0.5
    highpass_fc = 38.0
    w0 = 2.0 * math.pi * highpass_fc / sample_rate
    alpha = math.sin(w0) / (2.0 * highpass_q)
    cos_w0 = math.cos(w0)
    highpass_b = np.array([
        (1.0 + cos_w0) / 2.0,
        -(1.0 + cos_w0),
        (1.0 + cos_w0) / 2.0,
    ]) / (1.0 + alpha)
    highpass_a = np.array([
        1.0,
        -2.0 * cos_w0 / (1.0 + alpha),
        (1.0 - alpha) / (1.0 + alpha),
    ])
    return [(shelf_b, shelf_a), (highpass_b, highpass_a)]


def apply_biquad(samples: np.ndarray, b: np.ndarray, a: np.ndarray) -> np.ndarray:
    """Filters the whole block in the frequency domain.

    A recursive Python loop over tens of seconds of audio is far too slow, and
    the biquad is linear, so its frequency response can be applied with one
    FFT and an inverse FFT instead.
    """
    count = samples.size
    if count == 0:
        return samples.astype(np.float64)
    spectrum = np.fft.rfft(samples.astype(np.float64))
    frequencies = np.fft.rfftfreq(count)
    z = np.exp(-2j * np.pi * frequencies)
    response = (b[0] + b[1] * z + b[2] * z * z) / (a[0] + a[1] * z + a[2] * z * z)
    return np.fft.irfft(spectrum * response, n=count)


def integrated_loudness(samples: np.ndarray, sample_rate: int = SAMPLE_RATE) -> float | None:
    """Gated integrated loudness in LUFS (BS.1770-style, mono).

    Returns None for silence: there is no useful gain for a track that produces
    no sound, and a fabricated number would make playback turn it up forever.
    """
    if samples.size == 0:
        return None
    weighted = samples.astype(np.float64)
    for b, a in biquad_coefficients(sample_rate):
        weighted = apply_biquad(weighted, b, a)

    block = int(round(0.4 * sample_rate))
    step = int(round(0.1 * sample_rate))
    if weighted.size < block:
        padded = np.zeros(block, dtype=np.float64)
        padded[: weighted.size] = weighted
        weighted = padded
    squared = np.concatenate(([0.0], np.cumsum(weighted * weighted)))
    starts = np.arange(0, weighted.size - block + 1, step)
    if starts.size == 0:
        starts = np.array([0])
    mean_square = (squared[starts + block] - squared[starts]) / block

    # Absolute gate at -70 LUFS, then a relative gate 10 LU below the ungated
    # average, exactly like BS.1770's loudness range.
    absolute_gate = 10.0 ** ((-70.0 + 0.691) / 10.0)
    above_absolute = mean_square[mean_square > absolute_gate]
    if above_absolute.size == 0:
        return None
    relative_gate = (np.mean(above_absolute)) * (10.0 ** (-10.0 / 10.0))
    gated = mean_square[(mean_square > absolute_gate) & (mean_square > relative_gate)]
    if gated.size == 0:
        return None
    return float(-0.691 + 10.0 * math.log10(float(np.mean(gated))))


def peak_level(samples: np.ndarray) -> float:
    """Highest absolute sample in the decoded signal."""
    if samples.size == 0:
        return 0.0
    return float(np.max(np.abs(samples)))


def collect_files(root: str) -> list[str]:
    found: list[str] = []
    for directory, _, names in os.walk(root):
        for name in names:
            if os.path.splitext(name)[1].lower() in AUDIO_EXTENSIONS:
                found.append(os.path.join(directory, name))
    return sorted(found)


def decode(path: str, max_seconds: int) -> np.ndarray:
    try:
        result = subprocess.run(
            [
                "ffmpeg", "-v", "error",
                # Only read the file itself: uploaded media must not make ffmpeg
                # follow HLS/playlist references to the network.
                "-protocol_whitelist", "file",
                "-i", path,
                "-t", str(max_seconds),
                "-ac", "1", "-ar", str(SAMPLE_RATE),
                "-f", "f32le", "-",
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            check=False,
            # A corrupt file can wedge ffmpeg forever. subprocess.run kills the
            # process on timeout, so a single bad track can't stall the run.
            timeout=max(60, max_seconds * 2),
        )
    except subprocess.TimeoutExpired as error:
        raise RuntimeError("ffmpeg timed out while decoding the file") from error
    if result.returncode != 0:
        message = result.stderr.decode("utf-8", "ignore").strip()
        raise RuntimeError(message[:300] or "ffmpeg could not decode the file")
    samples = np.frombuffer(result.stdout, dtype=np.float32)
    if samples.size < SAMPLE_RATE:
        raise RuntimeError("audio is too short to analyse")
    return samples


def frame_signal(samples: np.ndarray) -> np.ndarray:
    count = 1 + (samples.size - FRAME) // HOP
    if count <= 0:
        padded = np.zeros(FRAME, dtype=np.float32)
        padded[: min(samples.size, FRAME)] = samples[:FRAME]
        return padded[None, :]
    offsets = HOP * np.arange(count)[:, None]
    indices = offsets + np.arange(FRAME)[None, :]
    return samples[indices]


def spectral_flux(magnitude: np.ndarray) -> np.ndarray:
    if magnitude.shape[0] < 2:
        return np.zeros(1, dtype=np.float64)
    difference = np.diff(magnitude, axis=0)
    return np.maximum(difference, 0.0).sum(axis=1)


def estimate_tempo(flux: np.ndarray) -> tuple[float | None, float]:
    if flux.size < 8 or np.allclose(flux, 0.0):
        return None, 0.0
    centered = flux - flux.mean()
    correlation = np.correlate(centered, centered, mode="full")[centered.size - 1:]
    frames_per_second = SAMPLE_RATE / HOP
    min_lag = max(2, int(frames_per_second * 60 / 200))
    max_lag = min(correlation.size - 1, int(frames_per_second * 60 / 50))
    if max_lag <= min_lag:
        return None, 0.0
    segment = correlation[min_lag:max_lag]
    lag = min_lag + int(np.argmax(segment))
    strength = float(segment.max() / (np.mean(np.abs(segment)) + 1e-9))
    return 60.0 * frames_per_second / lag, clamp((strength - 1.0) / 6.0)


def key_mode(chroma: np.ndarray) -> tuple[bool, float]:
    """Returns (is_major, confidence) from a 12-bin chroma vector."""
    if chroma.size != 12 or chroma.sum() <= 0:
        return True, 0.0
    normalized = chroma / chroma.sum()

    def best(profile: np.ndarray) -> float:
        scores = []
        for shift in range(12):
            scores.append(float(np.dot(normalized, np.roll(profile, shift))))
        return max(scores)

    major = best(MAJOR_PROFILE)
    minor = best(MINOR_PROFILE)
    total = major + minor + 1e-9
    return major >= minor, abs(major - minor) / total


def analyze(path: str, max_seconds: int) -> dict:
    samples = decode(path, max_seconds)
    frames = frame_signal(samples)
    window = np.hanning(FRAME).astype(np.float32)
    magnitude = np.abs(np.fft.rfft(frames * window, axis=1))
    frequencies = np.fft.rfftfreq(FRAME, 1.0 / SAMPLE_RATE)

    rms_values = np.sqrt(np.mean(np.square(frames.astype(np.float64)), axis=1) + 1e-12)
    level = float(np.percentile(rms_values, 90))
    energy = clamp((20.0 * math.log10(level + 1e-9) + 40.0) / 40.0)

    magnitude_sum = magnitude.sum(axis=1) + 1e-9
    centroids = (magnitude * frequencies[None, :]).sum(axis=1) / magnitude_sum
    brightness = clamp((float(np.median(centroids)) - 300.0) / 3_700.0)

    flux = spectral_flux(magnitude)
    bpm, beat_strength = estimate_tempo(flux)

    valid = (frequencies > 65.0) & (frequencies < 2_000.0)
    chroma = np.zeros(12, dtype=np.float64)
    if valid.any():
        pitch = np.round(12.0 * np.log2(frequencies[valid] / 440.0)).astype(int) % 12
        weights = magnitude[:, valid].sum(axis=0)
        for index, pitch_class in enumerate(pitch):
            chroma[pitch_class] += weights[index]
    is_major, key_confidence = key_mode(chroma)

    tempo_norm = clamp(((bpm or 90.0) - 70.0) / 90.0)
    mode_bias = (0.12 if is_major else -0.12) * max(0.25, key_confidence)
    valence = clamp(
        0.5
        + mode_bias
        + 0.25 * (brightness - 0.5)
        + 0.15 * (tempo_norm - 0.5)
        + 0.15 * (energy - 0.5)
    )
    danceability = clamp(0.45 + 0.35 * tempo_norm + 0.20 * beat_strength)
    acousticness = clamp(0.95 - 0.90 * energy - 0.15 * beat_strength)
    mfcc_mean, mfcc_std = timbre(magnitude)
    loudness = integrated_loudness(samples)
    peak = peak_level(samples)

    return {
        "filePath": os.path.abspath(path),
        "bpm": round(bpm, 1) if bpm else None,
        "energy": round(energy, 3),
        "valence": round(valence, 3),
        "danceability": round(danceability, 3),
        "brightness": round(brightness, 3),
        "acousticness": round(acousticness, 3),
        "mfccMean": mfcc_mean,
        "mfccStd": mfcc_std,
        "integratedLoudness": round(loudness, 2) if loudness is not None else None,
        "peak": round(peak, 4),
    }


def write_output(path: str, songs: list[dict], errors: list[dict]) -> None:
    """Write the result atomically, so a killed run leaves the last checkpoint."""
    output_directory = os.path.dirname(os.path.abspath(path))
    os.makedirs(output_directory, exist_ok=True)
    temporary = f"{path}.tmp"
    with open(temporary, "w", encoding="utf-8") as handle:
        json.dump({"songs": songs, "errors": errors}, handle)
    os.replace(temporary, path)


def main() -> int:
    parser = argparse.ArgumentParser(description="Extract Jesty audio features.")
    parser.add_argument("--library", required=True, help="music library root")
    parser.add_argument("--output", required=True, help="JSON file to write")
    parser.add_argument(
        "--max-seconds",
        type=int,
        default=MAX_SECONDS,
        help=f"only analyse the first N seconds (default {MAX_SECONDS})",
    )
    parser.add_argument(
        "--existing",
        help='JSON file with {"paths": [...]} that already have current features',
    )
    args = parser.parse_args()

    if not os.path.isdir(args.library):
        print(f"Library directory not found: {args.library}", file=sys.stderr)
        return 2

    already: set[str] = set()
    if args.existing:
        try:
            with open(args.existing, encoding="utf-8") as handle:
                cached = json.load(handle)
            already = {
                os.path.realpath(path)
                for path in cached.get("paths", [])
                if isinstance(path, str)
            }
        except (OSError, ValueError) as error:
            print(f"warning: could not read {args.existing}: {error}", file=sys.stderr)

    paths = collect_files(args.library)
    pending = [path for path in paths if os.path.realpath(path) not in already]
    songs: list[dict] = []
    errors: list[dict] = []
    skipped = len(paths) - len(pending)
    total = len(pending)

    # Progress counts only the files that still need decoding, so a run over a
    # mostly-unchanged library does not jump to 99% and then crawl.
    last_checkpoint = time.monotonic()
    for index, path in enumerate(pending, start=1):
        try:
            songs.append(analyze(path, args.max_seconds))
        except Exception as error:  # noqa: BLE001 - one bad file must not stop the run
            errors.append({"filePath": os.path.abspath(path), "error": str(error)[:300]})
        now = time.monotonic()
        if index % CHECKPOINT_EVERY == 0 or now - last_checkpoint >= CHECKPOINT_SECONDS:
            write_output(args.output, songs, errors)
            last_checkpoint = now
        progress = {"processed": index, "total": total, "file": os.path.basename(path)}
        print(f"{PROGRESS_PREFIX}{json.dumps(progress)}", file=sys.stderr, flush=True)

    write_output(args.output, songs, errors)
    print(
        f"Analyzed {len(songs)} track{'s' if len(songs) != 1 else ''}"
        f" ({skipped} already analysed, {len(errors)} failed).",
        file=sys.stderr,
        flush=True,
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
