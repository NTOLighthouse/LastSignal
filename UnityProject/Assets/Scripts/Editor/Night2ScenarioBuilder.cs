using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using LastSignal.StoryCore;

namespace LastSignal.EditorTools
{
    using StoryFlag = LastSignal.StoryCore.StoryFlag;
    /// <summary>
    /// Генерирует и обновляет все ScriptableObject-ассеты Ночи 2 («Чужие голоса»):
    /// звонки 2.1 – 2.12 (включая развилку 2.11a/2.11b и раннюю концовку «Адрес» в 2.9)
    /// и расписание Night_02_Schedule.asset с дословными текстами и предсказуемыми lineId.
    /// </summary>
    public static class Night2ScenarioBuilder
    {
        private const string FolderPath = "Assets/StoryData/Night2";

        private static readonly Color VelskyColor = new Color(0.82f, 0.85f, 0.92f, 1f);
        private static readonly Color LarinColor = new Color(0.84f, 0.90f, 0.95f, 1f);
        private static readonly Color KobraColor = new Color(0.86f, 0.54f, 0.46f, 1f);
        private static readonly Color ZharovColor = new Color(0.95f, 0.64f, 0.36f, 1f);
        private static readonly Color GulkoColor = new Color(0.88f, 0.78f, 0.54f, 1f);
        private static readonly Color KostrovColor = new Color(0.76f, 0.90f, 0.64f, 1f);
        private static readonly Color ZimaColor = new Color(0.72f, 0.80f, 0.90f, 1f);
        private static readonly Color LisinaColor = new Color(0.94f, 0.80f, 0.82f, 1f);
        private static readonly Color MalcevColor = new Color(0.68f, 0.84f, 0.78f, 1f);
        private static readonly Color VeraColor = new Color(0.95f, 0.86f, 0.72f, 1f);
        private static readonly Color MityaColor = new Color(0.86f, 0.92f, 0.70f, 1f);
        private static readonly Color SkvoretsColor = new Color(0.90f, 0.76f, 0.58f, 1f);

        [MenuItem("Last Signal/Rebuild Night 2 Scenario Assets")]
        public static void BuildAllNight2Assets()
        {
            if (!AssetDatabase.IsValidFolder("Assets/StoryData"))
            {
                AssetDatabase.CreateFolder("Assets", "StoryData");
            }
            if (!AssetDatabase.IsValidFolder(FolderPath))
            {
                AssetDatabase.CreateFolder("Assets/StoryData", "Night2");
            }

            var calls = new List<CallScenarioAsset>
            {
                BuildCall21(),
                BuildCall22(),
                BuildCall23(),
                BuildCall24(),
                BuildCall25(),
                BuildCall26(),
                BuildCall27(),
                BuildCall28(),
                BuildCall29(),
                BuildCall210(),
                BuildCall211aSaved(),
                BuildCall211aLost(),
                BuildCall211bSokol(),
                BuildCall212()
            };

            NightScheduleAsset schedule = LoadOrCreate<NightScheduleAsset>($"{FolderPath}/Night_02_Schedule.asset");
            schedule.nightNumber = 2;
            schedule.nightTitle = "Ночь вторая. Чужие голоса";
            schedule.initialRoomStage = NightStage.Night2;
            schedule.openingTypewriterText =
                "Ночь вторая. Чужие голоса. 22:00. Действующий пароль суток: «Жатва» — «Полюс».";
            schedule.openingCardDuration = 3.5f;
            schedule.startHour = 22;
            schedule.startMinute = 0;
            schedule.gameMinutesPerRealSecond = 0.45f;
            schedule.maxSimultaneousIncomingLines = 2;
            schedule.defaultPatienceSeconds = 30f;
            schedule.allowHeadphonesRemovalEnding = false;
            schedule.passwordPrompt = "Жатва";
            schedule.passwordResponse = "Полюс";
            schedule.hasReservePassword = false;
            schedule.calls = calls;
            schedule.closingTypewriterText = "Ночь третья. Рассвет";
            schedule.closingSubtitleText = string.Empty;
            schedule.closingSubtitleDelay = 2.0f;
            schedule.closingCardDuration = 5.0f;

            EditorUtility.SetDirty(schedule);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Night2ScenarioBuilder] Все звонки Ночи 2 (2.1–2.12) и Night_02_Schedule успешно собраны.");
        }

        // === 2.1. «Сокол-2». Новая обстановка (22:00) ===
        private static CallScenarioAsset BuildCall21()
        {
            var c = InitCall("Call_2_1_Sokol2_Briefing", "2.1", "2.1. «Сокол-2». Новая обстановка",
                SubscriberId.Sokol2, SubscriberAmbientProfile.TypewriterHQ, 22, 0, isCritical: true);
            c.entryNodeId = "n01_velsky";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_velsky", lineId = "2.1_01_velsky",
                    setClockHour = 22, setClockMinute = 0,
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Маяк, Сокол-два на линии. Капитан Вельский, дежурный по штабу. Время двадцать два ноль-ноль. Жатва.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Полюс.", nextNodeId = "n02_larin_polus" },
                        new DialogueChoiceData { choiceText = "Кремень.", nextNodeId = "n02b_larin_kremen" },
                        new DialogueChoiceData { choiceText = "Жатва.", nextNodeId = "n02c_larin_zhatva" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02b_larin_kremen", lineId = "2.1_02b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Кремень.",
                    autoNextNodeId = "n02_wrong"
                },
                new DialogueNodeData
                {
                    nodeId = "n02c_larin_zhatva", lineId = "2.1_02c_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Жатва.",
                    autoNextNodeId = "n02_wrong"
                },
                new DialogueNodeData
                {
                    nodeId = "n02_wrong", lineId = "2.1_03_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Неверно. Откройте книгу, страница два. Я подожду. Это замечание.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Полюс.", nextNodeId = "n02_larin_polus" },
                        new DialogueChoiceData { choiceText = "Кремень.", nextNodeId = "n02b_larin_kremen" },
                        new DialogueChoiceData { choiceText = "Жатва.", nextNodeId = "n02c_larin_zhatva" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02_larin_polus", lineId = "2.1_02a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Полюс.",
                    autoNextNodeId = "n03_velsky_accept"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_velsky_accept", lineId = "2.1_04_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Принято. Четыре секунды на отзыв. Долго. Это замечание.",
                    autoNextNodeId = "n04_velsky_situation"
                },
                new DialogueNodeData
                {
                    nodeId = "n04_velsky_situation", lineId = "2.1_05_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Теперь обстановка. Берёзы больше нет. Это пятый узел за неделю: заречные ловят передатчики по голосу и бьют по месту. Прямые линии штаба перебиты, радио через высоты не проходит, заречные глушат. Вы — единственный узел на участке. Смены не будет: других связистов у меня нет, а те, что были, погибли. Спросить совета вам не у кого, поэтому сверяйтесь с книгой и говорите коротко. Вопросы?",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Вопросов нет.", nextNodeId = "n05a_larin_noq" },
                        new DialogueChoiceData { choiceText = "Дёмин жив?", nextNodeId = "n05b_larin_demin" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n05a_larin_noq", lineId = "2.1_06a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Вопросов нет.",
                    autoNextNodeId = "n06a_velsky_end"
                },
                new DialogueNodeData
                {
                    nodeId = "n06a_velsky_end", lineId = "2.1_07a_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Отметьте время. Конец связи.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                new DialogueNodeData
                {
                    nodeId = "n05b_larin_demin", lineId = "2.1_06b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Дёмин жив?",
                    autoNextNodeId = "n06b_velsky_demin"
                },
                new DialogueNodeData
                {
                    nodeId = "n06b_velsky_demin", lineId = "2.1_07b_velsky",
                    preLineDelay = 1.3f,
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Сержант Дёмин в списках потерь. Отметьте время. Конец связи.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.2. «Кобра» ставит задачу «Грому» ===
        private static CallScenarioAsset BuildCall22()
        {
            var c = InitCall("Call_2_2_Kobra_Grom_HarassingFire", "2.2", "2.2. «Кобра» ставит задачу «Грому»",
                SubscriberId.Kobra, SubscriberAmbientProfile.StaffClockMap, 22, 18, isCritical: true);
            c.entryNodeId = "n01_kobra_order";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_kobra_order", lineId = "2.2_01_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Маяк, Маяк, я Кобра. Грому: беспокоящий огонь, квадрат [семнадцать-Б|sq_17b], [по два снаряда|ammo_2] каждые десять минут, [до четырёх ноль-ноль|time_0400]. Передай дословно. Конец связи. Работайте.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitConnectPort,
                    expectedSubscriber = SubscriberId.Grom,
                    actionHintText = "Запишите данные в субтитрах и вызовите «Гром» (шнур в гнездо «Гром»)",
                    wrongPortHintText = "Нужно вызвать «Гром»",
                    secondaryAmbientProfile = SubscriberAmbientProfile.ArtilleryBattery,
                    secondaryAmbientVolume = 0.25f,
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Передать: 17-Б, по два, каждые десять, до 04:00", nextNodeId = "n02_larin_pass" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02_larin_pass", lineId = "2.2_02_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Гром, я Маяк. Беспокоящий огонь, квадрат семнадцать-Б, по два снаряда каждые десять минут, до четырёх ноль-ноль.",
                    autoNextNodeId = "n03_zharov_reply"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_zharov_reply", lineId = "2.2_03_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "ГРОМ! …Повторяю: семнадцать-Б, по два, каждые десять, до четырёх. Даю! Слушай, Маяк, а чего теперь всё через тебя? Берёза где?",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Берёзы нет.", nextNodeId = "n04_larin_bereza" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n04_larin_bereza", lineId = "2.2_04_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Берёзы нет.",
                    autoNextNodeId = "n05_zharov_quiet"
                },
                new DialogueNodeData
                {
                    nodeId = "n05_zharov_quiet", lineId = "2.2_05_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    isItalic = true,
                    subtitleText = "Понял. …Жалко Дёмина. Он мне анекдоты рассказывал, я половину не слышал. Бью, Маяк, вслепую бью, корректировщика нет. Ну, даю.",
                    logbookNoteToAdd = "Гром бьёт по 17-Б без корректировки",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Grom },
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.3. «Тополь». Первый, кого нет в книге ===
        private static CallScenarioAsset BuildCall23()
        {
            var c = InitCall("Call_2_3_Topol_UnknownCaller", "2.3", "2.3. «Тополь». Первый, кого нет в книге",
                SubscriberId.OpenChannel, SubscriberAmbientProfile.RainTarpCough, 22, 42, isCritical: false);
            c.requiresRadioTuning = true;
            c.randomizeRadioFrequency = true;
            c.radioTuningTolerance = 0.12f;
            c.flagOnHangUp = StoryFlag.TopolSaved;
            c.flagOnHangUpValue = false;
            c.entryNodeId = "n01_gulko_static";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_gulko_static", lineId = "2.3_01_gulko",
                    speakerName = "ГУЛЬКО («Тополь»)", speakerColor = GulkoColor,
                    subtitleText = "…кто слышит… кто-нибудь слышит… я Тополь, я Тополь… отзовись хоть кто…",
                    waitAction = DialogueWaitAction.WaitTuneRadio,
                    actionHintText = "Подкрутите ручку настройки радио (ЛКМ + мышь или колёсико), чтобы убрать помехи",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Маяк слушает.", nextNodeId = "n02_larin_listen" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02_larin_listen", lineId = "2.3_02_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Маяк слушает.",
                    autoNextNodeId = "n03_gulko_intro"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_gulko_intro", lineId = "2.3_03_gulko",
                    speakerName = "ГУЛЬКО («Тополь»)", speakerColor = GulkoColor,
                    subtitleText = "Маяк! Господи… Маяк, родной, я Тополь, третья рота соседей ваших, слева. Старшина Гулько. Командира убило, радиста убило, я на этой рации как баран на новые ворота. Нас сорок душ, двенадцать лежачих. Сидим в лесу, квадрат [семнадцать-Г|sq_17g]. Заречные кругом.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Пароль. Жатва.", nextNodeId = "n04a_larin_pwd" },
                        new DialogueChoiceData { choiceText = "Что вам нужно?", nextNodeId = "n04b_larin_need" },
                        new DialogueChoiceData { choiceText = "Вас нет в книге. Конец связи.", nextNodeId = "n04c_larin_refuse" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n04a_larin_pwd", lineId = "2.3_04a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Пароль. Жатва.",
                    autoNextNodeId = "n05a_gulko_nopwd"
                },
                new DialogueNodeData
                {
                    nodeId = "n05a_gulko_nopwd", lineId = "2.3_05a_gulko",
                    speakerName = "ГУЛЬКО («Тополь»)", speakerColor = GulkoColor,
                    subtitleText = "Не знаю я вашей жатвы, сынок. У нас свои слова были, да они с лейтенантом в болоте остались. Я тебе что хочешь скажу — как мать зовут, сколько сапог в роте, — а пароля не знаю.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Что вам нужно?", nextNodeId = "n04b_larin_need" },
                        new DialogueChoiceData { choiceText = "Вас нет в книге. Конец связи.", nextNodeId = "n04c_larin_refuse" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n04b_larin_need", lineId = "2.3_04b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Что вам нужно?",
                    autoNextNodeId = "n05b_gulko_request"
                },
                new DialogueNodeData
                {
                    nodeId = "n05b_gulko_request", lineId = "2.3_05b_gulko",
                    speakerName = "ГУЛЬКО («Тополь»)", speakerColor = GulkoColor,
                    subtitleText = "Нам в четыре утра выходить к вашей высоте, к двести четырнадцатой. Одни не пробьёмся. Попроси пушкарей: пусть в четыре ноль-ноль положат по квадрату [семнадцать-В|sq_17v], там у заречных пулемёты. Десять минут огня — и мы пройдём. И ещё скажи пушкарям: они всю ночь по дороге кладут, по семнадцать-Б, — так у них [перелёт. Метров двести|overshoot_200], в болото уходит. Я разрывы вижу. Пусть ближе берут.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitOutgoingPortChoice,
                    actionHintText = "Подключите «Кобру» (доложить) или «Гром» (напрямую), либо откажите Тополю",
                    outgoingPortRoutes = new List<OutgoingPortRouteData>
                    {
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Kobra, targetNodeId = "n06a_kobra",
                            ambientProfile = SubscriberAmbientProfile.StaffClockMap, ambientVolume = 0.22f
                        },
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Grom, targetNodeId = "n06b_grom_direct",
                            ambientProfile = SubscriberAmbientProfile.ArtilleryBattery, ambientVolume = 0.25f
                        }
                    },
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Отказать Тополю", nextNodeId = "n04c_larin_refuse" }
                    }
                },
                // --- Вариант В: отказать ---
                new DialogueNodeData
                {
                    nodeId = "n04c_larin_refuse", lineId = "2.3_04c_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Вас нет в книге. Конец связи.",
                    autoNextNodeId = "n05c_gulko_refused"
                },
                new DialogueNodeData
                {
                    nodeId = "n05c_gulko_refused", lineId = "2.3_05c_gulko",
                    speakerName = "ГУЛЬКО («Тополь»)", speakerColor = GulkoColor,
                    subtitleText = "Маяк… Маяк, погоди, не клади…",
                    flagToSet = StoryFlag.TopolSaved, flagValue = false,
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                // --- Вариант А: через Кобру -> Гром -> Ёж ---
                new DialogueNodeData
                {
                    nodeId = "n06a_kobra", lineId = "2.3_06a_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Тополь? Нет такого в книге.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData
                        {
                            choiceText = "Сорок человек, лес 17-Г, просят огонь по 17-В в 04:00, сообщают о перелёте 200м.",
                            nextNodeId = "n07a_larin_kobra"
                        }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n07a_larin_kobra", lineId = "2.3_07a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Сорок человек, лес семнадцать-Г, просят огонь по семнадцать-В в четыре ноль-ноль, сообщают о перелёте двести метров.",
                    autoNextNodeId = "n08a_kobra_approve"
                },
                new DialogueNodeData
                {
                    nodeId = "n08a_kobra_approve", lineId = "2.3_08a_kobra",
                    preLineDelay = 0.8f,
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Перелёт двести… Гром сам жаловался, что работает без глаз. Заречным незачем нам пристрелку править. В четыре ноль-ноль Грому — огонь по семнадцать-В, десять минут. Ёжу — встречать. Конец связи. Работайте.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Kobra },
                    waitAction = DialogueWaitAction.WaitConnectPort,
                    expectedSubscriber = SubscriberId.Grom,
                    actionHintText = "Вызовите «Гром» (шнур в гнездо «Гром»)",
                    wrongPortHintText = "Сначала вызовите «Гром»",
                    secondaryAmbientProfile = SubscriberAmbientProfile.ArtilleryBattery,
                    secondaryAmbientVolume = 0.25f,
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "17-В, 04:00, десять минут, поправка ближе на 200 метров", nextNodeId = "n09a_larin_grom" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n09a_larin_grom", lineId = "2.3_09a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Гром, в четыре ноль-ноль огонь по семнадцать-В, десять минут. И поправка — ближе на двести метров, у вас перелёт.",
                    autoNextNodeId = "n10a_zharov"
                },
                new DialogueNodeData
                {
                    nodeId = "n10a_zharov", lineId = "2.3_10a_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "Перелёт? Кто видел?! …Тополь какой-то? Ладно. Беру ближе на двести. Повторяю: семнадцать-В, в четыре ноль-ноль, десять минут. Даю!",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Grom },
                    waitAction = DialogueWaitAction.WaitConnectPort,
                    expectedSubscriber = SubscriberId.Yozh,
                    actionHintText = "Теперь вызовите «Ёж» (шнур в гнездо «Ёж»)",
                    wrongPortHintText = "Нужно вызвать «Ёж»",
                    secondaryAmbientProfile = SubscriberAmbientProfile.WindDistantShots,
                    secondaryAmbientVolume = 0.22f,
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "В 04:00 встречать выходящих с юга — Тополь", nextNodeId = "n11a_larin_yozh" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n11a_larin_yozh", lineId = "2.3_11a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Ёж, я Маяк. Приказ Кобры: в четыре ноль-ноль встречать выходящих с юга — Тополь.",
                    autoNextNodeId = "n12a_kostrov"
                },
                new DialogueNodeData
                {
                    nodeId = "n12a_kostrov", lineId = "2.3_12a_kostrov",
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    subtitleText = "Принял, Маяк! Встретим с юга в четыре ноль-ноль. Конец связи.",
                    flagToSet = StoryFlag.TopolSaved, flagValue = true,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Yozh },
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                // --- Вариант Б: напрямую Грому ---
                new DialogueNodeData
                {
                    nodeId = "n06b_grom_direct",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "ГРОМ СЛУШАЕТ!", lineId = "2.3_06b_zharov",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Огонь по 17-В в 04:00, десять минут, перелёт 200м", nextNodeId = "n07b_larin_grom" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n07b_larin_grom", lineId = "2.3_07b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Гром, огонь по семнадцать-В в четыре ноль-ноль, десять минут. И поправка ближе на двести метров, перелёт.",
                    autoNextNodeId = "n08b_zharov_direct"
                },
                new DialogueNodeData
                {
                    nodeId = "n08b_zharov_direct", lineId = "2.3_08b_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "Семнадцать-В в четыре ноль-ноль? А Кобра в курсе? …Ну, под твою ответственность, Маяк. Даю.",
                    flagToSet = StoryFlag.TopolSaved, flagValue = true,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Grom },
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.4. «Зима». Первый контакт ===
        private static CallScenarioAsset BuildCall24()
        {
            var c = InitCall("Call_2_4_Zima_FirstContact", "2.4", "2.4. «Зима». Первый контакт",
                SubscriberId.OpenChannel, SubscriberAmbientProfile.ZimaTapeRecorder, 23, 25, isCritical: true);
            c.requiresRadioTuning = false; // Идеально чистая линия!
            c.entryNodeId = "n01_zima_intro";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_zima_intro", lineId = "2.4_01_zima",
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    subtitleText = "Маяк. Говорит Зима. Не ищите меня в книге, меня там нет и быть не должно. Особый отдел армии, майор. Фамилию не называю по понятным причинам.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Пароль. Жатва.", nextNodeId = "n02_larin_pwd" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02_larin_pwd", lineId = "2.4_02_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Пароль. Жатва.",
                    autoNextNodeId = "n03_zima_polus"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_zima_polus", lineId = "2.4_03_zima",
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    subtitleText = "Полюс. Вы правильно делаете, что проверяете. Продолжайте проверять всех. Именно поэтому я звоню вам, а не им.",
                    autoNextNodeId = "n04_zima_leak"
                },
                new DialogueNodeData
                {
                    nodeId = "n04_zima_leak", lineId = "2.4_04_zima",
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    subtitleText = "Слушайте внимательно. Берёзу уничтожили не случайно. Пять узлов за неделю — и каждый раз точно в цель. Так не бывает: противник знал координаты. В штабе дивизии — источник утечки. Всё, что идёт через Сокол, противник читает. Вы — единственный человек на участке, которого я могу считать чистым: вы здесь три дня и никого не знаете.",
                    autoNextNodeId = "n05_zima_warning"
                },
                new DialogueNodeData
                {
                    nodeId = "n05_zima_warning", lineId = "2.4_05_zima",
                    speakerName = "ЗИМА", speakerColor = ZimaColor,
                    subtitleText = "От вас пока ничего не требуется. Только одно: об этом разговоре — никому. Ни Кобре, ни Соколу. А чтобы вы не сомневались во мне: через десять минут противник нанесёт артиллерийский удар по вашему медсанбату. По Ромашке. Предупредите её. Скажите — сами догадались. Зима, конец связи.",
                    hangUpPrimaryLine = true,
                    autoNextNodeId = "n06_action_window"
                },
                // Окно действий ~25с (можно успеть позвонить и Ромашке, и Кобре в любом порядке!)
                new DialogueNodeData
                {
                    nodeId = "n06_action_window",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitOutgoingPortChoice,
                    actionWindowSeconds = 25f,
                    shareActionWindowTimer = true,
                    timeoutNextNodeId = "n09_strike_rumble",
                    actionHintText = "Вызовите «Ромашку» и/или «Кобру» до артудара",
                    outgoingPortRoutes = new List<OutgoingPortRouteData>
                    {
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Romashka, targetNodeId = "n07_romashka_call",
                            forbiddenFlag = StoryFlag.RomashkaWarned,
                            ambientProfile = SubscriberAmbientProfile.MedSanBat, ambientVolume = 0.24f
                        },
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Kobra, targetNodeId = "n08_kobra_call",
                            forbiddenFlag = StoryFlag.ZimaReported,
                            ambientProfile = SubscriberAmbientProfile.StaffClockMap, ambientVolume = 0.22f
                        }
                    },
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Ждать артудара", nextNodeId = "n09_strike_rumble" }
                    }
                },
                // Вызов Ромашки
                new DialogueNodeData
                {
                    nodeId = "n07_romashka_call", lineId = "2.4_06_lisina",
                    speakerName = "ЛИСИНА («Ромашка»)", speakerColor = LisinaColor,
                    subtitleText = "Маяк, это Ромашка. Я не вызывала…",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Уводите раненых в подвал. Сейчас по вам ударят.", nextNodeId = "n07b_larin_warn" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n07b_larin_warn", lineId = "2.4_07_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Уводите раненых в подвал. Сейчас по вам ударят.",
                    autoNextNodeId = "n07c_lisina_thanks"
                },
                new DialogueNodeData
                {
                    nodeId = "n07c_lisina_thanks", lineId = "2.4_08_lisina",
                    speakerName = "ЛИСИНА («Ромашка»)", speakerColor = LisinaColor,
                    subtitleText = "Откуда вы… Хорошо. Девочки, носилки! Всех вниз! Спасибо, голубчик.",
                    flagToSet = StoryFlag.RomashkaWarned, flagValue = true,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Romashka },
                    autoNextNodeId = "n06_action_window"
                },
                // Вызов Кобры
                new DialogueNodeData
                {
                    nodeId = "n08_kobra_call", lineId = "2.4_09_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Кобра.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Доложить о звонке «Зимы»", nextNodeId = "n08b_kobra_react" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n08b_kobra_react", lineId = "2.4_10_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Особый отдел? В эфире? Маяк, особисты ко мне ходят пешком, и я каждый раз жалею, что они дошли. Что он просил?",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Молчать. И предупредил об ударе по Ромашке.", nextNodeId = "n08c_larin_zima" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n08c_larin_zima", lineId = "2.4_11_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Молчать. И предупредил об ударе по Ромашке.",
                    autoNextNodeId = "n08d_kobra_order"
                },
                new DialogueNodeData
                {
                    nodeId = "n08d_kobra_order", lineId = "2.4_12_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Удар был? …Значит, знал. А знать это мог только тот, кто стрелял. Слушай приказ. С Зимой разговаривать. Слушать. Ничего не выполнять. Всё докладывать мне. Понял? Конец связи. Работайте.",
                    flagToSet = StoryFlag.ZimaReported, flagValue = true,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Kobra },
                    autoNextNodeId = "n06_action_window"
                },
                // Артудар по медсанбату -> Ромашка перезванивает!
                new DialogueNodeData
                {
                    nodeId = "n09_strike_rumble",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    roomEffect = RoomEventEffect.HeavyDistantRumbleDust,
                    postLineDelay = 2.6f,
                    autoNextNodeId = "n10_ring_romashka"
                },
                new DialogueNodeData
                {
                    nodeId = "n10_ring_romashka",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Romashka,
                    actionHintText = "Ответьте на входящий вызов «Ромашки»",
                    secondaryAmbientProfile = SubscriberAmbientProfile.MedSanBat,
                    secondaryAmbientVolume = 0.25f,
                    autoNextNodeId = "n11a_lisina_saved"
                },
                new DialogueNodeData
                {
                    nodeId = "n11a_lisina_saved", lineId = "2.4_13a_lisina",
                    conditionRequiredFlag = StoryFlag.RomashkaWarned,
                    skipToNodeId = "n11b_lisina_hit",
                    speakerName = "ЛИСИНА («Ромашка»)", speakerColor = LisinaColor,
                    subtitleText = "Маяк… это Ромашка. Клуба больше нет. Крыши нет. Все живы. Все внизу. Кто вам сказал?",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Догадался.", nextNodeId = "n12a_larin_guess" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n12a_larin_guess", lineId = "2.4_14a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Догадался.",
                    autoNextNodeId = "n13a_lisina_end"
                },
                new DialogueNodeData
                {
                    nodeId = "n13a_lisina_end", lineId = "2.4_15a_lisina",
                    speakerName = "ЛИСИНА («Ромашка»)", speakerColor = LisinaColor,
                    subtitleText = "Вы плохо врёте, Маяк. Пожалуйста, берегите себя.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Romashka },
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                new DialogueNodeData
                {
                    nodeId = "n11b_lisina_hit", lineId = "2.4_13b_lisina",
                    speakerName = "ЛИСИНА («Ромашка»)", speakerColor = LisinaColor,
                    isItalic = true,
                    subtitleText = "Маяк… по нам ударили. Клуб разбит. Половину раненых не успели вынести… Конец связи.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Romashka },
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.5. «Сокол-2». Гонец с конвертом (01:10) ===
        private static CallScenarioAsset BuildCall25()
        {
            var c = InitCall("Call_2_5_Sokol2_Courier", "2.5", "2.5. «Сокол-2». Гонец с конвертом",
                SubscriberId.Sokol2, SubscriberAmbientProfile.TypewriterHQ, 1, 10, isCritical: true);
            c.entryNodeId = "n01_velsky";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_velsky", lineId = "2.5_01_velsky",
                    setClockHour = 1, setClockMinute = 10,
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Маяк, Сокол-два на линии. Время ноль один десять. Жатва.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Полюс.", nextNodeId = "n02_larin" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02_larin", lineId = "2.5_02_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Полюс.",
                    autoNextNodeId = "n03_velsky_courier"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_velsky_courier", lineId = "2.5_03_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Принято. Сообщение для вас. Письмо и пакет документов по эфиру не передаются, поэтому к вам направляется гонец с конвертом. Идёт пешком, с полевой рацией. Маршрут и место назначения ему указаны в штабе. Позывной гонца — «[Скворец|courier_skvorets]». Запишите: Скворец. Выйдет на связь на подходе к Крутояру. Отметьте время. Конец связи.",
                    waitAction = DialogueWaitAction.WaitRecordKeywords,
                    requiredKeywordIds = new List<string> { "courier_skvorets" },
                    actionHintText = "Нажмите на слово «Скворец» в субтитрах, чтобы записать позывной гонца",
                    hangUpPrimaryLine = true,
                    autoNextNodeId = "n04_unplug"
                },
                new DialogueNodeData
                {
                    nodeId = "n04_unplug",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.6. «Шило» находит танки ===
        private static CallScenarioAsset BuildCall26()
        {
            var c = InitCall("Call_2_6_Shilo_Tanks", "2.6", "2.6. «Шило» находит танки",
                SubscriberId.Shilo, SubscriberAmbientProfile.ForestDistantDogs, 1, 35, isCritical: true);
            c.entryNodeId = "n01_malcev";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_malcev", lineId = "2.6_01_malcev",
                    speakerName = "МАЛЬЦЕВ («Шило»)", speakerColor = MalcevColor,
                    isItalic = true,
                    subtitleText = "Маяк. Шило. Коротко. Кобру, быстро.",
                    waitAction = DialogueWaitAction.WaitConnectPort,
                    expectedSubscriber = SubscriberId.Kobra,
                    requirePrimaryConnectedForPatch = true,
                    actionHintText = "Соедините «Шило» с «Коброй» (второй шнур в гнездо «Кобра»)",
                    wrongPortHintText = "Нужно соединить с „Коброй“",
                    secondaryAmbientProfile = SubscriberAmbientProfile.StaffClockMap,
                    secondaryAmbientVolume = 0.22f,
                    autoNextNodeId = "n02_malcev_tanks"
                },
                new DialogueNodeData
                {
                    nodeId = "n02_malcev_tanks", lineId = "2.6_02_malcev",
                    speakerName = "МАЛЬЦЕВ («Шило»)", speakerColor = MalcevColor,
                    isItalic = true,
                    fallbackDuration = 10.5f,
                    subtitleText = "Шило. Сосновка. Танки, двенадцать штук. Стоят не в селе — за мастерскими, [у оврага|near_ravine]. Квадрат [восемнадцать-В|sq_18v]. Повторяю: восемнадцать-В, Василий. Заправляются. В самом селе местные, в подвале школы, человек тридцать, бабы да дети. [Школа — восемнадцать-Б|school_18b]. Не перепутайте.",
                    autoNextNodeId = "n03_kobra_reply"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_kobra_reply", lineId = "2.6_03_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Принял. Восемнадцать. Возвращайся. Конец связи. Работайте.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Kobra },
                    autoNextNodeId = "n04_malcev_cut"
                },
                new DialogueNodeData
                {
                    nodeId = "n04_malcev_cut", lineId = "2.6_04_malcev",
                    speakerName = "МАЛЬЦЕВ («Шило»)", speakerColor = MalcevColor,
                    isItalic = true,
                    subtitleText = "Земляк, меня, кажется, засекли. Ухожу. Про погоду помнишь?",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.7. «Сорока» ===
        private static CallScenarioAsset BuildCall27()
        {
            var c = InitCall("Call_2_7_Soroka_School", "2.7", "2.7. «Сорока»",
                SubscriberId.OpenChannel, SubscriberAmbientProfile.BasementEchoChildren, 2, 0, isCritical: false);
            c.allowOverlapWithActiveCall = false;
            c.requiredCompletedCallId = "2.6";
            c.requiresRadioTuning = true;
            c.randomizeRadioFrequency = true;
            c.radioTuningTolerance = 0.12f;
            c.entryNodeId = "n01_mitya";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_mitya", lineId = "2.7_01_mitya",
                    speakerName = "МИТЯ («Сорока»)", speakerColor = MityaColor,
                    subtitleText = "Раз, раз… Вера Николаевна, оно работает! Лампочка горит!",
                    waitAction = DialogueWaitAction.WaitTuneRadio,
                    actionHintText = "Подкрутите ручку настройки радио, чтобы поймать чистый голос",
                    autoNextNodeId = "n02_vera"
                },
                new DialogueNodeData
                {
                    nodeId = "n02_vera", lineId = "2.7_02_vera",
                    speakerName = "ВЕРА («Сорока»)", speakerColor = VeraColor,
                    subtitleText = "Алло? Алло, кто-нибудь… Господи, как это… Митя, что говорить?",
                    autoNextNodeId = "n03_mitya"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_mitya", lineId = "2.7_03_mitya",
                    speakerName = "МИТЯ («Сорока»)", speakerColor = MityaColor,
                    subtitleText = "Говорите позывной!",
                    autoNextNodeId = "n04_vera"
                },
                new DialogueNodeData
                {
                    nodeId = "n04_vera", lineId = "2.7_04_vera",
                    speakerName = "ВЕРА («Сорока»)", speakerColor = VeraColor,
                    subtitleText = "У нас нет позывного, Митя.",
                    autoNextNodeId = "n05_mitya"
                },
                new DialogueNodeData
                {
                    nodeId = "n05_mitya", lineId = "2.7_05_mitya",
                    speakerName = "МИТЯ («Сорока»)", speakerColor = MityaColor,
                    subtitleText = "Тогда «Сорока»! Скажите — «Сорока»!",
                    autoNextNodeId = "n06_vera_plea"
                },
                new DialogueNodeData
                {
                    nodeId = "n06_vera_plea", lineId = "2.7_06_vera",
                    speakerName = "ВЕРА («Сорока»)", speakerColor = VeraColor,
                    subtitleText = "Алло… Говорит… Сорока. Меня зовут Вера Николаевна, я учительница, Сосновская школа. Ваши связисты, когда уходили, оставили у нас в подвале ящик с ручкой. Митя из седьмого класса его починил. Нас здесь тридцать один человек. Старики и дети. Мы в подвале школы. Пожалуйста, скажите вашим — не стреляйте по школе.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Пароль. Жатва.", nextNodeId = "n07a_larin_pwd" },
                        new DialogueChoiceData { choiceText = "Где стоят танки?", nextNodeId = "n07b_larin_tanks" },
                        new DialogueChoiceData { choiceText = "Освободите частоту.", nextNodeId = "n07c_larin_clear" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n07a_larin_pwd", lineId = "2.7_07a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Пароль. Жатва.",
                    autoNextNodeId = "n07a_vera_nopwd"
                },
                new DialogueNodeData
                {
                    nodeId = "n07a_vera_nopwd", lineId = "2.7_08a_vera",
                    speakerName = "ВЕРА («Сорока»)", speakerColor = VeraColor,
                    subtitleText = "Какая жатва? Я не понимаю… Я не военная. Я географию преподаю.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Где стоят танки?", nextNodeId = "n07b_larin_tanks" },
                        new DialogueChoiceData { choiceText = "Освободите частоту.", nextNodeId = "n07c_larin_clear" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n07c_larin_clear", lineId = "2.7_07c_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Освободите частоту.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                new DialogueNodeData
                {
                    nodeId = "n07b_larin_tanks", lineId = "2.7_07b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Где стоят танки?",
                    autoNextNodeId = "n08_vera_ask_mitya"
                },
                new DialogueNodeData
                {
                    nodeId = "n08_vera_ask_mitya", lineId = "2.7_08b_vera",
                    speakerName = "ВЕРА («Сорока»)", speakerColor = VeraColor,
                    subtitleText = "Митя, где танки?",
                    autoNextNodeId = "n09_mitya_tanks"
                },
                new DialogueNodeData
                {
                    nodeId = "n09_mitya_tanks", lineId = "2.7_09_mitya",
                    speakerName = "МИТЯ («Сорока»)", speakerColor = MityaColor,
                    subtitleText = "За мастерскими! У оврага! Я в щель видел, двенадцать штук, я считал!",
                    autoNextNodeId = "n10_vera_confirm"
                },
                new DialogueNodeData
                {
                    nodeId = "n10_vera_confirm", lineId = "2.7_10_vera",
                    speakerName = "ВЕРА («Сорока»)", speakerColor = VeraColor,
                    subtitleText = "За мастерскими, у оврага. Не в селе. В селе только солдаты ходят.",
                    autoNextNodeId = "n11_vera_name"
                },
                new DialogueNodeData
                {
                    nodeId = "n11_vera_name", lineId = "2.7_11_vera",
                    speakerName = "ВЕРА («Сорока»)", speakerColor = VeraColor,
                    subtitleText = "Вы нас слышите? Вы скажете им? …Как вас зовут?",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Маяк.", nextNodeId = "n12_larin_mayak" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n12_larin_mayak", lineId = "2.7_12_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Маяк.",
                    autoNextNodeId = "n13_vera_end"
                },
                new DialogueNodeData
                {
                    nodeId = "n13_vera_end", lineId = "2.7_13_vera",
                    speakerName = "ВЕРА («Сорока»)", speakerColor = VeraColor,
                    subtitleText = "Маяк. Хорошее слово. Мы будем слушать, Маяк. Митя говорит, батареи хватит на два дня.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.8. «Скворец». Просьба назвать адрес (02:35) ===
        private static CallScenarioAsset BuildCall28()
        {
            var c = InitCall("Call_2_8_Skvorets_Trap", "2.8", "2.8. «Скворец». Просьба назвать адрес",
                SubscriberId.OpenChannel, SubscriberAmbientProfile.RunningFootstepsWind, 2, 35, isCritical: true);
            c.requiresRadioTuning = false; // Чистая линия!
            c.postCallPauseSeconds = 2.0f;
            c.entryNodeId = "n01_skvorets";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_skvorets", lineId = "2.8_01_skvorets",
                    setClockHour = 2, setClockMinute = 35,
                    speakerName = "СКВОРЕЦ", speakerColor = SkvoretsColor,
                    subtitleText = "Маяк, Маяк, я Скворец! Гонец от Сокола-два. Жатва.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Полюс.", nextNodeId = "n02_larin_polus" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02_larin_polus", lineId = "2.8_02_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Полюс.",
                    autoNextNodeId = "n03_skvorets_ask"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_skvorets_ask", lineId = "2.8_03_skvorets",
                    speakerName = "СКВОРЕЦ", speakerColor = SkvoretsColor,
                    subtitleText = "Полюс, всё верно. Слава богу, до вас дошёл. Маяк, такая беда: улицы разбиты, указатели посбиты, я второй час кружу вокруг одних и тех же развалин. Пакет при мне, всё как положено. Скажите, где вы сидите? Квадрат и приметы — я выйду точно. Приём.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData
                        {
                            choiceText = "Двенадцать-Б, подвал почтового отделения.",
                            nextNodeId = "n04a_larin_reveal",
                            flagToSet = StoryFlag.AddressNotRevealed, flagValue = false
                        },
                        new DialogueChoiceData
                        {
                            choiceText = "Адрес не называю, вам он дан в штабе.",
                            nextNodeId = "n04b_larin_refuse",
                            flagToSet = StoryFlag.AddressNotRevealed, flagValue = true
                        },
                        new DialogueChoiceData
                        {
                            choiceText = "Подождите, уточню в штабе.",
                            nextNodeId = "n04c_larin_check",
                            flagToSet = StoryFlag.ReportedSkvoretsToHQ, flagValue = true
                        }
                    }
                },
                // Вариант А — смертельная ошибка
                new DialogueNodeData
                {
                    nodeId = "n04a_larin_reveal", lineId = "2.8_04a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Двенадцать-Б, подвал почтового отделения.",
                    autoNextNodeId = "n05a_skvorets_accept"
                },
                new DialogueNodeData
                {
                    nodeId = "n05a_skvorets_accept", lineId = "2.8_05a_skvorets",
                    speakerName = "СКВОРЕЦ", speakerColor = SkvoretsColor,
                    subtitleText = "Двенадцать-Б. Подвал почты. Принял.",
                    autoNextNodeId = "n06a_skvorets_cold"
                },
                new DialogueNodeData
                {
                    nodeId = "n06a_skvorets_cold", lineId = "2.8_06a_skvorets",
                    preLineDelay = 1.0f,
                    speakerName = "СКВОРЕЦ", speakerColor = ZimaColor,
                    isItalic = true,
                    subtitleText = "Спасибо, Маяк. Оставайтесь на месте.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                // Вариант Б — отказ
                new DialogueNodeData
                {
                    nodeId = "n04b_larin_refuse", lineId = "2.8_04b_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Адрес не называю, вам он дан в штабе.",
                    autoNextNodeId = "n05b_skvorets_plead"
                },
                new DialogueNodeData
                {
                    nodeId = "n05b_skvorets_plead", lineId = "2.8_05b_skvorets",
                    speakerName = "СКВОРЕЦ", speakerColor = SkvoretsColor,
                    subtitleText = "Маяк, я замёрзну и пропаду! Мне всего-то улицу и дом!",
                    autoNextNodeId = "n06b_skvorets_end"
                },
                new DialogueNodeData
                {
                    nodeId = "n06b_skvorets_end", lineId = "2.8_06b_skvorets",
                    preLineDelay = 0.9f,
                    speakerName = "СКВОРЕЦ", speakerColor = SkvoretsColor,
                    subtitleText = "…Ну как знаете. Конец связи.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                // Вариант В — уточнить в штабе
                new DialogueNodeData
                {
                    nodeId = "n04c_larin_check", lineId = "2.8_04c_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Подождите, уточню в штабе.",
                    flagToSet = StoryFlag.AddressNotRevealed, flagValue = true,
                    autoNextNodeId = "n05c_skvorets_patrols"
                },
                new DialogueNodeData
                {
                    nodeId = "n05c_skvorets_patrols", lineId = "2.8_05c_skvorets",
                    speakerName = "СКВОРЕЦ", speakerColor = SkvoretsColor,
                    subtitleText = "Только быстрее, Маяк, тут патрули.",
                    hangUpPrimaryLine = true,
                    postLineDelay = 0.2f,
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.9. «Сокол-2». Отмена / Ранняя концовка «Адрес» (02:41) ===
        private static CallScenarioAsset BuildCall29()
        {
            var c = InitCall("Call_2_9_Sokol2_CancelOrAddressEnding", "2.9", "2.9. «Сокол-2». Отмена / Концовка «Адрес»",
                SubscriberId.Sokol2, SubscriberAmbientProfile.FastTypewriterHQ, 2, 41, isCritical: true);
            c.delayBeforeRingingSeconds = 1.0f;
            c.entryNodeId = "n01_velsky";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_velsky", lineId = "2.9_01_velsky",
                    setClockHour = 2, setClockMinute = 41,
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Маяк, Сокол-два. Время ноль два сорок один. Жатва.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Полюс.", nextNodeId = "n02_larin_polus" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n02_larin_polus", lineId = "2.9_02_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Полюс.",
                    autoNextNodeId = "n03a_address_ending"
                },
                // ЕСЛИ addressWithheld == false -> Ранняя концовка «Адрес»!
                new DialogueNodeData
                {
                    nodeId = "n03a_address_ending", lineId = "2.9_03a_velsky",
                    conditionForbiddenFlag = StoryFlag.AddressNotRevealed,
                    skipToNodeId = "n03b_survived_hq",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Гонец отменяется: дорога на Крутояр перекрыта. Письмо вы получите иным путём. Подробности — не по эфиру. Отметьте вре—",
                    triggerAddressEndingClimax = true,
                    addressEndingZimaLineId = "2.9_04_zima"
                },
                // ЕСЛИ addressWithheld == true И был выбран Вариант В (reportedSkvoretsToHQ)
                new DialogueNodeData
                {
                    nodeId = "n03b_survived_hq", lineId = "2.9_03b_velsky",
                    conditionRequiredFlag = StoryFlag.ReportedSkvoretsToHQ,
                    skipToNodeId = "n03c_survived_plain",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Гонец отменяется: дорога на Крутояр перекрыта. Письмо вы получите иным путём. Подробности — не по эфиру. Скворец сам на связь не выходил и до вас не дойдёт. Кто с вами говорил — не знаю. Адрес не называли? Правильно. Отметьте время. Конец связи.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                // ЕСЛИ addressWithheld == true (Вариант Б)
                new DialogueNodeData
                {
                    nodeId = "n03c_survived_plain", lineId = "2.9_03c_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Гонец отменяется: дорога на Крутояр перекрыта. Письмо вы получите иным путём. Подробности — не по эфиру. Отметьте время. Конец связи.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.10. Приказ с ошибкой в одну букву ===
        private static CallScenarioAsset BuildCall210()
        {
            var c = InitCall("Call_2_10_Order_OneLetterError", "2.10", "2.10. Приказ с ошибкой в одну букву",
                SubscriberId.Kobra, SubscriberAmbientProfile.StaffClockMap, 3, 15, isCritical: true);
            c.entryNodeId = "n01_kobra_order";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_kobra_order", lineId = "2.10_01_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Маяк, Маяк, я Кобра. Грому: огневой налёт по Сосновке. Квадрат восемнадцать-Б. Всем, что есть. Немедленно. Конец связи. Работайте.",
                    hangUpPrimaryLine = true,
                    autoNextNodeId = "n02_order_hub"
                },
                new DialogueNodeData
                {
                    nodeId = "n02_order_hub",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitOutgoingPortChoice,
                    actionWindowSeconds = 45f,
                    shareActionWindowTimer = true,
                    timeoutNextNodeId = "n07d_ring_kobra_angry",
                    actionHintText = "Вызовите «Гром» или перезвоните «Кобре» (переткните шнур в «Кобру»)",
                    outgoingPortRoutes = new List<OutgoingPortRouteData>
                    {
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Kobra, targetNodeId = "n03a_kobra_recheck",
                            forbiddenFlag = StoryFlag.KobraTriedIn210,
                            ambientProfile = SubscriberAmbientProfile.StaffClockMap, ambientVolume = 0.22f
                        },
                        new OutgoingPortRouteData
                        {
                            port = SubscriberId.Grom, targetNodeId = "n05bc_grom_direct",
                            ambientProfile = SubscriberAmbientProfile.ArtilleryBattery, ambientVolume = 0.25f
                        }
                    },
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Отказаться передавать", nextNodeId = "n07d_ring_kobra_angry" }
                    }
                },
                // --- Вариант А: перезвонить Кобре ---
                new DialogueNodeData
                {
                    nodeId = "n03a_kobra_recheck", lineId = "2.10_02a_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Кобра.",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData
                        {
                            choiceText = "Кобра, я Маяк. Шило докладывал: танки — восемнадцать-В. В восемнадцать-Б школа, гражданские.",
                            nextNodeId = "n04a_larin_shilo",
                            requiredFlag = StoryFlag.HasShiloTankReport
                        },
                        new DialogueChoiceData
                        {
                            choiceText = "Сослаться на «Сороку» — в 18-Б школа",
                            nextNodeId = "n04a2_larin_soroka",
                            forbiddenFlag = StoryFlag.HasShiloTankReport
                        }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n04a_larin_shilo", lineId = "2.10_03a_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Кобра, я Маяк. Шило докладывал: танки — восемнадцать-В. В восемнадцать-Б школа, гражданские.",
                    autoNextNodeId = "n05a_kobra_correct"
                },
                new DialogueNodeData
                {
                    nodeId = "n05a_kobra_correct", lineId = "2.10_04a_kobra",
                    preLineDelay = 0.9f,
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "…Восемнадцать-В. Овраг. Верно. Штабной карандаш на клетку съехал. Грому — восемнадцать-В. И, Маяк… Конец связи. Работайте.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Kobra },
                    waitAction = DialogueWaitAction.WaitConnectPort,
                    expectedSubscriber = SubscriberId.Grom,
                    actionHintText = "Вызовите «Гром» и передайте: 18-В",
                    wrongPortHintText = "Нужно вызвать «Гром»",
                    secondaryAmbientProfile = SubscriberAmbientProfile.ArtilleryBattery,
                    secondaryAmbientVolume = 0.25f,
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Передать Грому: квадрат 18-В, беглым, всем", nextNodeId = "n06a_zharov_18v" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n06a_zharov_18v", lineId = "2.10_05a_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "Повторяю: восемнадцать-В, беглым, всем. Даю!",
                    roomEffect = RoomEventEffect.DistantCannonade,
                    flagToSet = StoryFlag.TanksDestroyed, flagValue = true,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Grom },
                    postLineDelay = 2.0f,
                    autoNextNodeId = "n09_end_soroka_alive"
                },
                new DialogueNodeData
                {
                    nodeId = "n04a2_larin_soroka", lineId = "2.10_03a2_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Кобра, на общей частоте выходила учительница, «Сорока» — говорит, в восемнадцать-Б школа, гражданские!",
                    autoNextNodeId = "n05a2_kobra_dismiss"
                },
                new DialogueNodeData
                {
                    nodeId = "n05a2_kobra_dismiss", lineId = "2.10_04a2_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Гражданская с рацией. Маяк, тебе заречные в уши льют. Выполнять.",
                    flagToSet = StoryFlag.KobraTriedIn210, flagValue = true,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Kobra },
                    autoNextNodeId = "n02_order_hub"
                },
                // --- Вариант Б и В: вызвать Гром напрямую ---
                new DialogueNodeData
                {
                    nodeId = "n05bc_grom_direct", lineId = "2.10_02bc_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "ГРОМ СЛУШАЕТ!",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Передать дословно: квадрат 18-Б", nextNodeId = "n06b_zharov_18b" },
                        new DialogueChoiceData { choiceText = "Исправить приказ: квадрат 18-В", nextNodeId = "n06c_zharov_18v_override" }
                    }
                },
                // Вариант Б — 18-Б (гибель Сороки!)
                new DialogueNodeData
                {
                    nodeId = "n06b_zharov_18b", lineId = "2.10_05b_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "Повторяю: восемнадцать-Б, беглым, всем. Даю!",
                    roomEffect = RoomEventEffect.CannonadeSorokaDeath,
                    flagToSet = StoryFlag.SorokaAlive, flagValue = false,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Grom },
                    postLineDelay = 3.2f,
                    autoNextNodeId = "n06b_set_tanks_false"
                },
                new DialogueNodeData
                {
                    nodeId = "n06b_set_tanks_false",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    flagToSet = StoryFlag.TanksDestroyed, flagValue = false,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                },
                // Вариант В — самовольно исправить на 18-В -> через 4с мигает Кобра!
                new DialogueNodeData
                {
                    nodeId = "n06c_zharov_18v_override", lineId = "2.10_05c_zharov",
                    speakerName = "ЖАРОВ («Гром»)", speakerColor = ZharovColor,
                    subtitleText = "Повторяю: восемнадцать-В, беглым, всем. Даю!",
                    roomEffect = RoomEventEffect.DistantCannonade,
                    flagToSet = StoryFlag.TanksDestroyed, flagValue = true,
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Grom },
                    postLineDelay = 4.0f,
                    autoNextNodeId = "n07c_ring_kobra_tribunal"
                },
                new DialogueNodeData
                {
                    nodeId = "n07c_ring_kobra_tribunal",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Kobra,
                    actionHintText = "Мигает «Кобра» — ответьте на вызов",
                    secondaryAmbientProfile = SubscriberAmbientProfile.StaffClockMap,
                    secondaryAmbientVolume = 0.22f,
                    autoNextNodeId = "n08c_kobra_tribunal"
                },
                new DialogueNodeData
                {
                    nodeId = "n08c_kobra_tribunal", lineId = "2.10_06c_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Маяк, Маяк, я Кобра. Я приказывал восемнадцать-Б. Гром отработал по восемнадцать-В. Танки горят. Школа цела. Ты исправил мой приказ. Ещё раз исправишь — отдам под трибунал. Конец связи. …Работайте.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Kobra },
                    autoNextNodeId = "n09_end_soroka_alive"
                },
                // Вариант Г — не передавать приказ
                new DialogueNodeData
                {
                    nodeId = "n07d_ring_kobra_angry",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    flagToSet = StoryFlag.TanksDestroyed, flagValue = false,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Kobra,
                    actionHintText = "Мигает «Кобра» — ответьте на вызов",
                    secondaryAmbientProfile = SubscriberAmbientProfile.StaffClockMap,
                    secondaryAmbientVolume = 0.22f,
                    autoNextNodeId = "n08d_kobra_angry"
                },
                new DialogueNodeData
                {
                    nodeId = "n08d_kobra_angry", lineId = "2.10_06d_kobra",
                    speakerName = "КОБРА", speakerColor = KobraColor,
                    subtitleText = "Маяк! Почему Гром молчит?! Танки ушли из-под удара! После смены пойдёшь под трибунал! Конец связи.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Kobra },
                    autoNextNodeId = "n09_end_soroka_alive"
                },
                new DialogueNodeData
                {
                    nodeId = "n09_end_soroka_alive",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    flagToSet = StoryFlag.SorokaAlive, flagValue = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнуры из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.11a (04:10) — Тополь спасён (Ёж) ===
        private static CallScenarioAsset BuildCall211aSaved()
        {
            var c = InitCall("Call_2_11a_FourAM_TopolSaved", "2.11a", "2.11. Четыре утра — «Ёж» (Тополь вышел)",
                SubscriberId.Yozh, SubscriberAmbientProfile.WindDistantShots, 4, 10, isCritical: true);
            c.requiredFlag = StoryFlag.TopolSaved;
            c.entryNodeId = "n01_kostrov";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_kostrov", lineId = "2.11_01a_kostrov",
                    setClockHour = 4, setClockMinute = 10,
                    speakerName = "КОСТРОВ («Ёж»)", speakerColor = KostrovColor,
                    subtitleText = "Маяк, Маяк, Ёж на связи! Вышли! Из леса вышли, человек сорок, грязные как черти. Старшина ихний меня обнял и не отпускает. Спрашивает, кто на Маяке сидит. Говорит — свечку поставит.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.11a (04:10) — Тополь погиб (10-я лампа) ===
        private static CallScenarioAsset BuildCall211aLost()
        {
            var c = InitCall("Call_2_11a_FourAM_TopolLost", "2.11a_lost", "2.11. Четыре утра — «Тополь» (прощание)",
                SubscriberId.OpenChannel, SubscriberAmbientProfile.RainCloseGunfire, 4, 10, isCritical: true);
            c.forbiddenFlag = StoryFlag.TopolSaved;
            c.requiresRadioTuning = false;
            c.entryNodeId = "n01_gulko_farewell";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_gulko_farewell", lineId = "2.11_01b_gulko",
                    setClockHour = 4, setClockMinute = 10,
                    preLineDelay = 1.6f,
                    speakerName = "ГУЛЬКО («Тополь»)", speakerColor = GulkoColor,
                    isItalic = true,
                    subtitleText = "Маяк… не поверил — ну и правильно, наверно. Служба у тебя такая. Не казнись, сынок. Прощай.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.11b (04:40) — «Сокол-2» (резервная таблица паролей) ===
        private static CallScenarioAsset BuildCall211bSokol()
        {
            var c = InitCall("Call_2_11b_Sokol2_ReservePasswords", "2.11b", "2.11. «Сокол-2». Резервные пароли (04:40)",
                SubscriberId.Sokol2, SubscriberAmbientProfile.TypewriterHQ, 4, 40, isCritical: true);
            c.entryNodeId = "n01_velsky_reserve";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_velsky_reserve", lineId = "2.11_02_velsky",
                    setClockHour = 4, setClockMinute = 40,
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Маяк, Сокол-два на линии. Время ноль четыре сорок. Шило на связь не вышел, к Ёжу не вернулся. Считаем основную таблицу паролей скомпрометированной. С завтрашней ночи действует резервная. Она в конверте под задней обложкой книги. Кто ответит по основной — тот читает нашу книгу, не имея на это права.",
                    roomEffect = RoomEventEffect.OpenReservePasswords,
                    autoNextNodeId = "n02_velsky_zima"
                },
                new DialogueNodeData
                {
                    nodeId = "n02_velsky_zima", lineId = "2.11_03_velsky",
                    conditionRequiredFlag = StoryFlag.ZimaReported,
                    skipToNodeId = "n03_velsky_end",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "И о вашем «майоре». Особый отдел армии сообщает: позывного «Зима» у них нет.",
                    autoNextNodeId = "n03_velsky_end"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_velsky_end", lineId = "2.11_04_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Отметьте время. Конец связи.",
                    hangUpPrimaryLine = true,
                    waitAction = DialogueWaitAction.WaitAllPlugsDisconnected,
                    actionHintText = "Вытащите шнур из коммутатора (ПКМ — вернуть на базу)",
                    autoNextNodeId = string.Empty
                }
            };

            EditorUtility.SetDirty(c);
            return c;
        }

        // === 2.12. Удар по Крутояру и финал Ночи 2 (04:52) ===
        private static CallScenarioAsset BuildCall212()
        {
            var c = InitCall("Call_2_12_Krutoyar_Shelling", "2.12", "2.12. Удар по Крутояру и финал Ночи 2",
                SubscriberId.Sokol2, SubscriberAmbientProfile.None, 4, 52, isCritical: true);
            c.autoStartWithoutRinging = true;
            c.postCallPauseSeconds = 0f;
            c.entryNodeId = "n01_shelling";

            c.nodes = new List<DialogueNodeData>
            {
                new DialogueNodeData
                {
                    nodeId = "n01_shelling",
                    setClockHour = 4, setClockMinute = 52,
                    speakerName = string.Empty, subtitleText = string.Empty,
                    triggerKrutoyarShellingClimax = true,
                    autoNextNodeId = "n02_ring_sokol2"
                },
                new DialogueNodeData
                {
                    nodeId = "n02_ring_sokol2",
                    speakerName = string.Empty, subtitleText = string.Empty,
                    waitAction = DialogueWaitAction.WaitIncomingRingAnswer,
                    expectedSubscriber = SubscriberId.Sokol2,
                    actionHintText = "Мигает «Сокол-2» — подключите шнур",
                    secondaryAmbientProfile = SubscriberAmbientProfile.TypewriterHQ,
                    secondaryAmbientVolume = 0.22f,
                    autoNextNodeId = "n03_velsky_check"
                },
                new DialogueNodeData
                {
                    nodeId = "n03_velsky_check", lineId = "2.12_01_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Маяк, Сокол-два. Вы на связи? Маяк?",
                    choices = new List<DialogueChoiceData>
                    {
                        new DialogueChoiceData { choiceText = "Маяк на связи.", nextNodeId = "n04_larin_online" }
                    }
                },
                new DialogueNodeData
                {
                    nodeId = "n04_larin_online", lineId = "2.12_02_larin",
                    speakerName = "ЛАРИН («Маяк»)", speakerColor = LarinColor,
                    subtitleText = "Маяк на связи.",
                    autoNextNodeId = "n05_velsky_final"
                },
                new DialogueNodeData
                {
                    nodeId = "n05_velsky_final", lineId = "2.12_03_velsky",
                    speakerName = "ВЕЛЬСКИЙ («Сокол-2»)", speakerColor = VelskyColor,
                    subtitleText = "Принято. Накрыли три квартала Крутояра, вас — мимо. Это не случайность: район они знают. Точное место — нет, иначе вас бы уже не было. Не называйте его никому и ни при каких обстоятельствах. Конец связи.",
                    stopSecondaryAmbient = true,
                    remoteHangUpPorts = new List<SubscriberId> { SubscriberId.Sokol2 },
                    postLineDelay = 1.2f,
                    autoNextNodeId = string.Empty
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
            c.nightNumber = 2;
            c.subscriberPort = port;
            c.isPlayerInitiatedOutgoing = false;
            c.proceduralAmbientProfile = ambient;
            c.callerAmbientVolume = 0.24f;
            c.scheduledHour = hour;
            c.scheduledMinute = minute;
            c.startImmediatelyInSequence = true;
            c.delayBeforeRingingSeconds = 2.5f;
            c.postCallPauseSeconds = 3.0f;
            c.patienceOverrideSeconds = 30f;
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
            {
                Directory.CreateDirectory(dir);
            }
            AssetDatabase.CreateAsset(created, assetPath);
            return created;
        }
    }
}
