#!/usr/bin/env python3
"""
Variant B: Generate Demin test line using Microsoft Edge-TTS (ru-RU-DmitryNeural)
and apply radio_fx.py.
Outputs:
  - VoiceTests/02_edgetts_raw.wav
  - VoiceTests/02_edgetts_radio.wav
"""

import asyncio
import os
import subprocess
import sys
import numpy as np
import soundfile as sf
import edge_tts

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, SCRIPT_DIR)
import radio_fx

TEST_TEXT = (
    "О, живой голос. Сержант Дёмин, центральный узел. "
    "А ты, стало быть, ефрейтор Ларин. Матвей, так? "
    "Запомни, Матвей: в эфире ты — Маяк, и больше никто."
)
VOICE = "ru-RU-DmitryNeural"


async def synth_mp3(text: str, voice: str, out_mp3: str):
    communicate = edge_tts.Communicate(text=text, voice=voice)
    await communicate.save(out_mp3)


def mp3_to_wav(mp3_path: str, wav_path: str):
    # Try soundfile first (libsndfile >= 1.1 supports MP3)
    try:
        data, sr = sf.read(mp3_path, dtype="float32")
        if data.ndim > 1:
            data = data.mean(axis=1)
        radio_fx.save_wav_pcm16(wav_path, sr, data)
        return sr, len(data) / sr
    except Exception as e1:
        print(f"[edge-tts] soundfile mp3 read failed ({e1}), trying librosa...")
    try:
        import librosa
        data, sr = librosa.load(mp3_path, sr=None, mono=True)
        radio_fx.save_wav_pcm16(wav_path, sr, data.astype(np.float32))
        return sr, len(data) / sr
    except Exception as e2:
        print(f"[edge-tts] librosa failed ({e2}), trying ffmpeg...")
    ffmpeg_candidates = [
        "ffmpeg",
        r"C:\Program Files\Red Giant\PluralEyes 4\ffmpeg.exe",
    ]
    for ff in ffmpeg_candidates:
        if ff == "ffmpeg" or os.path.exists(ff):
            subprocess.run([ff, "-y", "-i", mp3_path, "-ac", "1", "-ar", "24000", wav_path], check=True)
            sr, data = radio_fx.load_wav_float(wav_path)
            return sr, len(data) / sr
    raise RuntimeError("Could not decode MP3 to WAV.")


def main():
    tmp_mp3 = os.path.join(SCRIPT_DIR, "_tmp_edgetts.mp3")
    raw_wav = os.path.join(SCRIPT_DIR, "02_edgetts_raw.wav")
    radio_wav = os.path.join(SCRIPT_DIR, "02_edgetts_radio.wav")

    print(f"[edge-tts] Synthesizing with {VOICE}...")
    asyncio.run(synth_mp3(TEST_TEXT, VOICE, tmp_mp3))
    sr, dur = mp3_to_wav(tmp_mp3, raw_wav)
    if os.path.exists(tmp_mp3):
        os.remove(tmp_mp3)
    print(f"[edge-tts] Saved {raw_wav} ({sr} Hz, {dur:.2f}s)")

    radio_fx.process_file(raw_wav, radio_wav)
    print(f"[edge-tts] Saved {radio_wav}")


if __name__ == "__main__":
    main()
