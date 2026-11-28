# Ночной тест пайплайнов озвучки Дёмина («Берёза») — Отчёт

**Дата:** 28.11.2026  
**Рабочая папка:** `C:\Users\MakWork\Documents\NTO\NTO-Game\LastSignal\VoiceTests` *(проект Unity не изменялся)*  
**Окружение:** NVIDIA GeForce RTX 3080 Ti (12 GB VRAM), Python 3.12.9 (`C:\Users\MakWork\Documents\ComfyUI\.venv\Scripts\python.exe`), PyTorch 2.10.0+cu130 (CUDA: OK), SciPy/NumPy/SoundFile: OK.

**Тестовая реплика Дёмина:**
> «О, живой голос. Сержант Дёмин, центральный узел. А ты, стало быть, ефрейтор Ларин. Матвей, так? Запомни, Матвей: в эфире ты — Маяк, и больше никто.»

---

## 1. Созданные аудиофайлы (`_raw` и `_radio`)

| Назначение | Файл (`_raw` / исходник) | Файл (`_radio`, после `radio_fx.py`) | Параметры |
| :--- | :--- | :--- | :--- |
| **Референс Дёмина (без АП, VoiceDesign)** | `VoiceTests\ref_demin.wav` *(также скопирован в `ComfyUI\input\ref_demin.wav`)* | — | 24 kHz, 8.14 с, моно |
| **Вариант A — Qwen3-TTS (VoiceDesign + Base 1.7B)** | `VoiceTests\01_qwen3_raw.wav` | `VoiceTests\01_qwen3_radio.wav` | 24 kHz, 10.20 с, моно |
| **Вариант B — Edge-TTS (`ru-RU-DmitryNeural`)** | ❌ Не создан *(см. раздел 2)* | ❌ Не создан | — |
| **Вариант C — Voice Conversion (CosyVoice 3.0 VC)** | `VoiceTests\03_vc_demin_raw.wav` | `VoiceTests\03_vc_demin_radio.wav` | 24 kHz, 17.68 с, моно |
| **Временный исходник для теста VC (Windows SAPI5)** | `VoiceTests\_src_sapi_ru.wav` | — | 22.05 kHz, 17.64 с, моно |

### Полные пути:
- `C:\Users\MakWork\Documents\NTO\NTO-Game\LastSignal\VoiceTests\ref_demin.wav`
- `C:\Users\MakWork\Documents\NTO\NTO-Game\LastSignal\VoiceTests\01_qwen3_raw.wav`
- `C:\Users\MakWork\Documents\NTO\NTO-Game\LastSignal\VoiceTests\01_qwen3_radio.wav`
- `C:\Users\MakWork\Documents\NTO\NTO-Game\LastSignal\VoiceTests\03_vc_demin_raw.wav`
- `C:\Users\MakWork\Documents\NTO\NTO-Game\LastSignal\VoiceTests\03_vc_demin_radio.wav`

### Скрипт радиофильтра (`VoiceTests\radio_fx.py`):
Реализован на `scipy` + `numpy` (без зависимости от системного `ffmpeg`): полосовой фильтр Баттерворта 350–2500 Гц, мягкая динамическая компрессия, мягкий перегруз `tanh`, полосовой радиошум + фоновый гул узла 50/100 Гц, нормализация до -1.5 dBFS.

---

## 2. Статус моделей и ошибки

### Успешно установлено / запущено:
1. **Qwen3-TTS-12Hz-1.7B-VoiceDesign** *(уже стояла в `C:\Users\MakWork\Documents\ComfyUI\models\TTS\Qwen3-TTS\Qwen3-TTS-12Hz-1.7B-VoiceDesign`)* — успешно сгенерирован чистый референс Дёмина `ref_demin.wav` (8.14 с, тёплый спокойный живой баритон без дикторского пафоса).
2. **Qwen3-TTS-12Hz-1.7B-Base** — скачана с HuggingFace (`Qwen/Qwen3-TTS-12Hz-1.7B-Base`) и установлена рядом с VoiceDesign в `C:\Users\MakWork\Documents\ComfyUI\models\TTS\Qwen3-TTS\Qwen3-TTS-12Hz-1.7B-Base`. Успешно клонировала `ref_demin.wav` и озвучила тестовую реплику (`01_qwen3_raw.wav` / `01_qwen3_radio.wav`).
3. **Fun-CosyVoice3-0.5B (RL)** *(уже стояла в `C:\Users\MakWork\Documents\ComfyUI\models\TTS\CosyVoice\Fun-CosyVoice3-0.5B`)* — использована как локальный GPU-конвертер голоса (zero-shot Voice Conversion, RTF ~0.085x на RTX 3080 Ti). Созданы `03_vc_demin_raw.wav`, `03_vc_demin_radio.wav` и скрипт `convert_my_voice.py`.

### Ошибки (соблюдено правило макс. 2 попыток фикса):
1. **Edge-TTS (`ru-RU-DmitryNeural`)**: пакет `edge-tts 7.3.1` установлен в `.venv`, список голосов (`ru-RU-DmitryNeural`, `ru-RU-SvetlanaNeural`) получается, но при синтезе WebSocket Microsoft Bing стабильно возвращает `edge_tts.exceptions.NoAudioReceived` (проверены 2 попытки фикса: убраны модификаторы `rate`/`pitch`, заменено тире `—` на `-` — ошибка сохранилась, вероятно региональное/DRM-ограничение на WebSocket Bing TTS). Для теста Voice Conversion (Вариант C) в качестве исходника использован локальный Windows SAPI5 (`_src_sapi_ru.wav`).
2. **Seed-VC**: `git` отсутствует в `PATH`, а скачивание архива с GitHub (`49 MB`) оборвалось по таймауту (скорость ~55 КБ/с). Чтобы не тратить время, для Варианта C сразу задействован уже установленный локально **Fun-CosyVoice3-0.5B** (`inference_vc`), который поддерживает zero-shot Voice Conversion без доп. скачиваний.

---

## 3. ComfyUI: воркфлоу и настройка ComfyUI MCP

- **Папка ComfyUI:** `C:\Users\MakWork\Documents\ComfyUI` *(экземпляр ComfyUI в момент теста не был запущен на порту `8188`, поэтому генерация через API не выполнялась; JSON-воркфлоу проверены на валидность).*
- **Установленные custom nodes (проверены по `.py`):**
  - `TTS-Audio-Suite` v5.11.3: `F5TTSEngineNode`, `CosyVoiceEngineNode`, `CharacterVoicesNode`, `UnifiedTTSTextNode`
  - `ComfyUI-QwenTTS`: `Qwen3TTSVoiceDesignBasic`, `Qwen3TTSVoiceCloneBasic` и др.
- **Локальные модели для воркфлоу:**
  - `local:F5TTS_v1_Base_Russian` (`C:\Users\MakWork\Documents\ComfyUI\models\TTS\F5-TTS\F5TTS_v1_Base_Russian`)
  - `local:Fun-CosyVoice3-0.5B-RL` (`C:\Users\MakWork\Documents\ComfyUI\models\TTS\CosyVoice\Fun-CosyVoice3-0.5B`)
- **Готовые файлы воркфлоу (импорт в ComfyUI через Load / drag-and-drop):**
  - `C:\Users\MakWork\Documents\NTO\NTO-Game\LastSignal\VoiceTests\workflow_F5_TTS.json`
  - `C:\Users\MakWork\Documents\NTO\NTO-Game\LastSignal\VoiceTests\workflow_CosyVoice3.json`
  *(Референс `ref_demin.wav` уже скопирован в `C:\Users\MakWork\Documents\ComfyUI\input\ref_demin.wav`.)*
- **ComfyUI MCP:**
  - Установлен сервер `comfy-mcp-server` v0.1.11 (`C:\Users\MakWork\.local\bin\comfy-mcp-server.exe`) через `uv tool install`.
  - Конфигурация аккуратно добавлена в `C:\Users\MakWork\.gemini\config\mcp_config.json` под ключом `"comfyui"` (`COMFY_URL=http://127.0.0.1:8188`). Существующие серверы (`unity`, `blender`, `blender-lab`) не затронуты, JSON провалидирован.
  - **Для активации ComfyUI MCP требуется перезапуск IDE Antigravity** (и запущенный локальный ComfyUI на порту `8188`).

---

## 4. Как прогнать свой голос с микрофона через `convert_my_voice.py` (3 шага)

1. Запиши реплику с микрофона в любой `.wav` / `.mp3` / `.flac` файл (например, `my_line.wav` в папке `VoiceTests`).
2. Запусти в терминале (PowerShell):
   ```powershell
   C:\Users\MakWork\Documents\ComfyUI\.venv\Scripts\python.exe C:\Users\MakWork\Documents\NTO\NTO-Game\LastSignal\VoiceTests\convert_my_voice.py my_line.wav
   ```
3. Рядом с исходником появятся готовые `my_line_demin_raw.wav` (чистый голос Дёмина) и `my_line_demin_radio.wav` (с радиофильтром).
