using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace LastSignal.StoryCore
{
    /// <summary>
    /// Единый отладочный хелпер для тестирования и отладки всех трёх ночей и всех 5 концовок:
    /// - Ночь 1: F1–F6 (звонки 1.1–1.6), F7 (кульминация гибели «Берёзы»).
    /// - Ночь 2: F8–F12 / Home (или Shift + F1..F6) — 2.1, 2.3 Тополь, 2.4 Зима, 2.8 Скворец, 2.10 Приказ, 2.12 Удар.
    /// - Ночь 3: Ctrl + F1..F5 — 3.1 Приказ, 3.3 Шило, 3.4 Лже-Кобра, 3.7 Зима, 3.9 Мост / Кульминация.
    /// - Все звонки всех ночей, 5 концовок (с учётом текущих StoryFlags) и ExportVoiceScriptList — также в Inspector ContextMenu!
    /// </summary>
    public sealed class Night1DebugHelper : MonoBehaviour
    {
        [Header("Ссылки")]
        [SerializeField] private NightSessionManager sessionManager;
        [SerializeField] private StoryFlagsState flagsState;
        [SerializeField] private DialogueRunner dialogueRunner;

        [Header("Горячие клавиши")]
        [SerializeField] private bool enableFunctionHotkeys = true;

        private void Awake()
        {
            if (sessionManager == null) sessionManager = FindFirstObjectByType<NightSessionManager>();
            if (flagsState == null) flagsState = FindFirstObjectByType<StoryFlagsState>();
            if (dialogueRunner == null) dialogueRunner = FindFirstObjectByType<DialogueRunner>();
        }

        private void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!enableFunctionHotkeys || sessionManager == null) return;

            bool ctrl = IsCtrlHeld();
            bool shift = IsShiftHeld();

            // Ночь 3: Ctrl + F1..F5
            if (ctrl)
            {
                if (WasKeyPressed(KeyCode.F1)) JumpToCall_3_1();
                else if (WasKeyPressed(KeyCode.F2)) JumpToCall_3_3_Shilo();
                else if (WasKeyPressed(KeyCode.F3)) JumpToCall_3_4_FakeKobra();
                else if (WasKeyPressed(KeyCode.F4)) JumpToCall_3_7_Zima();
                else if (WasKeyPressed(KeyCode.F5)) JumpToCall_3_9_BridgeClimax();
                return;
            }

            // Ночь 2: Shift + F1..F6
            if (shift)
            {
                if (WasKeyPressed(KeyCode.F1)) JumpToCall_2_1();
                else if (WasKeyPressed(KeyCode.F2)) JumpToCall_2_3_Topol();
                else if (WasKeyPressed(KeyCode.F3)) JumpToCall_2_4_Zima();
                else if (WasKeyPressed(KeyCode.F4)) JumpToCall_2_8_Skvorets();
                else if (WasKeyPressed(KeyCode.F5)) JumpToCall_2_10_Order();
                else if (WasKeyPressed(KeyCode.F6)) JumpToCall_2_12_Shelling();
                return;
            }

            // Ночь 1: F1–F7
            if (WasKeyPressed(KeyCode.F1)) JumpToCall_1_1();
            else if (WasKeyPressed(KeyCode.F2)) JumpToCall_1_2();
            else if (WasKeyPressed(KeyCode.F3)) JumpToCall_1_3();
            else if (WasKeyPressed(KeyCode.F4)) JumpToCall_1_4();
            else if (WasKeyPressed(KeyCode.F5)) JumpToCall_1_5();
            else if (WasKeyPressed(KeyCode.F6)) JumpToCall_1_6();
            else if (WasKeyPressed(KeyCode.F7)) JumpToCall_1_6_Climax();
            // Ночь 2: F8–F12 + Home
            else if (WasKeyPressed(KeyCode.F8)) JumpToCall_2_1();
            else if (WasKeyPressed(KeyCode.F9)) JumpToCall_2_3_Topol();
            else if (WasKeyPressed(KeyCode.F10)) JumpToCall_2_4_Zima();
            else if (WasKeyPressed(KeyCode.F11)) JumpToCall_2_8_Skvorets();
            else if (WasKeyPressed(KeyCode.F12)) JumpToCall_2_10_Order();
            else if (WasKeyPressed(KeyCode.Home)) JumpToCall_2_12_Shelling();
#endif
        }

        // --- НОЧЬ 1 ---
        [ContextMenu("Ночь 1 / F1: Звонок 1.1 — Берёза")] public void JumpToCall_1_1() => sessionManager?.DebugJumpToCall(0, 0);
        [ContextMenu("Ночь 1 / F2: Звонок 1.2 — Кузница и Кобра")] public void JumpToCall_1_2() => sessionManager?.DebugJumpToCall(0, 1);
        [ContextMenu("Ночь 1 / F3: Звонок 1.3 — Ёж и Гром")] public void JumpToCall_1_3() => sessionManager?.DebugJumpToCall(0, 2);
        [ContextMenu("Ночь 1 / F4: Звонок 1.4 — Шило и Кобра")] public void JumpToCall_1_4() => sessionManager?.DebugJumpToCall(0, 3);
        [ContextMenu("Ночь 1 / F5: Звонок 1.5 — Ромашка и Якорь")] public void JumpToCall_1_5() => sessionManager?.DebugJumpToCall(0, 4);
        [ContextMenu("Ночь 1 / F6: Звонок 1.6 — Берёза (Финал)")] public void JumpToCall_1_6() => sessionManager?.DebugJumpToCall(0, 5);
        [ContextMenu("Ночь 1 / F7: Кульминация гибели «Берёзы»")] public void JumpToCall_1_6_Climax() => sessionManager?.DebugJumpToCall(0, 5, "bereza_climax");

        // --- НОЧЬ 2 ---
        [ContextMenu("Ночь 2 / F8 (Shift+F1): Звонок 2.1 — Сокол-2")] public void JumpToCall_2_1() => sessionManager?.DebugJumpToCall(1, 0);
        [ContextMenu("Ночь 2 / Звонок 2.2 — Кобра и Гром")] public void JumpToCall_2_2() => sessionManager?.DebugJumpToCall(1, 1);
        [ContextMenu("Ночь 2 / F9 (Shift+F2): Звонок 2.3 — Тополь")] public void JumpToCall_2_3_Topol() => sessionManager?.DebugJumpToCall(1, 2);
        [ContextMenu("Ночь 2 / F10 (Shift+F3): Звонок 2.4 — Зима")] public void JumpToCall_2_4_Zima() => sessionManager?.DebugJumpToCall(1, 3);
        [ContextMenu("Ночь 2 / Звонок 2.5 — Сокол-2 (Скворец)")] public void JumpToCall_2_5() => sessionManager?.DebugJumpToCall(1, 4);
        [ContextMenu("Ночь 2 / Звонок 2.6 — Шило (Танки)")] public void JumpToCall_2_6() => sessionManager?.DebugJumpToCall(1, 5);
        [ContextMenu("Ночь 2 / Звонок 2.7 — Сорока")] public void JumpToCall_2_7() => sessionManager?.DebugJumpToCall(1, 6);
        [ContextMenu("Ночь 2 / F11 (Shift+F4): Звонок 2.8 — Скворец")] public void JumpToCall_2_8_Skvorets() => sessionManager?.DebugJumpToCall(1, 7);
        [ContextMenu("Ночь 2 / Звонок 2.9 — Сокол-2 (Адрес)")] public void JumpToCall_2_9() => sessionManager?.DebugJumpToCall(1, 8);
        [ContextMenu("Ночь 2 / F12 (Shift+F5): Звонок 2.10 — Приказ")] public void JumpToCall_2_10_Order() => sessionManager?.DebugJumpToCall(1, 9);
        [ContextMenu("Ночь 2 / Звонок 2.11 — Четыре утра")] public void JumpToCall_2_11() => sessionManager?.DebugJumpToCall(1, 10);
        [ContextMenu("Ночь 2 / Home (Shift+F6): Звонок 2.12 — Удар")] public void JumpToCall_2_12_Shelling() => sessionManager?.DebugJumpToCall(1, 13);

        // --- НОЧЬ 3 ---
        [ContextMenu("Ночь 3 / Ctrl+F1: Звонок 3.1 — Приказ штаба (03:00)")] public void JumpToCall_3_1() => sessionManager?.DebugJumpToCall(2, 0);
        [ContextMenu("Ночь 3 / Звонок 3.2 — Кобра уходит (03:20)")] public void JumpToCall_3_2() => sessionManager?.DebugJumpToCall(2, 1);
        [ContextMenu("Ночь 3 / Ctrl+F2: Звонок 3.3 — Шило под контролем (03:30)")] public void JumpToCall_3_3_Shilo() => sessionManager?.DebugJumpToCall(2, 2);
        [ContextMenu("Ночь 3 / Ctrl+F3: Звонок 3.4 — Лже-Кобра (03:40)")] public void JumpToCall_3_4_FakeKobra() => sessionManager?.DebugJumpToCall(2, 3);
        [ContextMenu("Ночь 3 / Звонок 3.5 — Настоящий Кобра (03:51)")] public void JumpToCall_3_5() => sessionManager?.DebugJumpToCall(2, 4);
        [ContextMenu("Ночь 3 / Звонок 3.6 — Ромашка (04:00)")] public void JumpToCall_3_6() => sessionManager?.DebugJumpToCall(2, 5);
        [ContextMenu("Ночь 3 / Ctrl+F4: Звонок 3.7 — Зима (04:20)")] public void JumpToCall_3_7_Zima() => sessionManager?.DebugJumpToCall(2, 6);
        [ContextMenu("Ночь 3 / Звонок 3.8 — Приказ Кобры + Обстрел 04:36")] public void JumpToCall_3_8() => sessionManager?.DebugJumpToCall(2, 7);
        [ContextMenu("Ночь 3 / Ctrl+F5: Звонок 3.9 — Мост / Кульминация (04:50)")] public void JumpToCall_3_9_BridgeClimax() => sessionManager?.DebugJumpToCall(2, 8);

        // --- БЫСТРАЯ ПРОВЕРКА ВСЕХ 5 КОНЦОВОК (с текущими StoryFlags!) ---
        [ContextMenu("Концовка 1: Маяк горит")] public void TestEnding_MayakBurns() => sessionManager?.DebugTriggerEnding(EndingType.MayakBurns);
        [ContextMenu("Концовка 2: Приказ есть приказ")] public void TestEnding_OrdersAreOrders() => sessionManager?.DebugTriggerEnding(EndingType.OrdersAreOrders);
        [ContextMenu("Концовка 3: Огонь на себя")] public void TestEnding_FireOnMyself() => sessionManager?.DebugTriggerEnding(EndingType.FireOnMyself);
        [ContextMenu("Концовка 4: Тишина")] public void TestEnding_Silence() => sessionManager?.DebugTriggerEnding(EndingType.Silence);
        [ContextMenu("Концовка 5: Чужой голос")] public void TestEnding_ForeignVoice() => sessionManager?.DebugTriggerEnding(EndingType.ForeignVoice);

        // --- УТИЛИТЫ ---
        [ContextMenu("Флаги: выдать доклад Шила (18-В и 18-Б) для теста 2.10")]
        public void DebugGrantShiloTankReport()
        {
            if (flagsState == null) return;
            flagsState.RecordKeyword("sq_18v", "восемнадцать-В");
            flagsState.RecordKeyword("school_18b", "школа — восемнадцать-Б");
            flagsState.SetFlag(StoryFlag.HasShiloTankReport, true);
        }

        [ContextMenu("Озвучка: ExportVoiceScriptList (voice_lines_manifest.txt)")]
        public void ExportManifestFromDebugHelper() => dialogueRunner?.ExportVoiceScriptList();

        private static bool IsCtrlHeld()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed);
#else
            return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
#endif
        }

        private static bool IsShiftHeld()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);
#else
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#endif
        }

        private static bool WasKeyPressed(KeyCode keyCode)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb == null) return false;
            return keyCode switch
            {
                KeyCode.F1 => kb.f1Key.wasPressedThisFrame,
                KeyCode.F2 => kb.f2Key.wasPressedThisFrame,
                KeyCode.F3 => kb.f3Key.wasPressedThisFrame,
                KeyCode.F4 => kb.f4Key.wasPressedThisFrame,
                KeyCode.F5 => kb.f5Key.wasPressedThisFrame,
                KeyCode.F6 => kb.f6Key.wasPressedThisFrame,
                KeyCode.F7 => kb.f7Key.wasPressedThisFrame,
                KeyCode.F8 => kb.f8Key.wasPressedThisFrame,
                KeyCode.F9 => kb.f9Key.wasPressedThisFrame,
                KeyCode.F10 => kb.f10Key.wasPressedThisFrame,
                KeyCode.F11 => kb.f11Key.wasPressedThisFrame,
                KeyCode.F12 => kb.f12Key.wasPressedThisFrame,
                KeyCode.Home => kb.homeKey.wasPressedThisFrame,
                _ => false
            };
#else
            return Input.GetKeyDown(keyCode);
#endif
        }
    }
}
