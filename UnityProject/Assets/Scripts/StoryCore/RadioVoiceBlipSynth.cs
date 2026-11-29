using System;
using System.Collections.Generic;
using UnityEngine;

namespace LastSignal.StoryCore
{
    /// <summary>
    /// Процедурный синтезатор коротких слоговых радио-бипов в стиле полевой рации (НЕ 8-бит).
    /// Играет СТРОГО ТОЛЬКО когда у текущей реплики нет озвучки (voiceClip == null).
    /// Генерирует сэмплы через AudioClip.Create (44100 Гц, 40–52 мс) со смесью синуса, мягкого Tanh,
    /// радио-шума (~12%) и полосового радиофильтра (HighPass ~380 Гц, LowPass ~2300 Гц).
    /// </summary>
    public sealed class RadioVoiceBlipSynth : MonoBehaviour
    {
        public enum VoiceProfileId
        {
            Default,
            Demin,
            Kobra,
            FakeKobra,
            Grom,
            Yozh,
            ShiloWhisper,
            ShiloLoudFlat,
            RomashkaSoroka,
            Zima,
            Larin,
            Velsky,
            Rudoi,
            Topol,
            Skvorets
        }

        private readonly struct BlipProfile
        {
            public readonly float BaseFreqHz;
            public readonly float DurationSec;
            public readonly float Drive;
            public readonly float NoiseMix;
            public readonly float PitchJitter;
            public readonly float Volume;
            public readonly float Harmonic2;
            public readonly float HighPassHz;
            public readonly float LowPassHz;

            public BlipProfile(
                float baseFreqHz,
                float durationSec,
                float drive,
                float noiseMix,
                float pitchJitter,
                float volume,
                float harmonic2 = 0.22f,
                float highPassHz = 380f,
                float lowPassHz = 2300f)
            {
                BaseFreqHz = baseFreqHz;
                DurationSec = durationSec;
                Drive = drive;
                NoiseMix = noiseMix;
                PitchJitter = pitchJitter;
                Volume = volume;
                Harmonic2 = harmonic2;
                HighPassHz = highPassHz;
                LowPassHz = lowPassHz;
            }
        }

        private const int SampleRate = 44100;
        private const int VariantsPerProfile = 4;

        [Header("Настройки радио-бипов")]
        [SerializeField, Range(0f, 1f)] private float masterVolume = 0.34f;
        [SerializeField, Min(0.02f)] private float minIntervalSeconds = 0.048f;

        private static readonly Dictionary<VoiceProfileId, BlipProfile> Profiles = new Dictionary<VoiceProfileId, BlipProfile>
        {
            // Дёмин — тёплый ~185 Гц
            { VoiceProfileId.Demin,          new BlipProfile(185f, 0.048f, 1.55f, 0.11f, 0.055f, 0.92f, harmonic2: 0.30f) },
            // Кобра — низкий сухой ~122 Гц
            { VoiceProfileId.Kobra,          new BlipProfile(122f, 0.043f, 1.85f, 0.12f, 0.040f, 0.95f, harmonic2: 0.24f) },
            // Лже-Кобра (3.4) — чуть выше и стерильно ровнее (~134 Гц)
            { VoiceProfileId.FakeKobra,      new BlipProfile(134f, 0.044f, 1.45f, 0.08f, 0.008f, 0.94f, harmonic2: 0.16f) },
            // Гром / Жаров — хриплый ~148 Гц
            { VoiceProfileId.Grom,           new BlipProfile(148f, 0.050f, 2.35f, 0.18f, 0.065f, 0.96f, harmonic2: 0.34f) },
            // Ёж / Костров — ~225 Гц
            { VoiceProfileId.Yozh,           new BlipProfile(225f, 0.044f, 1.50f, 0.12f, 0.070f, 0.90f, harmonic2: 0.22f) },
            // Шило (обычный) — тихий шумовой шёпот
            { VoiceProfileId.ShiloWhisper,   new BlipProfile(175f, 0.046f, 1.25f, 0.68f, 0.045f, 0.52f, harmonic2: 0.08f, highPassHz: 520f, lowPassHz: 2450f) },
            // Шило (3.3 под контролем) — громкий ровный тон вместо шёпота
            { VoiceProfileId.ShiloLoudFlat,  new BlipProfile(192f, 0.047f, 1.60f, 0.09f, 0.010f, 0.95f, harmonic2: 0.18f) },
            // Ромашка / Сорока — ~280 Гц
            { VoiceProfileId.RomashkaSoroka, new BlipProfile(280f, 0.045f, 1.35f, 0.11f, 0.060f, 0.86f, harmonic2: 0.20f) },
            // Зима — стерильно ровный ~158 Гц
            { VoiceProfileId.Zima,           new BlipProfile(158f, 0.045f, 1.30f, 0.06f, 0.004f, 0.90f, harmonic2: 0.12f) },
            // Ларин — мягкий ~165 Гц
            { VoiceProfileId.Larin,          new BlipProfile(165f, 0.046f, 1.35f, 0.10f, 0.045f, 0.85f, harmonic2: 0.24f) },
            // Прочие эпизодические абоненты
            { VoiceProfileId.Velsky,         new BlipProfile(152f, 0.045f, 1.50f, 0.10f, 0.025f, 0.90f, harmonic2: 0.18f) },
            { VoiceProfileId.Rudoi,          new BlipProfile(138f, 0.048f, 1.95f, 0.15f, 0.055f, 0.92f, harmonic2: 0.28f) },
            { VoiceProfileId.Topol,          new BlipProfile(176f, 0.049f, 1.75f, 0.14f, 0.055f, 0.90f, harmonic2: 0.26f) },
            { VoiceProfileId.Skvorets,       new BlipProfile(202f, 0.044f, 1.45f, 0.12f, 0.065f, 0.88f, harmonic2: 0.20f) },
            { VoiceProfileId.Default,        new BlipProfile(170f, 0.046f, 1.50f, 0.12f, 0.045f, 0.88f, harmonic2: 0.22f) }
        };

        private static readonly Dictionary<VoiceProfileId, AudioClip[]> ClipBank = new Dictionary<VoiceProfileId, AudioClip[]>();

        private AudioSource _blipSource;
        private float _lastBlipTime = -10f;
        private int _variantCursor;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearStaticBank()
        {
            ClipBank.Clear();
        }

        private void Awake()
        {
            EnsureAudioSource();
        }

        /// <summary>
        /// Определяет профиль бипов с учётом имени говорящего и сюжетных подмен (3.4 Лже-Кобра, 3.3 Шило, 2.8 Скворец -> Зима).
        /// </summary>
        public static VoiceProfileId ResolveProfile(string speakerName, string callId = null, string nodeId = null, string lineId = null)
        {
            string spk = (speakerName ?? string.Empty).ToUpperInvariant();
            string cid = (callId ?? string.Empty).Trim();
            string nid = (nodeId ?? string.Empty).Trim();
            string lid = (lineId ?? string.Empty).Trim();

            // Сюжетная подмена 1: Скворец в 2.8 при названном адресе на последней фразе -> профиль Зимы.
            if (string.Equals(nid, "n06a_skvorets_cold", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lid, "2.8_06a_skvorets", StringComparison.OrdinalIgnoreCase))
            {
                return VoiceProfileId.Zima;
            }

            // Сюжетная подмена 2: Лже-Кобра (звонок 3.4) -> чуть выше и ровнее (~134 Гц).
            bool isCall34 = cid == "3.4" || lid.StartsWith("3.4", StringComparison.OrdinalIgnoreCase);
            if ((isCall34 && spk.Contains("КОБР"))
                || spk.Contains("КОБРА (?)")
                || spk.Contains("ЛЖЕ")
                || lid.IndexOf("fakekobra", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return VoiceProfileId.FakeKobra;
            }

            // Сюжетная подмена 3: Шило в 3.3 -> громкий ровный тон вместо шёпота.
            bool isCall33 = cid == "3.3" || lid.StartsWith("3.3", StringComparison.OrdinalIgnoreCase);
            if (isCall33 && (spk.Contains("ШИЛО") || spk.Contains("МАЛЬЦЕВ")))
            {
                return VoiceProfileId.ShiloLoudFlat;
            }

            // Основные профили персонажей
            if (spk.Contains("ЗИМА")) return VoiceProfileId.Zima;
            if (spk.Contains("ДЁМИН") || spk.Contains("ДЕМИН") || spk.Contains("БЕРЁЗ") || spk.Contains("БЕРЕЗ")) return VoiceProfileId.Demin;
            if (spk.Contains("КОБР")) return VoiceProfileId.Kobra;
            if (spk.Contains("ГРОМ") || spk.Contains("ЖАРОВ")) return VoiceProfileId.Grom;
            if (spk.Contains("ЁЖ") || spk.Contains("ЕЖ") || spk.Contains("КОСТРОВ")) return VoiceProfileId.Yozh;
            if (spk.Contains("ШИЛО") || spk.Contains("МАЛЬЦЕВ")) return VoiceProfileId.ShiloWhisper;
            if (spk.Contains("РОМАШК") || spk.Contains("ЛИСИН") || spk.Contains("СОРОК") || spk.Contains("ВЕРА")) return VoiceProfileId.RomashkaSoroka;
            if (spk.Contains("ЛАРИН") || spk.Contains("МАЯК")) return VoiceProfileId.Larin;
            if (spk.Contains("ВЕЛЬСК") || spk.Contains("СОКОЛ")) return VoiceProfileId.Velsky;
            if (spk.Contains("РУДОЙ") || spk.Contains("ЯКОР")) return VoiceProfileId.Rudoi;
            if (spk.Contains("ТОПОЛ") || spk.Contains("ГУЛЬК")) return VoiceProfileId.Topol;
            if (spk.Contains("СКВОРЕЦ")) return VoiceProfileId.Skvorets;

            return VoiceProfileId.Default;
        }

        /// <summary>
        /// Проигрывает один короткий радио-бип для указанного профиля с учётом разборчивости радио (clarity01).
        /// </summary>
        public void PlayBlip(VoiceProfileId profileId, float clarity01, char triggerChar)
        {
            float now = Time.unscaledTime;
            if (now - _lastBlipTime < minIntervalSeconds)
            {
                return;
            }

            float clarity = Mathf.Clamp01(clarity01);
            if (clarity <= 0.02f || masterVolume <= 0.001f)
            {
                return;
            }

            EnsureAudioSource();
            if (_blipSource == null)
            {
                return;
            }

            AudioClip[] variants = GetOrBuildVariants(profileId);
            if (variants == null || variants.Length == 0)
            {
                return;
            }

            BlipProfile profile = Profiles.TryGetValue(profileId, out BlipProfile found)
                ? found
                : Profiles[VoiceProfileId.Default];

            _lastBlipTime = now;
            int idx = (_variantCursor++ + (triggerChar & 3)) % variants.Length;
            AudioClip clip = variants[idx];
            if (clip == null)
            {
                return;
            }

            // Лёгкая микро-интонация по символу (для Зимы / Лже-Кобры почти нулевая — стерильно ровно).
            float charHash = (((triggerChar * 2654435761u) >> 24) / 255f) * 2f - 1f;
            float pitch = 1f + charHash * profile.PitchJitter;
            _blipSource.pitch = Mathf.Clamp(pitch, 0.85f, 1.18f);

            // При расстроенном радио пропорционально приглушаем громкость бипов.
            float vol = masterVolume * profile.Volume * clarity;
            _blipSource.PlayOneShot(clip, vol);
        }

        private void EnsureAudioSource()
        {
            if (_blipSource != null)
            {
                return;
            }

            _blipSource = GetComponent<AudioSource>();
            if (_blipSource == null)
            {
                _blipSource = gameObject.AddComponent<AudioSource>();
            }

            _blipSource.playOnAwake = false;
            _blipSource.loop = false;
            _blipSource.spatialBlend = 0f;
            _blipSource.volume = 1f;
        }

        private static AudioClip[] GetOrBuildVariants(VoiceProfileId id)
        {
            if (ClipBank.TryGetValue(id, out AudioClip[] existing) && existing != null && existing.Length > 0 && existing[0] != null)
            {
                return existing;
            }

            BlipProfile profile = Profiles.TryGetValue(id, out BlipProfile p) ? p : Profiles[VoiceProfileId.Default];
            var clips = new AudioClip[VariantsPerProfile];
            for (int v = 0; v < VariantsPerProfile; v++)
            {
                float detune = VariantsPerProfile > 1
                    ? Mathf.Lerp(-0.025f, 0.025f, v / (float)(VariantsPerProfile - 1))
                    : 0f;
                // Для стерильных профилей (Зима, Лже-Кобра, Шило 3.3) сводим разброс почти к нулю.
                detune *= Mathf.Clamp01(profile.PitchJitter / 0.04f);
                clips[v] = GenerateRadioBlipClip(id, profile, detune, seed: ((int)id + 1) * 97 + v * 31);
            }

            ClipBank[id] = clips;
            return clips;
        }

        private static AudioClip GenerateRadioBlipClip(VoiceProfileId id, BlipProfile profile, float freqDetune, int seed)
        {
            float duration = Mathf.Clamp(profile.DurationSec, 0.040f, 0.052f);
            int sampleCount = Mathf.Max(64, Mathf.RoundToInt(SampleRate * duration));
            float[] data = new float[sampleCount];

            var rng = new System.Random(seed);
            float baseFreq = profile.BaseFreqHz * (1f + freqDetune);

            // Однополюсные коэффициенты для HighPass (~380 Гц) и LowPass (~2300 Гц)
            float dt = 1f / SampleRate;
            float rcHp = 1f / (2f * Mathf.PI * Mathf.Max(80f, profile.HighPassHz));
            float alphaHp = rcHp / (rcHp + dt);

            float rcLp = 1f / (2f * Mathf.PI * Mathf.Max(600f, profile.LowPassHz));
            float alphaLp = dt / (rcLp + dt);

            float hpPrevIn = 0f;
            float hpPrevOut = 0f;
            float lpOut = 0f;
            float phase = 0f;
            float phase2 = 0f;

            // Мягкая атака ~18%, плавный спад ~45% — без резких щелчков
            float attackFrac = 0.18f;
            float releaseStart = 0.55f;

            for (int i = 0; i < sampleCount; i++)
            {
                float u = i / (float)(sampleCount - 1);

                // Лёгкий естественный спад тона в конце слога (меньше для ровных голосов)
                float pitchSweep = 1f - u * (0.04f * Mathf.Clamp01(profile.PitchJitter / 0.04f));
                float freq = baseFreq * pitchSweep;
                phase += 2f * Mathf.PI * freq * dt;
                phase2 += 2f * Mathf.PI * (freq * 2f) * dt;

                // Смесь синуса + тёплой 2-й гармоники + лёгкий Tanh
                float rawTone = Mathf.Sin(phase) + Mathf.Sin(phase2) * profile.Harmonic2;
                float saturated = (float)Math.Tanh(rawTone * profile.Drive);

                // Радио-шум (~12% по умолчанию, выше для шёпота Шила)
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                float mixed = saturated * (1f - profile.NoiseMix) + white * profile.NoiseMix;

                // Полосовой радиофильтр: HighPass (~380 Гц) -> LowPass (~2300 Гц)
                float hp = alphaHp * (hpPrevOut + mixed - hpPrevIn);
                hpPrevIn = mixed;
                hpPrevOut = hp;

                lpOut += alphaLp * (hp - lpOut);

                // Мягкая огибающая (косинусная атака и спад)
                float env;
                if (u < attackFrac)
                {
                    env = 0.5f - 0.5f * Mathf.Cos(Mathf.PI * (u / attackFrac));
                }
                else if (u > releaseStart)
                {
                    float ru = (u - releaseStart) / (1f - releaseStart);
                    env = 0.5f + 0.5f * Mathf.Cos(Mathf.PI * ru);
                }
                else
                {
                    env = 1f;
                }

                data[i] = Mathf.Clamp(lpOut * env * 1.35f, -0.95f, 0.95f);
            }

            AudioClip clip = AudioClip.Create($"RadioBlip_{id}_{seed}", sampleCount, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
