#!/usr/bin/env python3
"""
Radio FX processor for LastSignal voice lines (Demin / Bereza radio comms).
Applies:
  1. Bandpass filter (350 - 2500 Hz, 4th-order Butterworth zero-phase)
  2. Light dynamic range compression (envelope follower)
  3. Soft tanh overdrive / saturation
  4. Subtle background radio static + 50/100 Hz central node hum
  5. Peak normalization to -1.5 dBFS

Usage:
  python radio_fx.py input.wav [output_radio.wav]
"""

import os
import sys
import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, sosfiltfilt


def load_wav_float(path: str):
    """Load WAV file as mono float32 in [-1.0, 1.0]."""
    try:
        import soundfile as sf
        data, sr = sf.read(path, dtype="float32", always_2d=False)
        if data.ndim > 1:
            data = data.mean(axis=1)
        return sr, data.astype(np.float32)
    except Exception:
        sr, data = wavfile.read(path)
        if data.ndim > 1:
            data = data.mean(axis=1)
        if np.issubdtype(data.dtype, np.integer):
            max_val = float(np.iinfo(data.dtype).max)
            data = data.astype(np.float32) / max_val
        else:
            data = data.astype(np.float32)
        return sr, data


def save_wav_pcm16(path: str, sr: int, data: np.ndarray):
    """Save mono float32 array as 16-bit PCM WAV."""
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    clipped = np.clip(data, -1.0, 1.0)
    pcm16 = (clipped * 32767.0).astype(np.int16)
    wavfile.write(path, sr, pcm16)


def apply_radio_fx(
    audio: np.ndarray,
    sr: int,
    lowcut: float = 350.0,
    highcut: float = 2500.0,
    drive: float = 2.4,
    noise_level: float = 0.012,
    hum_level: float = 0.006,
    seed: int = 42,
) -> np.ndarray:
    """Process clean speech audio through a vintage Soviet/military radio comms chain."""
    if len(audio) == 0:
        return audio

    # Remove DC offset and normalize input to -3 dB peak
    x = audio.astype(np.float64) - np.mean(audio)
    peak = np.max(np.abs(x))
    if peak > 1e-6:
        x = x / peak * 0.707

    # 1. Bandpass filter (350 - 2500 Hz)
    nyq = 0.5 * sr
    low = max(20.0, lowcut) / nyq
    high = min(nyq * 0.95, highcut) / nyq
    sos_bp = butter(4, [low, high], btype="band", output="sos")
    x = sosfiltfilt(sos_bp, x)

    # 2. Light dynamic compression (RMS/envelope based)
    # Fast attack (~5 ms), medium release (~80 ms)
    attack_coeff = np.exp(-1.0 / (0.005 * sr))
    release_coeff = np.exp(-1.0 / (0.080 * sr))
    env = np.zeros_like(x)
    abs_x = np.abs(x)
    cur = 0.0
    # Downsampled block-wise envelope for speed in pure Python/NumPy
    hop = max(1, int(sr * 0.002))  # 2 ms blocks
    n_blocks = (len(x) + hop - 1) // hop
    block_env = np.empty(n_blocks, dtype=np.float64)
    a_b = attack_coeff ** hop
    r_b = release_coeff ** hop
    for i in range(n_blocks):
        seg = abs_x[i * hop : (i + 1) * hop]
        val = float(np.sqrt(np.mean(seg * seg))) if len(seg) else 0.0
        if val > cur:
            cur = a_b * cur + (1.0 - a_b) * val
        else:
            cur = r_b * cur + (1.0 - r_b) * val
        block_env[i] = cur
    env = np.interp(
        np.arange(len(x)),
        np.arange(n_blocks) * hop,
        block_env,
    )
    threshold = 0.12
    ratio = 3.5
    gain = np.ones_like(env)
    above = env > threshold
    gain[above] = (threshold + (env[above] - threshold) / ratio) / (env[above] + 1e-9)
    x = x * gain * 1.45  # makeup gain

    # 3. Soft tanh overdrive / saturation
    x = np.tanh(x * drive) / np.tanh(drive)

    # Re-apply gentle bandpass to tame harsh harmonics from saturation
    sos_bp2 = butter(2, [low, high], btype="band", output="sos")
    x = sosfiltfilt(sos_bp2, x)

    # 4. Subtle background radio static (band-limited white noise) + 50/100 Hz node hum
    rng = np.random.default_rng(seed)
    noise = rng.standard_normal(len(x))
    sos_noise = butter(2, [300.0 / nyq, min(nyq * 0.95, 3200.0) / nyq], btype="band", output="sos")
    noise = sosfiltfilt(sos_noise, noise)
    noise_rms = np.sqrt(np.mean(noise ** 2)) + 1e-9
    noise = (noise / noise_rms) * noise_level

    t = np.arange(len(x), dtype=np.float64) / sr
    hum = (0.7 * np.sin(2.0 * np.pi * 50.0 * t) + 0.3 * np.sin(2.0 * np.pi * 100.0 * t)) * hum_level

    out = x + noise + hum

    # 5. Final soft limiter and normalization to -1.5 dBFS (~0.84)
    out = np.tanh(out * 1.15)
    out_peak = np.max(np.abs(out))
    if out_peak > 1e-6:
        out = out / out_peak * 0.84

    return out.astype(np.float32)


def process_file(input_path: str, output_path: str | None = None) -> str:
    if output_path is None:
        base, _ = os.path.splitext(input_path)
        if base.endswith("_raw"):
            output_path = base[:-4] + "_radio.wav"
        else:
            output_path = base + "_radio.wav"
    sr, audio = load_wav_float(input_path)
    processed = apply_radio_fx(audio, sr)
    save_wav_pcm16(output_path, sr, processed)
    return output_path


if __name__ == "__main__":
    if len(sys.argv) < 2:
        print("Usage: python radio_fx.py <input.wav> [output_radio.wav]")
        sys.exit(1)
    inp = sys.argv[1]
    outp = sys.argv[2] if len(sys.argv) > 2 else None
    result = process_file(inp, outp)
    print(f"Saved radio FX audio: {result}")
