using System.Collections.Generic;
using UnityEngine;

namespace LastSignal.StoryCore
{
    /// <summary>
    /// Компактный генератор процедурных фонов и SFX для эфира и подвала.
    /// Используется как качественный fallback, если в Inspector ещё не назначены готовые AudioClip.
    /// Все клипы кешируются один раз на время игровой сессии.
    /// </summary>
    public static class ProceduralRadioAudio
    {
        private static readonly Dictionary<string, AudioClip> Cache = new Dictionary<string, AudioClip>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearStaticCache()
        {
            Cache.Clear();
        }

        public static AudioClip GetRelayClick()
        {
            return GetOrCreate("Proc_RelayClick", () =>
            {
                const int sr = 44100;
                int count = Mathf.RoundToInt(sr * 0.065f);
                float[] data = new float[count];
                var rng = new System.Random(101);
                for (int i = 0; i < count; i++)
                {
                    float t = i / (float)sr;
                    float env1 = Mathf.Exp(-t * 140f);
                    float env2 = t > 0.014f ? Mathf.Exp(-(t - 0.014f) * 170f) * 0.65f : 0f;
                    float metal = Mathf.Sin(2f * Mathf.PI * 1950f * t) * 0.45f
                                + Mathf.Sin(2f * Mathf.PI * 3600f * t) * 0.35f;
                    float clickNoise = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.45f;
                    data[i] = Mathf.Clamp((metal + clickNoise) * (env1 + env2), -0.95f, 0.95f);
                }
                return CreateClip("Proc_RelayClick", data, sr);
            });
        }

        public static AudioClip GetMatchStrikeAndIgnite()
        {
            return GetOrCreate("Proc_MatchStrike", () =>
            {
                const int sr = 44100;
                float dur = 1.45f;
                int count = Mathf.RoundToInt(sr * dur);
                float[] data = new float[count];
                var rng = new System.Random(202);
                float lp = 0f, hp = 0f, prev = 0f;
                for (int i = 0; i < count; i++)
                {
                    float t = i / (float)sr;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += 0.32f * (w - lp);
                    hp = 0.78f * (hp + lp - prev);
                    prev = lp;

                    // 0.05..0.32s: scratch of match on box
                    float scratch = 0f;
                    if (t >= 0.05f && t <= 0.34f)
                    {
                        float u = (t - 0.05f) / 0.29f;
                        float env = Mathf.Sin(u * Mathf.PI);
                        scratch = hp * env * 0.85f;
                    }

                    // 0.30..1.35s: soft flare whoosh + kerosene wick catching
                    float whoosh = 0f;
                    if (t >= 0.28f)
                    {
                        float u = (t - 0.28f) / 1.15f;
                        float flareEnv = Mathf.Clamp01(u * 9f) * Mathf.Exp(-u * 3.2f);
                        float rumble = Mathf.Sin(2f * Mathf.PI * 95f * t) * 0.22f;
                        whoosh = (lp * 0.75f + rumble) * flareEnv * 0.9f;
                    }

                    data[i] = Mathf.Clamp(scratch + whoosh, -0.95f, 0.95f);
                }
                return CreateClip("Proc_MatchStrike", data, sr);
            });
        }

        public static AudioClip GetRoomLampHissLoop()
        {
            return GetOrCreate("Proc_RoomLampHiss", () =>
            {
                const int sr = 44100;
                int count = sr * 4;
                float[] data = new float[count];
                var rng = new System.Random(303);
                float lp1 = 0f, lp2 = 0f, hp = 0f, prev = 0f;
                for (int i = 0; i < count; i++)
                {
                    float t = i / (float)sr;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp1 += 0.08f * (w - lp1);
                    lp2 += 0.04f * (lp1 - lp2);
                    hp = 0.88f * (hp + lp1 - prev);
                    prev = lp1;

                    // Subtle low basement hum + kerosene wick hiss
                    float hum = Mathf.Sin(2f * Mathf.PI * 55f * t) * 0.08f;
                    float hiss = hp * 0.28f + lp2 * 0.25f;
                    data[i] = Mathf.Clamp(hum + hiss, -0.6f, 0.6f);
                }
                ApplyLoopCrossfade(data, 2048);
                return CreateClip("Proc_RoomLampHiss", data, sr);
            });
        }

        public static AudioClip GetWaterDrop()
        {
            return GetOrCreate("Proc_WaterDrop", () =>
            {
                const int sr = 44100;
                int count = Mathf.RoundToInt(sr * 0.16f);
                float[] data = new float[count];
                for (int i = 0; i < count; i++)
                {
                    float t = i / (float)sr;
                    float u = t / 0.16f;
                    float freq = Mathf.Lerp(920f, 1680f, u * u);
                    float env = Mathf.Clamp01(u * 25f) * Mathf.Exp(-u * 9.5f);
                    data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.55f;
                }
                return CreateClip("Proc_WaterDrop", data, sr);
            });
        }

        public static AudioClip GetDistantArtilleryShot()
        {
            return GetOrCreate("Proc_ArtilleryShot", () =>
            {
                const int sr = 44100;
                int count = Mathf.RoundToInt(sr * 0.95f);
                float[] data = new float[count];
                var rng = new System.Random(404);
                float lp1 = 0f, lp2 = 0f;
                for (int i = 0; i < count; i++)
                {
                    float u = i / (float)count;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp1 += 0.12f * (w - lp1);
                    lp2 += 0.08f * (lp1 - lp2);
                    float punch = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(115f, 38f, u) * (i / (float)sr));
                    float env = Mathf.Clamp01(u * 80f) * Mathf.Exp(-u * 6.5f);
                    data[i] = Mathf.Clamp((lp2 * 2.4f + punch * 0.55f) * env, -0.95f, 0.95f);
                }
                return CreateClip("Proc_ArtilleryShot", data, sr);
            });
        }

        public static AudioClip GetIncomingShellWhistle(float duration = 1.15f)
        {
            return GetOrCreate($"Proc_ShellWhistle_{Mathf.RoundToInt(duration * 100)}", () =>
            {
                const int sr = 44100;
                int count = Mathf.RoundToInt(sr * Mathf.Max(0.4f, duration));
                float[] data = new float[count];
                var rng = new System.Random(505);
                float phase = 0f;
                float lp = 0f;
                for (int i = 0; i < count; i++)
                {
                    float u = i / (float)count;
                    // Rising intensity, falling Doppler pitch
                    float freq = Mathf.Lerp(1450f, 520f, u * u);
                    phase += 2f * Mathf.PI * freq / sr;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += 0.25f * (w - lp);
                    float env = Mathf.Pow(u, 1.45f) * Mathf.Clamp01((1f - u) * 35f);
                    float tone = Mathf.Sin(phase) * 0.55f + Mathf.Sin(phase * 2.01f) * 0.18f;
                    data[i] = Mathf.Clamp((tone + lp * 0.35f) * env * 0.9f, -0.95f, 0.95f);
                }
                return CreateClip("Proc_ShellWhistle", data, sr);
            });
        }

        public static AudioClip GetImpactAndRadioCrackle()
        {
            return GetOrCreate("Proc_ImpactRadioCrackle", () =>
            {
                const int sr = 44100;
                int count = Mathf.RoundToInt(sr * 1.9f);
                float[] data = new float[count];
                var rng = new System.Random(606);
                float lp1 = 0f, lp2 = 0f;
                for (int i = 0; i < count; i++)
                {
                    float u = i / (float)count;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp1 += 0.16f * (w - lp1);
                    lp2 += 0.10f * (lp1 - lp2);
                    float sub = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(68f, 24f, u) * (i / (float)sr));
                    float crackle = rng.NextDouble() < 0.015 ? (float)(rng.NextDouble() * 2.0 - 1.0) * 0.85f : 0f;
                    float boomEnv = Mathf.Clamp01(u * 120f) * Mathf.Exp(-u * 2.8f);
                    float staticEnv = Mathf.Exp(-u * 1.3f);
                    data[i] = Mathf.Clamp((lp2 * 3.0f + sub * 0.7f) * boomEnv + (w * 0.35f + crackle) * staticEnv * 0.45f, -0.98f, 0.98f);
                }
                return CreateClip("Proc_ImpactRadioCrackle", data, sr);
            });
        }

        public static AudioClip GetWhiteNoiseLoop()
        {
            return GetOrCreate("Proc_WhiteNoiseLoop", () =>
            {
                const int sr = 44100;
                int count = sr * 2;
                float[] data = new float[count];
                var rng = new System.Random(707);
                float lp = 0f, hp = 0f, prev = 0f;
                for (int i = 0; i < count; i++)
                {
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += 0.42f * (w - lp);
                    hp = 0.82f * (hp + lp - prev);
                    prev = lp;
                    float pop = rng.NextDouble() < 0.002 ? (float)(rng.NextDouble() * 2.0 - 1.0) * 0.6f : 0f;
                    data[i] = Mathf.Clamp(hp * 0.75f + pop, -0.92f, 0.92f);
                }
                ApplyLoopCrossfade(data, 1024);
                return CreateClip("Proc_WhiteNoiseLoop", data, sr);
            });
        }

        public static AudioClip GetCannonade()
        {
            return GetOrCreate("Proc_Cannonade", () =>
            {
                const int sr = 44100;
                float dur = 3.8f;
                int count = Mathf.RoundToInt(sr * dur);
                float[] data = new float[count];
                var rng = new System.Random(808);
                float lp1 = 0f, lp2 = 0f;
                float[] boomTimes = { 0.15f, 0.72f, 1.35f, 1.85f, 2.50f, 3.05f };

                for (int i = 0; i < count; i++)
                {
                    float t = i / (float)sr;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp1 += 0.06f * (w - lp1);
                    lp2 += 0.05f * (lp1 - lp2);

                    float env = 0f;
                    for (int b = 0; b < boomTimes.Length; b++)
                    {
                        float dt = t - boomTimes[b];
                        if (dt >= 0f && dt < 0.9f)
                        {
                            env += Mathf.Clamp01(dt * 30f) * Mathf.Exp(-dt * 4.2f) * (0.75f + (b % 2) * 0.25f);
                        }
                    }

                    float sub = Mathf.Sin(2f * Mathf.PI * 46f * t) * 0.35f;
                    data[i] = Mathf.Clamp((lp2 * 2.6f + sub) * env, -0.95f, 0.95f);
                }
                return CreateClip("Proc_Cannonade", data, sr);
            });
        }

        public static AudioClip GetFallingBeamCrash()
        {
            return GetOrCreate("Proc_FallingBeam", () =>
            {
                const int sr = 44100;
                float dur = 1.6f;
                int count = Mathf.RoundToInt(sr * dur);
                float[] data = new float[count];
                var rng = new System.Random(909);
                float lp = 0f, hp = 0f, prev = 0f;
                for (int i = 0; i < count; i++)
                {
                    float u = i / (float)count;
                    float t = i / (float)sr;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += 0.14f * (w - lp);
                    hp = 0.80f * (hp + lp - prev);
                    prev = lp;
                    float thud = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(92f, 30f, u) * t) * Mathf.Exp(-u * 5f);
                    float woodCrack = rng.NextDouble() < 0.008 ? hp * 2.4f : 0f;
                    float debris = hp * Mathf.Exp(-u * 2.3f) * 0.5f;
                    data[i] = Mathf.Clamp((lp * 1.9f + thud * 0.7f) * Mathf.Exp(-u * 3.8f) + debris + woodCrack, -0.95f, 0.95f);
                }
                return CreateClip("Proc_FallingBeam", data, sr);
            });
        }

        public static AudioClip GetSorokaFlashStatic()
        {
            return GetOrCreate("Proc_SorokaFlash", () =>
            {
                const int sr = 44100;
                float dur = 1.15f;
                int count = Mathf.RoundToInt(sr * dur);
                float[] data = new float[count];
                var rng = new System.Random(955);
                float lp = 0f, hp = 0f, prev = 0f;
                for (int i = 0; i < count; i++)
                {
                    float u = i / (float)count;
                    float t = i / (float)sr;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += 0.45f * (w - lp);
                    hp = 0.84f * (hp + lp - prev);
                    prev = lp;
                    float env = Mathf.Clamp01(u * 20f) * Mathf.Clamp01((1f - u) * 14f);
                    float crackle = rng.NextDouble() < 0.014 ? (float)(rng.NextDouble() * 2.0 - 1.0) * 0.9f : 0f;
                    float distress = Mathf.Sin(2f * Mathf.PI * (780f + 160f * Mathf.Sin(t * 22f)) * t) * 0.12f * Mathf.Sin(u * Mathf.PI);
                    data[i] = Mathf.Clamp((hp * 0.75f + crackle + distress) * env, -0.95f, 0.95f);
                }
                return CreateClip("Proc_SorokaFlash", data, sr);
            });
        }

        public static AudioClip GetBridgeExplosion()
        {
            return GetOrCreate("Proc_BridgeExplosion", () =>
            {
                const int sr = 44100;
                float dur = 4.2f;
                int count = Mathf.RoundToInt(sr * dur);
                float[] data = new float[count];
                var rng = new System.Random(1101);
                float lp1 = 0f, lp2 = 0f;
                for (int i = 0; i < count; i++)
                {
                    float u = i / (float)count;
                    float t = i / (float)sr;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp1 += 0.055f * (w - lp1);
                    lp2 += 0.040f * (lp1 - lp2);
                    float sub = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(58f, 22f, u) * t) * 0.65f;
                    float env = Mathf.Clamp01(u * 45f) * Mathf.Exp(-u * 1.9f);
                    float echo = (t > 1.1f) ? Mathf.Exp(-(t - 1.1f) * 1.4f) * 0.45f : 0f;
                    data[i] = Mathf.Clamp((lp2 * 2.9f + sub) * (env + echo * 0.35f), -0.98f, 0.98f);
                }
                return CreateClip("Proc_BridgeExplosion", data, sr);
            });
        }

        public static AudioClip GetLighterAndDrag()
        {
            return GetOrCreate("Proc_LighterDrag", () =>
            {
                const int sr = 44100;
                float dur = 1.6f;
                int count = Mathf.RoundToInt(sr * dur);
                float[] data = new float[count];
                var rng = new System.Random(1102);
                float lp = 0f, hp = 0f, prev = 0f;
                for (int i = 0; i < count; i++)
                {
                    float t = i / (float)sr;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += 0.30f * (w - lp);
                    hp = 0.80f * (hp + lp - prev);
                    prev = lp;
                    float flint = (t > 0.08f && t < 0.16f) ? hp * 1.3f * Mathf.Sin((t - 0.08f) / 0.08f * Mathf.PI) : 0f;
                    float click = (t > 0.16f && t < 0.20f) ? Mathf.Sin(2f * Mathf.PI * 2400f * t) * 0.4f * Mathf.Exp(-(t - 0.16f) * 140f) : 0f;
                    float drag = (t > 0.45f && t < 1.35f) ? hp * 0.25f * Mathf.Sin((t - 0.45f) / 0.90f * Mathf.PI) : 0f;
                    data[i] = Mathf.Clamp(flint + click + drag, -0.92f, 0.92f);
                }
                return CreateClip("Proc_LighterDrag", data, sr);
            });
        }

        public static AudioClip GetTankTreadsOverhead()
        {
            return GetOrCreate("Proc_TankTreads", () =>
            {
                const int sr = 44100;
                float dur = 4.0f;
                int count = Mathf.RoundToInt(sr * dur);
                float[] data = new float[count];
                var rng = new System.Random(1103);
                float lp1 = 0f, lp2 = 0f;
                for (int i = 0; i < count; i++)
                {
                    float t = i / (float)sr;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp1 += 0.08f * (w - lp1);
                    lp2 += 0.04f * (lp1 - lp2);
                    float diesel = Mathf.Sin(2f * Mathf.PI * 38f * t) * 0.35f + Mathf.Sin(2f * Mathf.PI * 76f * t) * 0.16f;
                    float clankCycle = Mathf.Repeat(t, 0.24f);
                    float clank = clankCycle < 0.035f ? Mathf.Sin(2f * Mathf.PI * 520f * clankCycle) * Mathf.Exp(-clankCycle * 75f) * 0.32f : 0f;
                    data[i] = Mathf.Clamp((diesel + lp2 * 1.4f + clank) * 0.8f, -0.95f, 0.95f);
                }
                ApplyLoopCrossfade(data, 2048);
                return CreateClip("Proc_TankTreads", data, sr);
            });
        }

        public static AudioClip GetDawnBirdsLoop()
        {
            return GetOrCreate("Proc_DawnBirds", () =>
            {
                const int sr = 44100;
                float dur = 5.0f;
                int count = Mathf.RoundToInt(sr * dur);
                float[] data = new float[count];
                float[] chirpStarts = { 0.35f, 0.62f, 1.55f, 2.20f, 2.48f, 3.60f, 4.15f };
                float[] chirpFreqs = { 2950f, 3400f, 2650f, 3200f, 3750f, 2800f, 3550f };
                for (int i = 0; i < count; i++)
                {
                    float t = i / (float)sr;
                    float s = 0f;
                    for (int c = 0; c < chirpStarts.Length; c++)
                    {
                        float dt = t - chirpStarts[c];
                        if (dt >= 0f && dt < 0.22f)
                        {
                            float u = dt / 0.22f;
                            float f = chirpFreqs[c] + 550f * Mathf.Sin(u * Mathf.PI * 2.5f);
                            float env = Mathf.Sin(u * Mathf.PI) * (0.6f + 0.4f * Mathf.Sin(u * Mathf.PI * 6f));
                            s += Mathf.Sin(2f * Mathf.PI * f * dt) * env * 0.18f;
                        }
                    }
                    data[i] = Mathf.Clamp(s, -0.7f, 0.7f);
                }
                ApplyLoopCrossfade(data, 2048);
                return CreateClip("Proc_DawnBirds", data, sr);
            });
        }

        public static AudioClip GetFootstepsAndDoorCreak()
        {
            return GetOrCreate("Proc_FootstepsDoor", () =>
            {
                const int sr = 44100;
                float dur = 4.6f;
                int count = Mathf.RoundToInt(sr * dur);
                float[] data = new float[count];
                var rng = new System.Random(1104);
                float lp = 0f;
                float[] steps = { 0.35f, 0.95f, 1.52f, 2.08f, 2.62f };
                for (int i = 0; i < count; i++)
                {
                    float t = i / (float)sr;
                    float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += 0.10f * (w - lp);
                    float s = 0f;
                    for (int k = 0; k < steps.Length; k++)
                    {
                        float dt = t - steps[k];
                        if (dt >= 0f && dt < 0.16f)
                        {
                            float gain = 0.45f + k * 0.12f;
                            s += (lp * 1.4f + Mathf.Sin(2f * Mathf.PI * 95f * dt) * 0.35f) * Mathf.Exp(-dt * 26f) * gain;
                        }
                    }
                    // Door creak at 3.1..4.3s
                    if (t >= 3.1f && t <= 4.3f)
                    {
                        float u = (t - 3.1f) / 1.2f;
                        float creakFreq = Mathf.Lerp(260f, 440f, u) + 35f * Mathf.Sin(u * 28f);
                        float creakEnv = Mathf.Sin(u * Mathf.PI) * 0.24f;
                        s += (Mathf.Sin(2f * Mathf.PI * creakFreq * t) + Mathf.Sin(2f * Mathf.PI * creakFreq * 2.03f * t) * 0.5f) * creakEnv;
                    }
                    data[i] = Mathf.Clamp(s, -0.95f, 0.95f);
                }
                return CreateClip("Proc_FootstepsDoor", data, sr);
            });
        }

        public static AudioClip GetCallerAmbient(SubscriberAmbientProfile profile)
        {
            if (profile == SubscriberAmbientProfile.None)
            {
                return null;
            }

            return GetOrCreate($"Proc_Ambient_{profile}", () => BuildCallerAmbientClip(profile));
        }

        private static AudioClip BuildCallerAmbientClip(SubscriberAmbientProfile profile)
        {
            const int sr = 44100;
            const float dur = 4.0f;
            int count = Mathf.RoundToInt(sr * dur);
            float[] data = new float[count];
            var rng = new System.Random(1000 + (int)profile * 97);
            float lp = 0f, lp2 = 0f, hp = 0f, prev = 0f;

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)sr;
                float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += 0.14f * (w - lp);
                lp2 += 0.04f * (lp - lp2);
                hp = 0.86f * (hp + lp - prev);
                prev = lp;

                float sample = 0f;
                switch (profile)
                {
                    case SubscriberAmbientProfile.CentralHub:
                        // Large switchboard hum + faint electrical chatter
                        float hubHum = Mathf.Sin(2f * Mathf.PI * 100f * t) * 0.14f
                                     + Mathf.Sin(2f * Mathf.PI * 150f * t) * 0.07f;
                        float chatterMod = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 1.7f * t) * Mathf.Sin(2f * Mathf.PI * 3.1f * t);
                        sample = hubHum + hp * (0.20f + 0.18f * chatterMod) + lp2 * 0.25f;
                        break;

                    case SubscriberAmbientProfile.TruckIdleDepot:
                        // Idling diesel engine pulse (~11 Hz) + subtle metallic clatter
                        float engine = Mathf.Sin(2f * Mathf.PI * 44f * t) * (0.65f + 0.35f * Mathf.Sin(2f * Mathf.PI * 11f * t));
                        float clank = (Mathf.Repeat(t, 1.35f) < 0.04f) ? hp * 0.65f : 0f;
                        sample = engine * 0.24f + lp2 * 0.32f + clank + hp * 0.08f;
                        break;

                    case SubscriberAmbientProfile.StaffClockMap:
                        // Quiet HQ room + steady clock tick every 0.5s + paper rustle
                        float tickPhase = Mathf.Repeat(t, 0.5f);
                        float tick = tickPhase < 0.015f ? Mathf.Sin(2f * Mathf.PI * 2200f * tickPhase) * Mathf.Exp(-tickPhase * 180f) * 0.42f : 0f;
                        float rustle = (t > 1.4f && t < 1.9f) ? hp * Mathf.Sin((t - 1.4f) / 0.5f * Mathf.PI) * 0.28f : 0f;
                        sample = lp2 * 0.14f + tick + rustle + hp * 0.06f;
                        break;

                    case SubscriberAmbientProfile.WindDistantShots:
                        // Open hillside wind gusts + rare distant rifle pops
                        float gust = 0.45f + 0.55f * Mathf.Sin(2f * Mathf.PI * 0.35f * t);
                        float shot = (Mathf.Abs(t - 1.2f) < 0.06f || Mathf.Abs(t - 3.1f) < 0.06f) ? lp * 0.9f : 0f;
                        sample = lp * 0.35f * gust + hp * 0.18f * gust + shot;
                        break;

                    case SubscriberAmbientProfile.ArtilleryBattery:
                        // Low rumble + occasional brass shell casing clink
                        float clinkPhase = Mathf.Repeat(t + 0.7f, 1.8f);
                        float clink = clinkPhase < 0.09f
                            ? (Mathf.Sin(2f * Mathf.PI * 3100f * clinkPhase) + Mathf.Sin(2f * Mathf.PI * 4350f * clinkPhase)) * 0.16f * Mathf.Exp(-clinkPhase * 32f)
                            : 0f;
                        sample = lp2 * 0.42f + hp * 0.16f + clink;
                        break;

                    case SubscriberAmbientProfile.NightForestCrickets:
                        // Quiet night breeze + soft 4.2kHz cricket chirps
                        float chirpCycle = Mathf.Repeat(t, 0.65f);
                        float chirpEnv = chirpCycle < 0.18f ? Mathf.Sin(chirpCycle / 0.18f * Mathf.PI) * (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 38f * chirpCycle)) : 0f;
                        float cricket = Mathf.Sin(2f * Mathf.PI * 4100f * t) * chirpEnv * 0.14f;
                        sample = lp2 * 0.14f + hp * 0.08f + cricket;
                        break;

                    case SubscriberAmbientProfile.MedSanBat:
                        // Soft muffled tent murmur + occasional glass/metal tray clink
                        float trayPhase = Mathf.Repeat(t + 0.4f, 2.1f);
                        float tray = trayPhase < 0.07f ? Mathf.Sin(2f * Mathf.PI * 3400f * trayPhase) * Mathf.Exp(-trayPhase * 45f) * 0.20f : 0f;
                        sample = lp2 * 0.28f + hp * 0.10f + tray;
                        break;

                    case SubscriberAmbientProfile.BridgeWaterMetal:
                        // Flowing river water under bridge + occasional metallic knock
                        float river = lp * 0.30f + hp * 0.22f;
                        float knockPhase = Mathf.Repeat(t + 1.1f, 2.3f);
                        float knock = knockPhase < 0.05f ? Mathf.Sin(2f * Mathf.PI * 680f * knockPhase) * Mathf.Exp(-knockPhase * 65f) * 0.35f : 0f;
                        sample = river + knock;
                        break;

                    case SubscriberAmbientProfile.TypewriterHQ:
                        // Steady office typewriter clicks + subtle room tone
                        float keyPhase = Mathf.Repeat(t, 0.22f);
                        float burst = Mathf.Sin(2f * Mathf.PI * 0.45f * t) > -0.25f ? 1f : 0f;
                        float key = (keyPhase < 0.012f && burst > 0.5f) ? hp * 0.95f * Mathf.Exp(-keyPhase * 220f) : 0f;
                        float carriage = (Mathf.Abs(t - 2.6f) < 0.07f) ? Mathf.Sin(2f * Mathf.PI * 2650f * t) * 0.18f * Mathf.Exp(-(t - 2.53f) * 35f) : 0f;
                        sample = lp2 * 0.14f + key + carriage;
                        break;

                    case SubscriberAmbientProfile.FastTypewriterHQ:
                        // Urgent rapid typewriter clatter
                        float fKey = Mathf.Repeat(t, 0.11f);
                        float fClick = fKey < 0.011f ? hp * 1.1f * Mathf.Exp(-fKey * 240f) : 0f;
                        sample = lp2 * 0.16f + fClick;
                        break;

                    case SubscriberAmbientProfile.RainTarpCough:
                        // Heavy rain pattering on canvas tarp + radio static
                        float pat = rng.NextDouble() < 0.008 ? hp * 0.7f : 0f;
                        sample = lp * 0.36f + hp * 0.28f + pat;
                        break;

                    case SubscriberAmbientProfile.ZimaTapeRecorder:
                        // Crystal-clean line + exact faint tape-recorder click every 2.0 seconds!
                        float tapeCycle = Mathf.Repeat(t, 2.0f);
                        float tapeClick = tapeCycle < 0.016f
                            ? (Mathf.Sin(2f * Mathf.PI * 1750f * tapeCycle) * 0.45f + hp * 0.35f) * Mathf.Exp(-tapeCycle * 220f)
                            : 0f;
                        float tapeHiss = lp2 * 0.045f + hp * 0.025f;
                        sample = tapeHiss + tapeClick * 0.55f;
                        break;

                    case SubscriberAmbientProfile.ForestDistantDogs:
                        // Night woods + faint distant dog barks
                        float bark1 = (t > 1.1f && t < 1.24f) ? Mathf.Sin(2f * Mathf.PI * 360f * t) * Mathf.Sin((t - 1.1f) / 0.14f * Mathf.PI) * 0.14f : 0f;
                        float bark2 = (t > 1.38f && t < 1.50f) ? Mathf.Sin(2f * Mathf.PI * 390f * t) * Mathf.Sin((t - 1.38f) / 0.12f * Mathf.PI) * 0.12f : 0f;
                        sample = lp2 * 0.15f + hp * 0.08f + bark1 + bark2;
                        break;

                    case SubscriberAmbientProfile.BasementEchoChildren:
                        // Hollow cellar resonance + soft muffled murmur
                        float cellarRes = Mathf.Sin(2f * Mathf.PI * 128f * t) * 0.08f + Mathf.Sin(2f * Mathf.PI * 192f * t) * 0.05f;
                        float murmur = lp * 0.18f * (0.6f + 0.4f * Mathf.Sin(2f * Mathf.PI * 0.7f * t));
                        sample = cellarRes + murmur + hp * 0.07f;
                        break;

                    case SubscriberAmbientProfile.RunningFootstepsWind:
                        // Wind rushing through ruined pipe + rhythmic hurried footsteps & breath
                        float stepCycle = Mathf.Repeat(t, 0.38f);
                        float step = stepCycle < 0.06f ? lp * 0.75f * Mathf.Exp(-stepCycle * 45f) : 0f;
                        float pipeWind = Mathf.Sin(2f * Mathf.PI * (340f + 45f * Mathf.Sin(t * 1.4f)) * t) * 0.06f;
                        sample = lp * 0.22f + hp * 0.16f + step + pipeWind;
                        break;

                    case SubscriberAmbientProfile.RainCloseGunfire:
                        // Rain + sharp close rifle bursts
                        float burstShot = (Mathf.Abs(t - 0.8f) < 0.05f || Mathf.Abs(t - 1.05f) < 0.05f || Mathf.Abs(t - 2.65f) < 0.05f)
                            ? (lp * 1.1f + hp * 0.9f)
                            : 0f;
                        sample = lp * 0.34f + hp * 0.22f + burstShot;
                        break;

                    case SubscriberAmbientProfile.EmptyEchoRoom:
                        // Hollow resonant empty concrete room (Shilo captured in 3.3 — NOT forest!)
                        float roomRes = Mathf.Sin(2f * Mathf.PI * 165f * t) * 0.09f + Mathf.Sin(2f * Mathf.PI * 248f * t) * 0.05f;
                        sample = roomRes + lp2 * 0.16f + hp * 0.04f;
                        break;

                    case SubscriberAmbientProfile.HeightWindGunfire:
                        // Hilltop wind + steady firefight bursts
                        float hGust = 0.55f + 0.45f * Mathf.Sin(2f * Mathf.PI * 0.5f * t);
                        float hShot = (Mathf.Repeat(t, 0.85f) < 0.045f) ? (lp * 0.9f + hp * 0.7f) : 0f;
                        sample = lp * 0.32f * hGust + hp * 0.18f * hGust + hShot * 0.7f;
                        break;

                    case SubscriberAmbientProfile.TrucksCloseGunfire:
                        // Ambulance truck engines + close combat bursts
                        float truckEng = Mathf.Sin(2f * Mathf.PI * 48f * t) * 0.20f + Mathf.Sin(2f * Mathf.PI * 96f * t) * 0.08f;
                        float cShot = (Mathf.Repeat(t + 0.3f, 1.1f) < 0.05f) ? (lp * 1.0f + hp * 0.8f) : 0f;
                        sample = truckEng + lp2 * 0.24f + cShot * 0.75f;
                        break;
                }

                data[i] = Mathf.Clamp(sample, -0.85f, 0.85f);
            }

            ApplyLoopCrossfade(data, 2048);
            return CreateClip($"Proc_Ambient_{profile}", data, sr);
        }

        private static void ApplyLoopCrossfade(float[] data, int fadeSamples)
        {
            int n = Mathf.Min(fadeSamples, data.Length / 4);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                int tailIdx = data.Length - n + i;
                data[i] = Mathf.Lerp(data[tailIdx], data[i], t);
            }
        }

        private static AudioClip GetOrCreate(string key, System.Func<AudioClip> factory)
        {
            if (Cache.TryGetValue(key, out AudioClip existing) && existing != null)
            {
                return existing;
            }

            AudioClip created = factory();
            Cache[key] = created;
            return created;
        }

        private static AudioClip CreateClip(string clipName, float[] samples, int sampleRate)
        {
            AudioClip clip = AudioClip.Create(clipName, samples.Length, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
