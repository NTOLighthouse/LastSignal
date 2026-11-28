#!/usr/bin/env python3
r"""
One-click Voice Conversion (Speech-to-Speech) -> Sergeant Demin timbre + Radio FX.
Uses locally installed Fun-CosyVoice3-0.5B (zero-shot Voice Conversion, CUDA).

Usage:
  1. Put your microphone recording (WAV/MP3/FLAC) anywhere, e.g. my_line.wav
  2. Run with ComfyUI Python:
     C:\Users\MakWork\Documents\ComfyUI\.venv\Scripts\python.exe convert_my_voice.py my_line.wav
  3. Outputs:
     - my_line_demin_raw.wav
     - my_line_demin_radio.wav

Optional arguments:
  python convert_my_voice.py <input_audio> [output_raw.wav] [output_radio.wav] [--ref ref_demin.wav]
"""

import argparse
import os
import sys
from pathlib import Path

# PyYAML 6.0+ compatibility patch required before hyperpyyaml import
import yaml
for _loader in (yaml.Loader, yaml.FullLoader, yaml.SafeLoader):
    if not hasattr(_loader, "max_depth"):
        _loader.max_depth = 100

import numpy as np
import soundfile as sf
import torch
import torchaudio

# torchaudio 2.10+ routes load() through torchcodec; shim with soundfile so WAV/FLAC/MP3 load cleanly
def _sf_torchaudio_load(uri, *args, **kwargs):
    data, sr = sf.read(uri, dtype="float32", always_2d=True)
    return torch.from_numpy(data.T.copy()), int(sr)

torchaudio.load = _sf_torchaudio_load

SCRIPT_DIR = Path(__file__).resolve().parent
sys.path.insert(0, str(SCRIPT_DIR))
import radio_fx

COSY_IMPL_DIR = Path(
    r"C:\Users\MakWork\Documents\ComfyUI\custom_nodes\TTS-Audio-Suite\engines\cosyvoice\impl"
)
MATCHA_DIR = COSY_IMPL_DIR / "third_party" / "Matcha-TTS"
COSY_MODEL_DIR = Path(
    r"C:\Users\MakWork\Documents\ComfyUI\models\TTS\CosyVoice\Fun-CosyVoice3-0.5B"
)
DEFAULT_REF = SCRIPT_DIR / "ref_demin.wav"


def load_cosyvoice3():
    if str(COSY_IMPL_DIR) not in sys.path:
        sys.path.insert(0, str(COSY_IMPL_DIR))
    if str(MATCHA_DIR) not in sys.path:
        sys.path.insert(0, str(MATCHA_DIR))
    from cosyvoice.cli.cosyvoice import CosyVoice3

    llm_file = "llm.rl.pt" if (COSY_MODEL_DIR / "llm.rl.pt").exists() else "llm.pt"
    use_fp16 = torch.cuda.is_available()
    print(f"[VC] Loading Fun-CosyVoice3-0.5B ({llm_file}, fp16={use_fp16})...")
    return CosyVoice3(
        model_dir=str(COSY_MODEL_DIR),
        load_trt=False,
        load_vllm=False,
        fp16=use_fp16,
        llm_filename=llm_file,
    )


def convert_voice(source_path: str, ref_path: str, out_raw: str, out_radio: str, speed: float = 1.0):
    if not os.path.exists(source_path):
        raise FileNotFoundError(f"Source audio not found: {source_path}")
    if not os.path.exists(ref_path):
        raise FileNotFoundError(f"Reference audio not found: {ref_path}")

    model = load_cosyvoice3()
    print(f"[VC] Converting '{source_path}' -> timbre of '{ref_path}'...")
    chunks = []
    for output in model.inference_vc(
        source_wav=source_path,
        prompt_wav=ref_path,
        stream=False,
        speed=speed,
    ):
        chunks.append(output["tts_speech"].detach().cpu())

    if not chunks:
        raise RuntimeError("CosyVoice3 inference_vc returned no audio chunks.")

    wav = torch.cat(chunks, dim=-1).squeeze().float().numpy()
    sr = int(getattr(model, "sample_rate", 24000))
    radio_fx.save_wav_pcm16(out_raw, sr, wav)
    print(f"[VC] Saved raw converted audio: {out_raw} ({sr} Hz, {len(wav)/sr:.2f}s)")

    radio_fx.process_file(out_raw, out_radio)
    print(f"[VC] Saved radio FX audio: {out_radio}")


def main():
    parser = argparse.ArgumentParser(description="Convert any voice recording into Sergeant Demin + Radio FX.")
    parser.add_argument("input_audio", help="Path to your voice recording (WAV/MP3/FLAC)")
    parser.add_argument("output_raw", nargs="?", default=None, help="Optional output path for raw WAV")
    parser.add_argument("output_radio", nargs="?", default=None, help="Optional output path for radio WAV")
    parser.add_argument("--ref", default=str(DEFAULT_REF), help="Reference voice WAV (default: ref_demin.wav)")
    parser.add_argument("--speed", type=float, default=1.0, help="Speed multiplier (default: 1.0)")
    args = parser.parse_args()

    inp = os.path.abspath(args.input_audio)
    base, _ = os.path.splitext(inp)
    out_raw = args.output_raw or f"{base}_demin_raw.wav"
    out_radio = args.output_radio or f"{base}_demin_radio.wav"

    convert_voice(inp, args.ref, out_raw, out_radio, speed=args.speed)


if __name__ == "__main__":
    main()
