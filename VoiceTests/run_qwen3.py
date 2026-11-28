#!/usr/bin/env python3
"""
Stage 1 + Variant A:
  1. Generate clean reference voice for Demin (VoiceTests/ref_demin.wav, ~6-10s)
     using local Qwen3-TTS-12Hz-1.7B-VoiceDesign.
  2. Download Qwen3-TTS-12Hz-1.7B-Base next to VoiceDesign if not already present.
  3. Generate Demin test line using Qwen3-TTS-12Hz-1.7B-Base cloning ref_demin.wav
     -> VoiceTests/01_qwen3_raw.wav & VoiceTests/01_qwen3_radio.wav.
"""

import gc
import importlib.util
import os
import sys
import types
from pathlib import Path

import numpy as np
import torch

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, SCRIPT_DIR)
import radio_fx

COMFY_QWEN_DIR = Path(r"C:\Users\MakWork\Documents\ComfyUI\custom_nodes\ComfyUI-QwenTTS")
QWEN_MODELS_ROOT = Path(r"C:\Users\MakWork\Documents\ComfyUI\models\TTS\Qwen3-TTS")
VOICE_DESIGN_DIR = QWEN_MODELS_ROOT / "Qwen3-TTS-12Hz-1.7B-VoiceDesign"
BASE_MODEL_DIR = QWEN_MODELS_ROOT / "Qwen3-TTS-12Hz-1.7B-Base"
BASE_REPO_ID = "Qwen/Qwen3-TTS-12Hz-1.7B-Base"

REF_TEXT = (
    "Связь проверил, канал держится ровно. На узле тихо, смена идёт по графику, "
    "так что не дёргайся лишний раз — работаем спокойно."
)
VOICE_INSTRUCT = (
    "A 35-year-old Russian man with a warm, calm, slightly ironic and lively conversational baritone voice. "
    "Natural relaxed pacing, grounded everyday speech, no announcer pathos or theatricality."
)
TEST_TEXT = (
    "О, живой голос. Сержант Дёмин, центральный узел. "
    "А ты, стало быть, ефрейтор Ларин. Матвей, так? "
    "Запомни, Матвей: в эфире ты — Маяк, и больше никто."
)


def load_qwen3_tts_class():
    """Bootstrap bundled qwen_tts from ComfyUI-QwenTTS with transformers 5.x RoPE shim."""
    try:
        from transformers.modeling_rope_utils import ROPE_INIT_FUNCTIONS
        if "default" not in ROPE_INIT_FUNCTIONS:
            def _default_rope(config=None, device=None, seq_len=None, **rope_kwargs):
                base = getattr(config, "rope_theta", 10000.0)
                partial_rotary_factor = getattr(config, "partial_rotary_factor", 1.0)
                head_dim = getattr(config, "head_dim", None) or config.hidden_size // config.num_attention_heads
                dim = int(head_dim * partial_rotary_factor)
                inv_freq = 1.0 / (
                    base ** (torch.arange(0, dim, 2, dtype=torch.int64).to(device=device, dtype=torch.float) / dim)
                )
                return inv_freq, 1.0
            ROPE_INIT_FUNCTIONS["default"] = _default_rope
    except Exception as e:
        print(f"[Qwen3] RoPE shim warning: {e}")

    qwen_pkg_dir = COMFY_QWEN_DIR / "qwen_tts"
    if str(COMFY_QWEN_DIR) not in sys.path:
        sys.path.insert(0, str(COMFY_QWEN_DIR))
    if str(qwen_pkg_dir) not in sys.path:
        sys.path.insert(0, str(qwen_pkg_dir))

    if "qwen_tts" not in sys.modules:
        mod = types.ModuleType("qwen_tts")
        mod.__path__ = [str(qwen_pkg_dir)]
        sys.modules["qwen_tts"] = mod

    core_dir = qwen_pkg_dir / "core"
    if core_dir.exists() and "qwen_tts.core" not in sys.modules:
        core_mod = types.ModuleType("qwen_tts.core")
        core_mod.__path__ = [str(core_dir)]
        sys.modules["qwen_tts.core"] = core_mod

        tok_dir = core_dir / "tokenizer_12hz"
        tok_pkg = types.ModuleType("qwen_tts.core.tokenizer_12hz")
        tok_pkg.__path__ = [str(tok_dir)]
        sys.modules["qwen_tts.core.tokenizer_12hz"] = tok_pkg

        for fname, attr in [
            ("configuration_qwen3_tts_tokenizer_v2.py", "Qwen3TTSTokenizerV2Config"),
            ("modeling_qwen3_tts_tokenizer_v2.py", "Qwen3TTSTokenizerV2Model"),
        ]:
            fpath = tok_dir / fname
            spec = importlib.util.spec_from_file_location(f"qwen_tts.core.tokenizer_12hz.{fpath.stem}", str(fpath))
            m = importlib.util.module_from_spec(spec)
            sys.modules[spec.name] = m
            spec.loader.exec_module(m)
            setattr(core_mod, attr, getattr(m, attr))

        from transformers import PretrainedConfig, PreTrainedModel

        class Qwen3TTSTokenizerV1Config(PretrainedConfig):
            model_type = "qwen3_tts_tokenizer_25hz"

        class Qwen3TTSTokenizerV1Model(PreTrainedModel):
            config_class = Qwen3TTSTokenizerV1Config
            def __init__(self, config):
                super().__init__(config)
            def forward(self, *args, **kwargs):
                raise RuntimeError("Tokenizer 25Hz is not supported.")

        core_mod.Qwen3TTSTokenizerV1Config = Qwen3TTSTokenizerV1Config
        core_mod.Qwen3TTSTokenizerV1Model = Qwen3TTSTokenizerV1Model

    model_py = qwen_pkg_dir / "inference" / "qwen3_tts_model.py"
    spec = importlib.util.spec_from_file_location("qwen_tts.inference.qwen3_tts_model", str(model_py))
    mod = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = mod
    spec.loader.exec_module(mod)
    return mod.Qwen3TTSModel


def set_seed(seed: int = 42):
    torch.manual_seed(seed)
    if torch.cuda.is_available():
        torch.cuda.manual_seed_all(seed)
    np.random.seed(seed)


def free_gpu():
    gc.collect()
    if torch.cuda.is_available():
        torch.cuda.empty_cache()


def main():
    Qwen3TTSModel = load_qwen3_tts_class()
    device = "cuda:0" if torch.cuda.is_available() else "cpu"
    dtype = torch.bfloat16 if device.startswith("cuda") else torch.float32

    ref_path = os.path.join(SCRIPT_DIR, "ref_demin.wav")
    raw_path = os.path.join(SCRIPT_DIR, "01_qwen3_raw.wav")
    radio_path = os.path.join(SCRIPT_DIR, "01_qwen3_radio.wav")

    # --- STEP 1: Generate ref_demin.wav using VoiceDesign ---
    if not os.path.exists(ref_path):
        print(f"[Qwen3] Loading VoiceDesign from {VOICE_DESIGN_DIR}...")
        vd_model = Qwen3TTSModel.from_pretrained(
            str(VOICE_DESIGN_DIR),
            device_map=device,
            dtype=dtype,
            attn_implementation="sdpa",
        )
        set_seed(1337)
        with torch.autocast(device_type="cuda", dtype=dtype) if device.startswith("cuda") else torch.no_grad():
            wavs, sr = vd_model.generate_voice_design(
                text=REF_TEXT,
                language="russian",
                instruct=VOICE_INSTRUCT,
                max_new_tokens=2048,
                do_sample=True,
                top_p=0.9,
                top_k=50,
                temperature=0.8,
                repetition_penalty=1.05,
            )
        ref_wav = np.asarray(wavs[0], dtype=np.float32).squeeze()
        radio_fx.save_wav_pcm16(ref_path, int(sr), ref_wav)
        print(f"[Qwen3] Saved reference voice: {ref_path} ({sr} Hz, {len(ref_wav)/sr:.2f}s)")
        del vd_model
        free_gpu()
    else:
        print(f"[Qwen3] Using existing reference voice: {ref_path}")

    # --- STEP 2: Download Qwen3-TTS-12Hz-1.7B-Base if not present ---
    if not (BASE_MODEL_DIR.exists() and (BASE_MODEL_DIR / "model.safetensors").exists()):
        print(f"[Qwen3] Downloading {BASE_REPO_ID} to {BASE_MODEL_DIR}...")
        from huggingface_hub import snapshot_download
        BASE_MODEL_DIR.mkdir(parents=True, exist_ok=True)
        snapshot_download(repo_id=BASE_REPO_ID, local_dir=str(BASE_MODEL_DIR))
        print(f"[Qwen3] Downloaded {BASE_REPO_ID} successfully.")
    else:
        print(f"[Qwen3] Found local Base model: {BASE_MODEL_DIR}")

    # --- STEP 3: Generate test line via Qwen3-TTS-12Hz-1.7B-Base voice clone ---
    print(f"[Qwen3] Loading Base model from {BASE_MODEL_DIR}...")
    base_model = Qwen3TTSModel.from_pretrained(
        str(BASE_MODEL_DIR),
        device_map=device,
        dtype=dtype,
        attn_implementation="sdpa",
    )
    ref_sr, ref_wav = radio_fx.load_wav_float(ref_path)
    set_seed(42)
    with torch.autocast(device_type="cuda", dtype=dtype) if device.startswith("cuda") else torch.no_grad():
        wavs, sr = base_model.generate_voice_clone(
            text=TEST_TEXT,
            language="russian",
            ref_audio=(ref_wav, ref_sr),
            ref_text=REF_TEXT,
            x_vector_only_mode=False,
            max_new_tokens=2048,
            do_sample=True,
            top_p=0.9,
            top_k=50,
            temperature=0.8,
            repetition_penalty=1.05,
        )
    out_wav = np.asarray(wavs[0], dtype=np.float32).squeeze()
    radio_fx.save_wav_pcm16(raw_path, int(sr), out_wav)
    print(f"[Qwen3] Saved {raw_path} ({sr} Hz, {len(out_wav)/sr:.2f}s)")

    radio_fx.process_file(raw_path, radio_path)
    print(f"[Qwen3] Saved {radio_path}")

    del base_model
    free_gpu()


if __name__ == "__main__":
    main()
