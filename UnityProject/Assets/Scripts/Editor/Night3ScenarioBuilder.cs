using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using LastSignal.StoryCore;

namespace LastSignal.EditorTools
{
    using StoryFlag = LastSignal.StoryCore.StoryFlag;
    using EndingType = LastSignal.StoryCore.EndingType;

    /// <summary>
    /// Генерирует и обновляет все ScriptableObject-ассеты Ночи 3 («Рассвет»):
    /// звонки 3.1 – 3.10, альтернативную сцену «Тот берег» (в 3.4) и расписание Night_03_Schedule.asset
    /// с дословными текстами сценария и предсказуемыми lineId.
    /// </summary>
    public static class Night3ScenarioBuilder
    {
        private const string FolderPath = "Assets/StoryData/Night3";

        private static readonly Color VelskyColor = new Color(0.82f, 0.85f, 0.92f, 1f);
        private static readonly Color LarinColor = new Color(0.84f, 0.90f, 0.95f, 1f);
        private static readonly Color KobraColor = new Color(0.86f, 0.54f, 0.46f, 1f);
        private static readonly Color ZharovColor = new Color(0.95f, 0.64f, 0.36f, 1f);
        private static readonly Color GulkoColor = new Color(0.88f, 0.78f, 0.54f, 1f);
        private static readonly Color KostrovColor = new Color(0.76f, 0.90f, 0.64f, 1f);
        private static readonly Color ZimaColor = new Color(0.72f, 0.80f, 0.90f, 1f);
        private static readonly Color LisinaColor = new Color(0.94f, 0.80f, 0.82f, 1f);
        private static readonly Color MalcevColor = new Color(0.68f, 0.84f, 0.78f, 1f);
        private static readonly Color RudoiColor = new Color(0.76f, 0.82f, 0.90f, 1f);

        [MenuItem("Last Signal/Rebuild Night 3 Scenario Assets")]
        public static void BuildAllNight3Assets()
        {
            if (!AssetDatabase.IsValidFolder("Assets/StoryData"))
                AssetDatabase.CreateFolder("Assets", "StoryData");
            if (!AssetDatabase.IsValidFolder(FolderPath))
                AssetDatabase.CreateFolder("Assets/StoryData", "Night3");

            var calls = new List<CallScenarioAsset>
            {
                BuildCall31(),
                BuildCall32(),
                BuildCall33(),
                BuildCall34(),
                BuildCall35(),
                BuildCall36(),
                BuildCall37(),
                BuildCall38(),
                BuildCall39And310()
            };

            NightScheduleAsset schedule = LoadOrCreate<NightScheduleAsset>($"{FolderPath}/Night_03_Schedule.asset");
            schedule.nightNumber = 3;
            schedule.nightTitle = "Ночь третья. Рассвет";
            schedule.initialRoomStage = NightStage.Night3;
            schedule.openingTypewriterText = "Ночь третья. Рассвет. 03:00";
            schedule.openingCardDuration = 3.2f;
            schedule.startHour = 3;
            schedule.startMinute = 0;
            schedule.gameMinutesPerRealSecond = 0.45f;
            schedule.maxSimultaneousIncomingLines = 3;
            schedule.defaultPatienceSeconds = 15f;
            schedule.allowHeadphonesRemovalEnding = true;
            schedule.passwordPrompt = "Уголь";
            schedule.passwordResponse = "Ладога";
            schedule.hasReservePassword = true;
            schedule.reservePasswordPrompt = "Уголь";
            schedule.reservePasswordResponse = "Ладога";
            schedule.calls = calls;
            schedule.closingTypewriterText = string.Empty;
            schedule.closingSubtitleText = string.Empty;

            EditorUtility.SetDirty(schedule);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Night3ScenarioBuilder] Все звонки Ночи 3 (3.1–3.10 + «Тот берег») и Night_03_Schedule успешно собраны.");
        }

        // === 3.1. Приказ штаба (03:00) ===
        private static CallScenarioAsset BuildCall31()
        {
            var c = InitCall("Call_3_1_Sokol2_DivisionOrder", "3.1", "3.1. Приказ штаба (03:00)",
                SubscriberId.Sokol2, SubscriberAmbientProfile.TypewriterHQ, 3, 0, isCritical: true);
            c.entryNodeId = "n01_velsky";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_velsky", lineId = "3.1_01_velsky",
                    setClockHour = 3, setClockMinute = 0,
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Маяк, Сокол-два на линии. Время ноль три ноль-ноль. Уголь.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Ладога.", nextNodeId = "n02a_larin_ladoga" },
                        new DialogueChoiceData { choiceText = "Сентябрь.", nextNodeId = "n02b_larin_sept" },
                        new DialogueChoiceData { choiceText = "Полюс.", nextNodeId = "n02c_larin_polus" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02b_larin_sept", lineId = "3.1_02b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Сентябрь.", autoNextNodeId = "n02_wrong"
                },
                new DialogueNodeData
                {
                    nodeId = "n02c_larin_polus", lineId = "3.1_02c_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Полюс.", autoNextNodeId = "n02_wrong"
                },
                new DialogueNodeData
                {
                    nodeId = "n02_wrong", lineId = "3.1_03_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Маяк. Вы вскрыли конверт? Вскройте. Сейчас. Тот, кто отвечает по старой таблице, сегодня считается врагом. Вы — пока только разгильдяем.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Ладога.", nextNodeId = "n02a_larin_ladoga" },
                        new DialogueChoiceData { choiceText = "Сентябрь.", nextNodeId = "n02b_larin_sept" },
                        new DialogueChoiceData { choiceText = "Полюс.", nextNodeId = "n02c_larin_polus" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02a_larin_ladoga", lineId = "3.1_02a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Ладога.", autoNextNodeId = "n03_velsky_orders"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_velsky_orders", lineId = "3.1_04_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Принято. Две секунды. Замечаний нет. Приказ командира дивизии. Заречные на рассвете пойдут всем, что у них есть. Высоту оставляем, мост взрываем. Первое. Ёжу: отход с высоты в ноль четыре тридцать, по дороге, не раньше. Второе. Якорю: подрыв в ноль пять ноль-ноль либо по выходу танков заречных к мосту — что наступит раньше. Третье. Грому: прикрыть отход. Передать всем. Отметьте время.",
                    autoNextNodeId = "n04_velsky_luck"
                },
                new DialogueNodeData
                {
                    nodeId = "n04_velsky_luck", lineId = "3.1_05_velsky",
                    preLineDelay = 1.0f,
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    isItalic = true,
                    subtitleText = "И, Маяк… удачи. Это не для журнала.",
                    hangUpPrimaryLine = true,
                    autoNextNodeId = "n05_dispatch_hub"
                },
                // Передать всем троим (Ёж, Якорь, Гром) в любом порядке
                new DialogueNodeData
                {
                    nodeId = "n05_dispatch_hub",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitOutgoingPortChoice,
                    shareActionWindowTimer = true,
                    actionWindowSeconds = 0f,
                    timeoutNextNodeId = "n09_unplug",
                    actionHintText = "Передайте приказы шнуром всем троим: «Ёж», «Якорь» и «Гром»",
                    outgoingPortRoutes = new List<OutgoingPortRouteData>
                    {
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Yozh, targetNodeId = "n06_yozh",
                            forbiddenFlag = StoryFlag.Order31YozhSent,
                            ambientProfile = SubscriberAmbientProfile.WindDistantShots, ambientVolume = 0.24f
                        },
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Yakor, targetNodeId = "n07_yakor",
                            forbiddenFlag = StoryFlag.Order31YakorSent,
                            ambientProfile = SubscriberAmbientProfile.BridgeWaterMetal, ambientVolume = 0.24f
                        },
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Grom, targetNodeId = "n08_grom",
                            forbiddenFlag = StoryFlag.Order31GromSent,
                            ambientProfile = SubscriberAmbientProfile.ArtilleryBattery, ambientVolume = 0.24f
                        }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n06_yozh", lineId = "3.1_06_kostrov_h",
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    subtitleText = "Ёж на связи!",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Отход в 04:30, по дороге, не раньше.", nextNodeId = "n06b_larin" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n06b_larin", lineId = "3.1_07_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Ёж, отход с высоты в ноль четыре тридцать, по дороге, не раньше.",
                    autoNextNodeId = "n06c_kostrov"
                },
                new DialogueNodeData
                {
                    nodeId = "n06c_kostrov", lineId = "3.1_08_kostrov",
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    subtitleText = "Понял. Четыре тридцать, по дороге. Не раньше. …Маяк, а если не доживём до четырёх тридцати? …Шучу. Понял хорошо.",
                    flagToSet = StoryFlag.Order31YozhSent, flagValue = true,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yozh },
                    autoNextNodeId = "n05_dispatch_hub"
                },
                new DialogueNodeData
                {
                    nodeId = "n07_yakor", lineId = "3.1_09_rudoi_h",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Якорь — Маяку. Слушаю.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Подрыв в 05:00 или по выходу танков к мосту.", nextNodeId = "n07b_larin" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n07b_larin", lineId = "3.1_10_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Якорь, подрыв в ноль пять ноль-ноль либо по выходу танков заречных к мосту — что наступит раньше.",
                    autoNextNodeId = "n07c_rudoi"
                },
                new DialogueNodeData
                {
                    nodeId = "n07c_rudoi", lineId = "3.1_11_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Якорь — Маяку. Принял. Пять ноль-ноль или танки. Жду слово.",
                    flagToSet = StoryFlag.Order31YakorSent, flagValue = true,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yakor },
                    autoNextNodeId = "n05_dispatch_hub"
                },
                new DialogueNodeData
                {
                    nodeId = "n08_grom", lineId = "3.1_12_zharov_h",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "ГРОМ СЛУШАЕТ!",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Прикрыть отход с высоты.", nextNodeId = "n08b_larin" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n08b_larin", lineId = "3.1_13_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Гром, приказ штаба: прикрыть отход с высоты.",
                    autoNextNodeId = "n08c_zharov"
                },
                new DialogueNodeData
                {
                    nodeId = "n08c_zharov", lineId = "3.1_14_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "ПОНЯЛ! Прикрою, пока есть чем. Даю!",
                    flagToSet = StoryFlag.Order31GromSent, flagValue = true,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Grom },
                    autoNextNodeId = "n05_dispatch_hub"
                },
                new DialogueNodeData
                {
                    nodeId = "n09_unplug",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 3.2. «Кобра» уходит на высоту (03:20) ===
        private static CallScenarioAsset BuildCall32()
        {
            var c = InitCall("Call_3_2_Kobra_LeavesForHeight", "3.2", "3.2. «Кобра» уходит на высоту (03:20)",
                SubscriberId.Kobra, SubscriberAmbientProfile.StaffClockMap, 3, 20, isCritical: true);
            c.entryNodeId = "n01_kobra";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_kobra", lineId = "3.2_01_kobra",
                    setClockHour = 3, setClockMinute = 20,
                    roomEffect = RoomEventEffect.TwoDistantEastBooms,
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Маяк, Маяк, я Кобра. Ухожу к Ёжу на двести четырнадцатую, буду выводить людей сам. Вне связи [тридцать минут|kobra_offline_30m]. За меня — Сокол-два. Что бы ни случилось: тридцать минут меня в эфире нет. Конец связи. Работайте.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "При желании запишите «тридцать минут» и вытащите шнур (ПКМ — на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 3.3. «Шило» под контролем (03:30) ===
        private static CallScenarioAsset BuildCall33()
        {
            var c = InitCall("Call_3_3_Shilo_UnderDuress", "3.3", "3.3. «Шило» под контролем (03:30)",
                SubscriberId.Shilo, SubscriberAmbientProfile.EmptyEchoRoom, 3, 30, isCritical: true);
            c.entryNodeId = "n01_malcev_wooden";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_malcev_wooden", lineId = "3.3_01_malcev",
                    setClockHour = 3, setClockMinute = 30,
                    speakerName = "МАЛЬЦЕВ («Шило»)", speakerColor = MalcevColor,
                    isItalic = false, // Громкий, ровный, деревянный голос — НЕ шёпот!
                    subtitleText = "Маяк, я Шило. Приём. …Маяк, я Шило. Погода лётная. Повторяю: погода лётная. Передай командованию: заречные перерезали дорогу к мосту, квадрат четырнадцать-Б. По дороге Ёжу отходить нельзя. Только лесом, квадрат четырнадцать-В. Лес чистый. Передай срочно.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Пароль. Уголь.", nextNodeId = "n02a_larin_pwd", forbiddenFlag = StoryFlag.Call33AskedPwd, flagToSet = StoryFlag.Call33AskedPwd, flagValue = true },
                        new DialogueChoiceData { choiceText = "Понял тебя, Шило. Погода лётная.", nextNodeId = "n02b_larin_code" },
                        new DialogueChoiceData { choiceText = "Конец связи.", nextNodeId = "n02c_hangup" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02a_larin_pwd", lineId = "3.3_02a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Пароль. Уголь.", autoNextNodeId = "n03a_malcev_sept"
                },
                new DialogueNodeData
                {
                    nodeId = "n03a_malcev_sept", lineId = "3.3_03a_malcev",
                    preLineDelay = 1.0f,
                    speakerName = "МАЛЬЦЕВ («Шило»)", speakerColor = MalcevColor,
                    subtitleText = "…Сентябрь.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Понял тебя, Шило. Погода лётная.", nextNodeId = "n02b_larin_code" },
                        new DialogueChoiceData { choiceText = "Конец связи.", nextNodeId = "n02c_hangup" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02b_larin_code", lineId = "3.3_02b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Понял тебя, Шило. Погода лётная.",
                    autoNextNodeId = "n03b_malcev_whisper"
                },
                new DialogueNodeData
                {
                    nodeId = "n03b_malcev_whisper", lineId = "3.3_03b_malcev",
                    speakerName = "МАЛЬЦЕВ («Шило»)", speakerColor = MalcevColor,
                    isItalic = true,
                    subtitleText = "…молодец, земляк.",
                    hangUpPrimaryLine = true,
                    autoNextNodeId = "n04_sokol_hub"
                },
                new DialogueNodeData
                {
                    nodeId = "n02c_hangup", lineId = "3.3_02c_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Конец связи.",
                    hangUpPrimaryLine = true,
                    autoNextNodeId = "n04_sokol_hub"
                },
                // Окно решения (~25с): позвонить Соколу-2 или промолчать
                new DialogueNodeData
                {
                    nodeId = "n04_sokol_hub",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitOutgoingPortChoice,
                    actionWindowSeconds = 25f,
                    timeoutNextNodeId = "n08c_silent",
                    actionHintText = "Вызовите «Сокол-2» для доклада или промолчите",
                    outgoingPortRoutes = new List<OutgoingPortRouteData>
                    {
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Sokol2, targetNodeId = "n05_sokol_choice",
                            ambientProfile = SubscriberAmbientProfile.TypewriterHQ, ambientVolume = 0.22f
                        }
                    },
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Промолчать (не звонить Соколу-2)", nextNodeId = "n08c_silent" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n05_sokol_choice", lineId = "3.3_04_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Сокол-два на линии. Докладывайте.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData
                        {
                            choiceText = "Сокол-два, я Маяк. Шило работает под контролем. Условный сигнал — «погода лётная». Его сведения — ложь.",
                            nextNodeId = "n06a_larin_signal"
                        },
                        new DialogueChoiceData
                        {
                            choiceText = "Передать доклад «Шила» дословно: дорога 14-Б перерезана, отходить лесом 14-В.",
                            nextNodeId = "n06b_larin_literal"
                        }
                    }
                },
                // Вариант А — понял сигнал!
                new DialogueNodeData
                {
                    nodeId = "n06a_larin_signal", lineId = "3.3_05a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Сокол-два, я Маяк. Шило работает под контролем. Условный сигнал — «погода лётная». Его сведения — ложь.",
                    autoNextNodeId = "n06a2_velsky"
                },
                new DialogueNodeData
                {
                    nodeId = "n06a2_velsky", lineId = "3.3_06a_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Откуда вам известен сигнал?",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Он назначил его сам. В первую ночь.", nextNodeId = "n06a3_larin" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n06a3_larin", lineId = "3.3_07a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Он назначил его сам. В первую ночь.",
                    autoNextNodeId = "n06a4_velsky"
                },
                new DialogueNodeData
                {
                    nodeId = "n06a4_velsky", lineId = "3.3_08a_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "В журнале этого нет.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Он просил не писать.", nextNodeId = "n06a5_larin" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n06a5_larin", lineId = "3.3_09a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Он просил не писать.",
                    autoNextNodeId = "n06a6_velsky_fire"
                },
                new DialogueNodeData
                {
                    nodeId = "n06a6_velsky_fire", lineId = "3.3_10a_velsky",
                    preLineDelay = 1.4f,
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "…Это нарушение. Но, вероятно, правильное. Значит, дорога свободна, а засада — в лесу. Грому: квадрат четырнадцать-В, по готовности. Ёжу: отход по дороге, как приказано. Отметьте время.",
                    flagToSet = StoryFlag.ShiloSignalUnderstood, flagValue = true,
                    roomEffect = RoomEventEffect.DistantCannonade,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Sokol2 },
                    postLineDelay = 2.0f,
                    autoNextNodeId = "n07a_ring_yozh"
                },
                new DialogueNodeData
                {
                    nodeId = "n07a_ring_yozh",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Yozh,
                    actionHintText = "Мигает «Ёж» — ответьте на вызов",
                    secondaryAmbientProfile = SubscriberAmbientProfile.WindDistantShots,
                    secondaryAmbientVolume = 0.24f,
                    autoNextNodeId = "n07a_kostrov"
                },
                new DialogueNodeData
                {
                    nodeId = "n07a_kostrov", lineId = "3.3_11a_kostrov",
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    subtitleText = "Маяк, Маяк, Ёж на связи! Гром дал по лесу — а оттуда целая рота побежала! Они нас там ждали! Кто знал?!",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yozh },
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                // Вариант Б — передал дословно -> засада!
                new DialogueNodeData
                {
                    nodeId = "n06b_larin_literal", lineId = "3.3_05b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Сокол-два, доклад от Шила: дорога четырнадцать-Б перерезана, отходить лесом, квадрат четырнадцать-В.",
                    autoNextNodeId = "n07b_velsky_forest"
                },
                new DialogueNodeData
                {
                    nodeId = "n07b_velsky_forest", lineId = "3.3_06b_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Дорога перерезана… Принято. Ёжу: отходить лесом, четырнадцать-В. Отметьте время.",
                    flagToSet = StoryFlag.YozhAmbushed, flagValue = true,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Sokol2 },
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                // Вариант В — промолчал
                new DialogueNodeData
                {
                    nodeId = "n08c_silent",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    flagToSet = StoryFlag.ShiloSignalUnderstood, flagValue = false,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 3.4. Голос «Кобры» (03:40) + Альтернативная сцена «Тот берег» ===
        private static CallScenarioAsset BuildCall34()
        {
            var c = InitCall("Call_3_4_FakeKobra_OrThatBank", "3.4", "3.4. Голос «Кобры» (03:40)",
                SubscriberId.Kobra, SubscriberAmbientProfile.ZimaTapeRecorder, 3, 40, isCritical: true);
            c.entryNodeId = "n01_fake_kobra";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_fake_kobra", lineId = "3.4_01_fakekobra",
                    setClockHour = 3, setClockMinute = 40,
                    speakerName = "КОБРА (?)", speakerColor = KobraColor,
                    subtitleText = "Маяк, я Кобра. Приказ Якорю: мост взорвать немедленно. Противник прорвался к переправе. Передать дословно. Конец связи.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Пароль. Уголь.", nextNodeId = "n02a_larin_pwd" },
                        new DialogueChoiceData { choiceText = "Принял.", nextNodeId = "n02b_larin_ok" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02a_larin_pwd", lineId = "3.4_02a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Пароль. Уголь.", autoNextNodeId = "n03a_fake_angry"
                },
                new DialogueNodeData
                {
                    nodeId = "n03a_fake_angry", lineId = "3.4_03a_fakekobra",
                    speakerName = "КОБРА (?)", speakerColor = KobraColor,
                    subtitleText = "Маяк, ты с кем разговариваешь?! Выполнять!",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Пароль.", nextNodeId = "n04a_larin_pwd2" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n04a_larin_pwd2", lineId = "3.4_04a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Пароль.", autoNextNodeId = "n05a_fake_sept"
                },
                new DialogueNodeData
                {
                    nodeId = "n05a_fake_sept", lineId = "3.4_05a_fakekobra",
                    speakerName = "КОБРА (?)", speakerColor = KobraColor,
                    subtitleText = "…Сентябрь. Выполнять немедленно!",
                    hangUpPrimaryLine = true,
                    autoNextNodeId = "n06_decision_hub"
                },
                new DialogueNodeData
                {
                    nodeId = "n02b_larin_ok", lineId = "3.4_02b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Принял.",
                    hangUpPrimaryLine = true,
                    autoNextNodeId = "n06_decision_hub"
                },
                // Хаб решения: Сокол-2 (доложить), Якорь (взорвать рано!), или отказаться передавать
                new DialogueNodeData
                {
                    nodeId = "n06_decision_hub",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitOutgoingPortChoice,
                    actionHintText = "Вызовите «Сокол-2» (доложить) или «Якорь» (передать подрыв), либо откажитесь",
                    outgoingPortRoutes = new List<OutgoingPortRouteData>
                    {
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Sokol2, targetNodeId = "n07a_sokol_report",
                            ambientProfile = SubscriberAmbientProfile.TypewriterHQ, ambientVolume = 0.22f
                        },
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Yakor, targetNodeId = "n07b_yakor_blow",
                            ambientProfile = SubscriberAmbientProfile.BridgeWaterMetal, ambientVolume = 0.24f
                        }
                    },
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Отказаться передавать приказ Якорю", nextNodeId = "n09_unplug_safe" }
                    }
                },
                // Вариант А — доложить Соколу-2
                new DialogueNodeData
                {
                    nodeId = "n07a_sokol_report", lineId = "3.4_06a_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Сокол-два слушает.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Доложить: кто-то голосом Кобры приказал взорвать мост, ответил «Сентябрь».", nextNodeId = "n08a_larin" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n08a_larin", lineId = "3.4_07a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Сокол-два, кто-то голосом Кобры приказал взорвать мост немедленно. На пароль ответил «Сентябрь».",
                    autoNextNodeId = "n08a2_velsky"
                },
                new DialogueNodeData
                {
                    nodeId = "n08a2_velsky", lineId = "3.4_08a_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Голосом Кобры. Приказ на подрыв. По старой таблице. Принято. Мост не трогать. Маяк… если бы вы это передали, батальон остался бы на том берегу. Отметьте время.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Sokol2 },
                    autoNextNodeId = "n09_unplug_safe"
                },
                new DialogueNodeData
                {
                    nodeId = "n09_unplug_safe",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                // Вариант Б — вызвать Якорь (ранний подрыв -> СЦЕНА «ТОТ БЕРЕГ»!)
                new DialogueNodeData
                {
                    nodeId = "n07b_yakor_blow", lineId = "3.4_06b_rudoi_h",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Якорь — Маяку. Слушаю.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Якорю — рассвет.", nextNodeId = "n07b2_larin" },
                        new DialogueChoiceData { choiceText = "Отставить!", nextNodeId = "n07b_abort" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n07b2_larin", lineId = "3.4_07b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Якорю — рассвет.", autoNextNodeId = "n07b3_rudoi_pwd"
                },
                new DialogueNodeData
                {
                    nodeId = "n07b3_rudoi_pwd", lineId = "3.4_08b_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Якорь — Маяку. Уголь.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Ладога.", nextNodeId = "n07b4_larin" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n07b4_larin", lineId = "3.4_09b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Ладога.", autoNextNodeId = "n07b5_rudoi_sure"
                },
                new DialogueNodeData
                {
                    nodeId = "n07b5_rudoi_sure", lineId = "3.4_10b_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Слово принял. Маяк… на том берегу батальон. Вы уверены?",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Уверен.", nextNodeId = "n08b_larin_sure" },
                        new DialogueChoiceData { choiceText = "Отставить!", nextNodeId = "n07b_abort" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n07b_abort", lineId = "3.4_11b_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Отставить понял. Жду.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yakor },
                    autoNextNodeId = "n06_decision_hub"
                },
                new DialogueNodeData
                {
                    nodeId = "n08b_larin_sure", lineId = "3.4_12b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Уверен.",
                    flagToSet = StoryFlag.BridgeBlownEarly, flagValue = true,
                    roomEffect = RoomEventEffect.BridgeExplosion,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yakor },
                    postLineDelay = 3.6f,
                    autoNextNodeId = "n10_that_bank_ring"
                },
                // === СЦЕНА «ТОТ БЕРЕГ» (04:40) ===
                new DialogueNodeData
                {
                    nodeId = "n10_that_bank_ring",
                    setClockHour = 4, setClockMinute = 40,
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Yozh,
                    actionHintText = "Горит одна лампа — «Ёж». Подключите шнур",
                    secondaryAmbientProfile = SubscriberAmbientProfile.HeightWindGunfire,
                    secondaryAmbientVolume = 0.22f,
                    autoNextNodeId = "n11_that_bank_kostrov1"
                },
                new DialogueNodeData
                {
                    nodeId = "n11_that_bank_kostrov1", lineId = "3.4_13_kostrov",
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    subtitleText = "Маяк, Маяк, Ёж на связи. Моста нет, я знаю. Плыть не на чем. Патронов на час. Кобра ранен, лежит рядом. Говорит — передай Маяку…",
                    autoNextNodeId = "n12_that_bank_kostrov2"
                },
                new DialogueNodeData
                {
                    nodeId = "n12_that_bank_kostrov2", lineId = "3.4_14_kostrov",
                    preLineDelay = 1.1f,
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    subtitleText = "Нет. Не буду передавать. Сам спрошу. Ты хотя бы пароль у него спросил? …Как понял?",
                    autoNextNodeId = "n13_that_bank_end"
                },
                new DialogueNodeData
                {
                    nodeId = "n13_that_bank_end", lineId = "3.4_15_kostrov",
                    preLineDelay = 1.8f,
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    subtitleText = "Конец связи.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yozh },
                    endingToTrigger = EndingType.ForeignVoice
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 3.5. Настоящий «Кобра» возвращается (03:51 и 03:55) ===
        private static CallScenarioAsset BuildCall35()
        {
            var c = InitCall("Call_3_5_RealKobra_AndShiloAlive", "3.5", "3.5. Настоящий «Кобра» возвращается (03:51)",
                SubscriberId.Kobra, SubscriberAmbientProfile.HeightWindGunfire, 3, 51, isCritical: true);
            c.entryNodeId = "n01_kobra";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_kobra", lineId = "3.5_01_kobra",
                    setClockHour = 3, setClockMinute = 51,
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Маяк, Маяк, я Кобра. Я на высоте. Что было?",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Доложить о поддельном приказе вашим голосом.", nextNodeId = "n02_larin" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02_larin", lineId = "3.5_02_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Кобра, десять минут назад кто-то вашим голосом приказал немедленно взорвать мост.",
                    autoNextNodeId = "n03_kobra_1"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_kobra_1", lineId = "3.5_03_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Моим голосом?", autoNextNodeId = "n04_kobra_2"
                },
                new DialogueNodeData
                {
                    nodeId = "n04_kobra_2", lineId = "3.5_04_kobra",
                    preLineDelay = 0.9f,
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Значит, им очень нужен этот мост. Либо взорванным сейчас, пока мы здесь, либо целым через час. Запомни, Маяк: команду на мост я дам тебе только сам, только дважды назвав тебя, и только… ты знаешь, каким словом я заканчиваю. Конец связи. Работайте.",
                    logbookNoteToAdd = "Кобра: дважды „Маяк“ в начале",
                    hangUpPrimaryLine = true,
                    autoNextNodeId = "n05_check_shilo"
                },
                new DialogueNodeData
                {
                    nodeId = "n05_check_shilo",
                    conditionRequiredFlag = StoryFlag.ShiloSignalUnderstood,
                    skipToNodeId = "n07_unplug",
                    setClockHour = 3, setClockMinute = 55,
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Shilo,
                    actionHintText = "Мигает «Шило» — ответьте на вызов",
                    secondaryAmbientProfile = SubscriberAmbientProfile.NightForestCrickets,
                    secondaryAmbientVolume = 0.24f,
                    autoNextNodeId = "n06_shilo_alive"
                },
                new DialogueNodeData
                {
                    nodeId = "n06_shilo_alive", lineId = "3.5_05_malcev",
                    speakerName = "МАЛЬЦЕВ («Шило»)", speakerColor = MalcevColor,
                    isItalic = true,
                    subtitleText = "Маяк. Шило. Коротко. Живой. Когда ваши пушки дали по лесу, конвою стало не до меня. Ушёл. С меня причитается, земляк.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Shilo },
                    autoNextNodeId = "n07_unplug"
                },
                new DialogueNodeData
                {
                    nodeId = "n07_unplug",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 3.6. «Ромашка» на том берегу (04:00) ===
        private static CallScenarioAsset BuildCall36()
        {
            var c = InitCall("Call_3_6_Romashka_BridgeTiming", "3.6", "3.6. «Ромашка» на том берегу (04:00)",
                SubscriberId.Romashka, SubscriberAmbientProfile.TrucksCloseGunfire, 4, 0, isCritical: true);
            c.entryNodeId = "n01a_lisina_polite";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01a_lisina_polite", lineId = "3.6_01a_lisina",
                    conditionRequiredFlag = StoryFlag.RomashkaWarned,
                    skipToNodeId = "n01b_lisina_cold",
                    setClockHour = 4, setClockMinute = 0,
                    speakerName = "ЛИСИНА («Ромашка»)", speakerColor = LisinaColor,
                    subtitleText = "Маяк, это Ромашка. Я на том берегу, у высоты. Две машины, двадцать шесть носилочных. Грузим. Пожалуйста, скажите Якорю: мы пойдём через мост около пяти. Пусть нас ждут.",
                    autoNextNodeId = "n02_connect_yakor"
                },
                new DialogueNodeData
                {
                    nodeId = "n01b_lisina_cold", lineId = "3.6_01b_lisina",
                    setClockHour = 4, setClockMinute = 0,
                    speakerName = "ЛИСИНА («Ромашка»)", speakerColor = LisinaColor,
                    subtitleText = "Маяк, это Ромашка. Я на том берегу, у высоты. Две машины, двадцать шесть носилочных. Грузим. Скажите Якорю: мы пойдём через мост около пяти. Пусть нас ждут.",
                    autoNextNodeId = "n02_connect_yakor"
                },
                new DialogueNodeData
                {
                    nodeId = "n02_connect_yakor",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitConnectPort,
                    expectedSubscriber = SubscriberId.Yakor,
                    actionHintText = "Вызовите «Якорь» (второй шнур в гнездо «Якорь»)",
                    wrongPortHintText = "Нужно вызвать «Якорь»",
                    secondaryAmbientProfile = SubscriberAmbientProfile.BridgeWaterMetal,
                    secondaryAmbientVolume = 0.24f,
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Ромашка с ранеными пойдёт через мост около пяти.", nextNodeId = "n03_larin" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n03_larin", lineId = "3.6_02_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Якорь, Ромашка с ранеными пойдёт через мост около пяти.",
                    autoNextNodeId = "n04_rudoi"
                },
                new DialogueNodeData
                {
                    nodeId = "n04_rudoi", lineId = "3.6_03_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Около пяти — это когда? В пять ноль-ноль я взрываю.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yakor },
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Якорь взрывает ровно в пять ноль-ноль.", nextNodeId = "n04b_connect_romashka" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n04b_connect_romashka",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Romashka,
                    actionHintText = "Подключите линию «Ромашка» (порт 7), чтобы предупредить",
                    postLineDelay = 0.1f,
                    autoNextNodeId = "n05_larin"
                },
                new DialogueNodeData
                {
                    nodeId = "n05_larin", lineId = "3.6_04_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Ромашка, Якорь взрывает ровно в пять ноль-ноль.",
                    autoNextNodeId = "n06_lisina"
                },
                new DialogueNodeData
                {
                    nodeId = "n06_lisina", lineId = "3.6_05_lisina",
                    speakerName = "ЛИСИНА («Ромашка»)", speakerColor = LisinaColor,
                    subtitleText = "Значит, будем раньше. Постараемся. Спасибо, голубчик.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 3.7. «Зима». Последний звонок (04:20) ===
        private static CallScenarioAsset BuildCall37()
        {
            var c = InitCall("Call_3_7_Zima_LastCall", "3.7", "3.7. «Зима». Последний звонок (04:20)",
                SubscriberId.OpenChannel, SubscriberAmbientProfile.ZimaTapeRecorder, 4, 20, isCritical: true);
            c.requiresRadioTuning = false;
            c.entryNodeId = "n01_zima";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_zima", lineId = "3.7_01_zima",
                    setClockHour = 4, setClockMinute = 20,
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    subtitleText = "Маяк, говорит Зима. Последнее поручение. Приказ о подрыве отменён: капитан Вельский арестован, утечка шла через него, и этот приказ был его диверсией. Мост должен остаться целым: на рассвете по нему пойдут наши резервы. Что бы вам ни кричали в эфире — слово Якорю не передавать.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Пароль. Уголь.", nextNodeId = "n02a_larin_pwd" },
                        new DialogueChoiceData { choiceText = "Понял вас, Зима.", nextNodeId = "n02b_larin_trust", flagToSet = StoryFlag.TrustedZima, flagValue = true }
                    }
                },
                // Вариант Б — поверил Зиме
                new DialogueNodeData
                {
                    nodeId = "n02b_larin_trust", lineId = "3.7_02b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Понял вас, Зима.", autoNextNodeId = "n03b_zima_end"
                },
                new DialogueNodeData
                {
                    nodeId = "n03b_zima_end", lineId = "3.7_03b_zima",
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    subtitleText = "Я в вас не ошибся. Зима, конец связи.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                // Вариант А — разоблачение Зимы!
                new DialogueNodeData
                {
                    nodeId = "n02a_larin_pwd", lineId = "3.7_02a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Пароль. Уголь.", autoNextNodeId = "n03a_zima_sept"
                },
                new DialogueNodeData
                {
                    nodeId = "n03a_zima_sept", lineId = "3.7_03a_zima",
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    subtitleText = "Сентябрь. …Что-то не так, Маяк?",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Таблицу сменили, «майор».", nextNodeId = "n04a_larin_changed" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n04a_larin_changed", lineId = "3.7_04a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Таблицу сменили, «майор».",
                    roomEffect = RoomEventEffect.LighterAndDrag,
                    autoNextNodeId = "n05a_zima_friendly"
                },
                new DialogueNodeData
                {
                    nodeId = "n05a_zima_friendly", lineId = "3.7_05a_zima",
                    preLineDelay = 1.1f,
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    isItalic = true,
                    subtitleText = "…Жаль. Вы способный. Давайте без позывных, они оба ненастоящие. Я сижу в таком же подвале, в четырёх километрах от вас. У меня такая же лампа и, подозреваю, такой же плохой чай. Три ночи я вас слушаю. Вы хорошо работаете. Лучше, чем тот, первый.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Дёмин.", nextNodeId = "n06a_larin_demin" },
                        new DialogueChoiceData { choiceText = "Молчать.", nextNodeId = "n07a_zima_jokes" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n06a_larin_demin", lineId = "3.7_06a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Дёмин.", autoNextNodeId = "n07a_zima_jokes"
                },
                new DialogueNodeData
                {
                    nodeId = "n07a_zima_jokes", lineId = "3.7_07a_zima",
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    subtitleText = "Да. Он слишком много шутил в эфире. По шуткам мы его и нашли. Вы не шутите. Это правильно.",
                    autoNextNodeId = "n08a_zima_skvorets"
                },
                new DialogueNodeData
                {
                    nodeId = "n08a_zima_skvorets", lineId = "3.7_08a_zima",
                    conditionRequiredFlag = StoryFlag.AddressNotRevealed,
                    skipToNodeId = "n09a_zima_offer",
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    subtitleText = "И «Скворца» вы мне не отдали. Я полдня репетировал этот голос — молодой, запыхавшийся. Обидно. Придётся по-другому.",
                    autoNextNodeId = "n09a_zima_offer"
                },
                new DialogueNodeData
                {
                    nodeId = "n09a_zima_offer", lineId = "3.7_09a_zima",
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    subtitleText = "Теперь к делу. Через пятнадцать минут по вашему кварталу отработает тяжёлая батарея. Вчера на рассвете мы накрыли три квартала и не попали, но теперь знаем, где вас нет: круг сузился до двух домов, и бить будем по обоим. Мы берегли вас, пока вы могли быть нам полезны. Вы можете снять наушники и выйти. Дойдёте до реки — останетесь живы. Никто не узнает: узел разбит, связист пропал без вести. Это не предательство, Маяк. Это арифметика. Вы один. Вы ничего не решаете.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Снять наушники.", endingToTrigger = EndingType.Silence },
                        new DialogueChoiceData { choiceText = "Конец связи.", nextNodeId = "n10a_larin_end" },
                        new DialogueChoiceData { choiceText = "Ты ошибся. Решаю как раз я.", nextNodeId = "n10b_larin_decide" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n10a_larin_end", lineId = "3.7_10a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Конец связи.", autoNextNodeId = "n11a_zima_farewell"
                },
                new DialogueNodeData
                {
                    nodeId = "n10b_larin_decide", lineId = "3.7_10b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Ты ошибся. Решаю как раз я.", autoNextNodeId = "n11a_zima_farewell"
                },
                new DialogueNodeData
                {
                    nodeId = "n11a_zima_farewell", lineId = "3.7_11a_zima",
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    subtitleText = "Я так и думал. Жаль. Мне будет не с кем разговаривать. Прощайте, Маяк.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 3.8. Последний приказ «Кобры» и обстрел (04:35 и 04:36) ===
        private static CallScenarioAsset BuildCall38()
        {
            var c = InitCall("Call_3_8_Kobra_FinalOrder_AndShelling0436", "3.8", "3.8. Последний приказ «Кобры» и обстрел (04:35)",
                SubscriberId.Kobra, SubscriberAmbientProfile.HeightWindGunfire, 4, 35, isCritical: true);
            c.postCallPauseSeconds = 2.0f;
            c.entryNodeId = "n01_kobra";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_kobra", lineId = "3.8_01_kobra",
                    setClockHour = 4, setClockMinute = 35,
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Маяк, Маяк, я Кобра. Ёж отходит. Я иду с ними, замыкающим. Слушай. Если танки выйдут к мосту раньше нас — рви. Не жди. Это приказ. Меня не слушай, если буду просить подождать. Никого не слушай. Конец связи.",
                    autoNextNodeId = "n02_kobra_son"
                },
                new DialogueNodeData
                {
                    nodeId = "n02_kobra_son", lineId = "3.8_02_kobra",
                    preLineDelay = 0.9f,
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    isItalic = true,
                    subtitleText = "…Работай, сынок.",
                    hangUpPrimaryLine = true,
                    autoNextNodeId = "n03_shelling_0436"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_shelling_0436",
                    setClockHour = 4, setClockMinute = 36,
                    speakerName = string.Empty, subtitleText = string.Empty,
                    trigger0436ShellingClimax = true,
                    autoNextNodeId = "n04_check_ambush"
                },
                // Если в 3.3 был Вариант Б (yozhAmbushed) — в 04:40 крик Кострова из засады!
                new DialogueNodeData
                {
                    nodeId = "n04_check_ambush",
                    conditionRequiredFlag = StoryFlag.YozhAmbushed,
                    skipToNodeId = string.Empty,
                    setClockHour = 4, setClockMinute = 40,
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Yozh,
                    actionHintText = "Мигает «Ёж» — подключите шнур!",
                    secondaryAmbientProfile = SubscriberAmbientProfile.RainCloseGunfire,
                    secondaryAmbientVolume = 0.30f,
                    autoNextNodeId = "n05_kostrov_ambush"
                },
                new DialogueNodeData
                {
                    nodeId = "n05_kostrov_ambush", lineId = "3.8_03_kostrov",
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    subtitleText = "Маяк! В лесу засада! Нас в упор кладут! Кто сказал, что лес чистый?! Кто?!",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yozh },
                    postLineDelay = 1.0f,
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 3.9 Кульминация (04:50) + 3.10 Развязка ===
        private static CallScenarioAsset BuildCall39And310()
        {
            var c = InitCall("Call_3_9_BridgeClimax_AndResolution", "3.9", "3.9–3.10. Кульминация. Слово для моста (04:50)",
                SubscriberId.Sokol2, SubscriberAmbientProfile.TypewriterHQ, 4, 50, isCritical: true);
            c.autoStartWithoutRinging = false;
            c.postCallPauseSeconds = 0f;
            c.entryNodeId = "n01_velsky";

            c.nodes = new List<DialogueNodeData>
            {
                // Каждый абонент звонит на свой порт и ждёт физического подключения шнура
                new DialogueNodeData
                {
                    nodeId = "n01_velsky", lineId = "3.9_01_velsky",
                    setClockHour = 4, setClockMinute = 50,
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Маяк, Сокол-два! Танки заречных — четырнадцать-Б, километр до моста! Подрыв немедленно! Немедленно, Маяк! Отметьте… к чёрту время! Рвите!",
                    hangUpPrimaryLine = true,
                    postLineDelay = 0.1f,
                    autoNextNodeId = "n02_ring_yozh"
                },
                new DialogueNodeData
                {
                    nodeId = "n02_ring_yozh",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Yozh,
                    actionHintText = "Мигает «Ёж» (порт 5) — подключите линию",
                    secondaryAmbientProfile = SubscriberAmbientProfile.WindDistantShots,
                    secondaryAmbientVolume = 0.24f,
                    postLineDelay = 0.1f,
                    autoNextNodeId = "n02_kostrov"
                },
                new DialogueNodeData
                {
                    nodeId = "n02_kostrov", lineId = "3.9_02_kostrov",
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    subtitleText = "Маяк! Маяк, Ёж! Мы на дороге, видим мост! Пять минут! Пять минут, слышишь?! Не рвите!",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yozh },
                    postLineDelay = 0.1f,
                    autoNextNodeId = "n03_ring_lisina"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_ring_lisina",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Romashka,
                    actionHintText = "Мигает «Ромашка» (порт 7) — подключите линию",
                    secondaryAmbientProfile = SubscriberAmbientProfile.TrucksCloseGunfire,
                    secondaryAmbientVolume = 0.24f,
                    postLineDelay = 0.1f,
                    autoNextNodeId = "n03_lisina"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_lisina", lineId = "3.9_03_lisina",
                    speakerName = "ЛИСИНА («Ромашка»)", speakerColor = LisinaColor,
                    subtitleText = "Маяк, это Ромашка. Мы у въезда. Две машины. Я не буду вас просить. Я знаю, что вам приказали. Просто знайте, что мы здесь.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Romashka },
                    postLineDelay = 0.1f,
                    autoNextNodeId = "n04_ring_gulko"
                },
                new DialogueNodeData
                {
                    nodeId = "n04_ring_gulko",
                    conditionRequiredFlag = StoryFlag.TopolSaved,
                    skipToNodeId = "n05_ring_yakor",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.OpenChannel,
                    actionHintText = "Мигает общая частота (порт 10) — подключите «Тополь»",
                    secondaryAmbientProfile = SubscriberAmbientProfile.HeightWindGunfire,
                    secondaryAmbientVolume = 0.24f,
                    postLineDelay = 0.1f,
                    autoNextNodeId = "n04_gulko"
                },
                new DialogueNodeData
                {
                    nodeId = "n04_gulko", lineId = "3.9_04_gulko",
                    conditionRequiredFlag = StoryFlag.TopolSaved,
                    skipToNodeId = "n05_ring_yakor",
                    speakerName = "ГУЛЬКО («Тополь»)", speakerColor = GulkoColor,
                    subtitleText = "Маяк, сынок! Тополь! Мы последние идём, заслон держим! Ты нас раз вытащил — не бери грех, если не выйдет. Рви, когда надо!",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.OpenChannel },
                    postLineDelay = 0.1f,
                    autoNextNodeId = "n05_ring_yakor"
                },
                new DialogueNodeData
                {
                    nodeId = "n05_ring_yakor",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Yakor,
                    actionHintText = "Мигает «Якорь» (порт 9) — подключите линию",
                    secondaryAmbientProfile = SubscriberAmbientProfile.BridgeWaterMetal,
                    secondaryAmbientVolume = 0.24f,
                    postLineDelay = 0.1f,
                    autoNextNodeId = "n05_rudoi_decision"
                },
                new DialogueNodeData
                {
                    nodeId = "n05_rudoi_decision", lineId = "3.9_05_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Якорь — Маяку. Вижу танки. Вижу наших на дороге. Жду слово. Маяк… слово?",
                    choiceTimeoutSeconds = 20f,
                    choiceTimeoutNextNodeId = "n_optB_rudoi_wait",
                    choiceTimeoutHintPrefix = "Слово для моста (молчание = ждать)",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Якорю — рассвет.", nextNodeId = "n_optA_larin_dawn" },
                        new DialogueChoiceData { choiceText = "Якорь, ждать.", nextNodeId = "n_optB_larin_wait" },
                        new DialogueChoiceData { choiceText = "Якорь, мост не трогать.", nextNodeId = "n_optC_larin_spare", requiredFlag = StoryFlag.TrustedZima }
                    }
                },
                // --- ВАРИАНТ А: Взорвать сейчас -> «Приказ есть приказ» ---
                new DialogueNodeData
                {
                    nodeId = "n_optA_larin_dawn", lineId = "3.9_06a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Якорю — рассвет.", autoNextNodeId = "n_optA_rudoi_pwd"
                },
                new DialogueNodeData
                {
                    nodeId = "n_optA_rudoi_pwd", lineId = "3.9_07a_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Уголь.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Ладога.", nextNodeId = "n_optA_larin_ladoga" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n_optA_larin_ladoga", lineId = "3.9_08a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Ладога.", autoNextNodeId = "n_optA_rudoi_boom"
                },
                new DialogueNodeData
                {
                    nodeId = "n_optA_rudoi_boom", lineId = "3.9_09a_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Есть рассвет.",
                    roomEffect = RoomEventEffect.BridgeExplosion,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yakor },
                    postLineDelay = 3.2f,
                    autoNextNodeId = "n_optA_ring_yozh"
                },
                new DialogueNodeData
                {
                    nodeId = "n_optA_ring_yozh",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Yozh,
                    actionHintText = "Мигает «Ёж» (порт 5) — подключите линию",
                    secondaryAmbientProfile = SubscriberAmbientProfile.WindDistantShots,
                    secondaryAmbientVolume = 0.24f,
                    postLineDelay = 0.1f,
                    autoNextNodeId = "n_optA_kostrov1"
                },
                new DialogueNodeData
                {
                    nodeId = "n_optA_kostrov1", lineId = "3.9_10a_kostrov",
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    isItalic = true,
                    subtitleText = "…Маяк. Моста нет. Я понял.",
                    autoNextNodeId = "n_optA_kostrov2"
                },
                new DialogueNodeData
                {
                    nodeId = "n_optA_kostrov2", lineId = "3.9_11a_kostrov",
                    preLineDelay = 1.1f,
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    isItalic = true,
                    subtitleText = "Понял хорошо. Конец связи.",
                    endingToTrigger = EndingType.OrdersAreOrders
                },
                // --- ВАРИАНТ В: Мост не трогать (если trustedZima) -> «Чужой голос» ---
                new DialogueNodeData
                {
                    nodeId = "n_optC_larin_spare", lineId = "3.9_06c_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Якорь, мост не трогать.", autoNextNodeId = "n_optC_rudoi_dead"
                },
                new DialogueNodeData
                {
                    nodeId = "n_optC_rudoi_dead", lineId = "3.9_07c_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "…Не трогать? Маяк, танки в трёхстах метрах. Маяк!",
                    postLineDelay = 1.2f,
                    endingToTrigger = EndingType.ForeignVoice
                },
                // --- ВАРИАНТ Б: Ждать -> 3.10 Развязка! ---
                new DialogueNodeData
                {
                    nodeId = "n_optB_larin_wait", lineId = "3.9_06b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Якорь, ждать.", autoNextNodeId = "n_optB_rudoi_wait"
                },
                new DialogueNodeData
                {
                    nodeId = "n_optB_rudoi_wait", lineId = "3.9_07b_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "…Принял. Жду. Маяк, я вас не знаю. Надеюсь, вы знаете, что делаете.",
                    autoNextNodeId = "n310_success_zharov"
                },
                // === 3.10А: ПОЛУЧИЛОСЬ (successCount >= 2) -> «Маяк горит» ===
                new DialogueNodeData
                {
                    nodeId = "n310_success_zharov", lineId = "3.10_01a_zharov",
                    conditionRequiredFlag = StoryFlag.BattalionSavedSuccess,
                    skipToNodeId = "n310_fail_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "МАЯК! Последние десять! Кладу перед мостом, по головному! Повторять некогда! ДАЮ!",
                    roomEffect = RoomEventEffect.DistantCannonade,
                    autoNextNodeId = "n310_success_gulko"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_success_gulko", lineId = "3.10_02a_gulko",
                    conditionRequiredFlag = StoryFlag.TopolSaved,
                    skipToNodeId = "n310_success_lisina",
                    speakerName = "ГУЛЬКО («Тополь»)", speakerColor = GulkoColor,
                    subtitleText = "Держим дорогу, сынок! Головной горит! Идите, идите!",
                    autoNextNodeId = "n310_success_lisina"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_success_lisina", lineId = "3.10_03a_lisina",
                    speakerName = "ЛИСИНА («Ромашка»)", speakerColor = LisinaColor,
                    subtitleText = "Машины на мосту… Машины прошли. Спасибо, голубчик.",
                    autoNextNodeId = "n310_success_kostrov"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_success_kostrov", lineId = "3.10_04a_kostrov",
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    subtitleText = "На мосту! Мы на мосту! Бегом, бегом! …Прошли! Маяк, Ёж прошёл!",
                    autoNextNodeId = "n310_success_kobra"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_success_kobra", lineId = "3.10_05a_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Маяк, Маяк, я Кобра. Я на западном берегу. Последний. Рви.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Якорю — рассвет.", nextNodeId = "n310_success_larin_dawn" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n310_success_larin_dawn", lineId = "3.10_06a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Якорю — рассвет.", autoNextNodeId = "n310_success_rudoi_pwd"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_success_rudoi_pwd", lineId = "3.10_07a_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Уголь.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Ладога.", nextNodeId = "n310_success_larin_ladoga" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n310_success_larin_ladoga", lineId = "3.10_08a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Ладога.", autoNextNodeId = "n310_success_boom"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_success_boom", lineId = "3.10_09a_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Есть рассвет.",
                    roomEffect = RoomEventEffect.BridgeExplosion,
                    postLineDelay = 3.5f,
                    autoNextNodeId = "n310_success_birds"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_success_birds",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    roomEffect = RoomEventEffect.DawnBirdsStart,
                    postLineDelay = 2.0f,
                    endingToTrigger = EndingType.MayakBurns
                },
                // === 3.10Б: НЕ ПОЛУЧИЛОСЬ (successCount < 2) -> «Огонь на себя» или «Тишина» ===
                new DialogueNodeData
                {
                    nodeId = "n310_fail_zharov", lineId = "3.10_01b_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "Маяк, я пустой! Нечем, понимаешь?! Нечем!",
                    autoNextNodeId = "n310_fail_rudoi"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_fail_rudoi", lineId = "3.10_02b_rudoi",
                    speakerName = "РУДОЙ («Якорь»)", speakerColor = RudoiColor,
                    subtitleText = "Маяк, танк на мосту! Рву сам! …Провод перебит! Маяк, заряды не…",
                    autoNextNodeId = "n310_fail_velsky"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_fail_velsky", lineId = "3.10_03b_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Маяк. Мост у заречных. Танки идут на Крутояр. На вас. Между ними и Узловой — никого.",
                    roomEffect = RoomEventEffect.TankTreadsOverhead,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yakor },
                    autoNextNodeId = "n310_fail_choice_hub"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_fail_choice_hub",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitOutgoingPortChoice,
                    actionHintText = "Горит одна лампа — «Гром». Подключите «Гром» (порт 4) или снимите наушники",
                    outgoingPortRoutes = new List<OutgoingPortRouteData>
                    {
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Grom, targetNodeId = "n310_fire_larin1",
                            ambientProfile = SubscriberAmbientProfile.ArtilleryBattery, ambientVolume = 0.22f
                        }
                    },
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Снять наушники.", endingToTrigger = EndingType.Silence }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n310_fire_larin1", lineId = "3.10_04b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Гром, я Маяк. Огонь по квадрату двенадцать-Б. Всем, что осталось.",
                    autoNextNodeId = "n310_fire_zharov1"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_fire_zharov1", lineId = "3.10_05b_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "Двенадцать-Б?.. Маяк, это ж ты. Это твой квадрат. У меня неприкосновенных шесть штук, на самоподрыв берёг…",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Знаю. Повторите координаты.", nextNodeId = "n310_fire_larin2" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n310_fire_larin2", lineId = "3.10_06b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Знаю. Повторите координаты.", autoNextNodeId = "n310_fire_zharov2"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_fire_zharov2", lineId = "3.10_07b_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    isItalic = true,
                    subtitleText = "…Повторяю. Двенадцать-Б. Всем, что осталось. Как тебя зовут, Маяк? По-человечески?",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Матвей.", nextNodeId = "n310_fire_larin3" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n310_fire_larin3", lineId = "3.10_08b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Матвей.", autoNextNodeId = "n310_fire_zharov3"
                },
                new DialogueNodeData
                {
                    nodeId = "n310_fire_zharov3", lineId = "3.10_09b_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    isItalic = true,
                    subtitleText = "…Даю, Матвей.",
                    endingToTrigger = EndingType.FireOnMyself
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        private static CallScenarioAsset InitCall(
            string fileName, string id, string title,
            SubscriberId port, SubscriberAmbientProfile ambient,
            int hour, int minute, bool isCritical)
        {
            var c = LoadOrCreate<CallScenarioAsset>($"{FolderPath}/{fileName}.asset");
            c.callId = id;
            c.callTitle = title;
            c.nightNumber = 3;
            c.subscriberPort = port;
            c.isPlayerInitiatedOutgoing = false;
            c.proceduralAmbientProfile = ambient;
            c.callerAmbientVolume = 0.24f;
            c.scheduledHour = hour;
            c.scheduledMinute = minute;
            c.startImmediatelyInSequence = true;
            c.delayBeforeRingingSeconds = 2.0f;
            c.postCallPauseSeconds = 2.5f;
            c.patienceOverrideSeconds = 15f;
            c.isStoryCritical = isCritical;
            c.allowOverlapWithActiveCall = false;
            c.autoStartWithoutRinging = false;
            c.requiresRadioTuning = false;
            c.randomizeRadioFrequency = false;
            c.requiredFlag = StoryFlag.None;
            c.forbiddenFlag = StoryFlag.None;
            c.requiredCompletedCallId = string.Empty;
            c.pauseAndResumeOnDisconnect = true;
            return c;
        }

        private static T LoadOrCreate<T>(string assetPath) where T : ScriptableObject
        {
            T existing = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if (existing != null) return existing;

            T created = ScriptableObject.CreateInstance<T>();
            string dir = Path.GetDirectoryName(assetPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            AssetDatabase.CreateAsset(created, assetPath);
            return created;
        }
    }
}
