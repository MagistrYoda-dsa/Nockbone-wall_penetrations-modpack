using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NockboneRusMod;

[BepInPlugin("com.nockbone.russian", "Nockbone Full Russian Localization", "2.0.0")]
public class Plugin : BasePlugin
{
    public static ManualLogSource LogSource;
    private static Dictionary<string, string> _exact = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<(Regex rx, string repl)> _patterns = new();
    private static readonly Regex _rxHeadlock = new(@"Headlock\s*\(hold:\s*squeeze\s*·\s*twice:\s*snap neck\s*·\s*([^:]+):\s*let go\)", RegexOptions.IgnoreCase);
    private static readonly Regex _rxCarrying = new(@"Carrying\s+(\d+/\d+)\.\s*Click a card to look at it; Take or double-click puts it in hand\.\s*1-9 switch\s*·\s*0 empty hand\s*·\s*([^\s·]+)\s+drop\s*·\s*([^\s·]+)\s+pick up", RegexOptions.IgnoreCase);
    private static readonly Regex _rxEmptyHold = new(@"EMPTY\s*·\s*HOLD\s+([^\s]+)", RegexOptions.IgnoreCase);
    private static readonly Regex _rxTapChamber = new(@"TAP\s+([^\s]+)\s+TO\s+CHAMBER", RegexOptions.IgnoreCase);
    private static readonly Regex _rxSyringePrefix = new(@"^Syringe\s*·\s*(.+)$", RegexOptions.IgnoreCase);
    private static readonly Regex _rxFullChart = new(@"([^\s·]+)\s+FOR\s+THE\s+FULL\s+CHART", RegexOptions.IgnoreCase);
    private static readonly Regex _rxFullMedView = new(@"([^\s:·]+):\s*full\s+medical\s+view", RegexOptions.IgnoreCase);
    private static readonly Regex _rxPlusMore = new(@"\+\s*(\d+)\s+MORE", RegexOptions.IgnoreCase);
    private static readonly Regex _rxMiddleSelect = new(@"Middle\s+click:\s*select\s*/\s*close", RegexOptions.IgnoreCase);
    private static readonly Regex _rxEmptyReload = new(@"Empty:\s*hold\s+([^\s]+)\s+to\s+reload", RegexOptions.IgnoreCase);
    private static Font _cyrillicFont;
    private static bool _inTranslate;

    private static readonly Dictionary<char, string> _rusToEngKey = new()
    {
        ['Й'] = "Q", ['Ц'] = "W", ['У'] = "E", ['К'] = "R", ['Е'] = "T", ['Н'] = "Y", ['Г'] = "U", ['Ш'] = "I", ['Щ'] = "O", ['З'] = "P", ['Х'] = "[", ['Ъ'] = "]",
        ['Ф'] = "A", ['Ы'] = "S", ['В'] = "D", ['А'] = "F", ['П'] = "G", ['Р'] = "H", ['О'] = "J", ['Л'] = "K", ['Д'] = "L", ['Ж'] = ";", ['Э'] = "'",
        ['Я'] = "Z", ['Ч'] = "X", ['С'] = "C", ['М'] = "V", ['И'] = "B", ['Т'] = "N", ['Ь'] = "M", ['Б'] = ",", ['Ю'] = ".",
        ['й'] = "Q", ['ц'] = "W", ['у'] = "E", ['к'] = "R", ['е'] = "T", ['н'] = "Y", ['г'] = "U", ['ш'] = "I", ['щ'] = "O", ['з'] = "P", ['х'] = "[", ['ъ'] = "]",
        ['ф'] = "A", ['ы'] = "S", ['в'] = "D", ['а'] = "F", ['п'] = "G", ['р'] = "H", ['о'] = "J", ['л'] = "K", ['д'] = "L", ['ж'] = ";", ['э'] = "'",
        ['я'] = "Z", ['ч'] = "X", ['с'] = "C", ['м'] = "V", ['и'] = "B", ['т'] = "N", ['ь'] = "M", ['б'] = ",", ['ю'] = "."
    };

    public override void Load()
    {
        LogSource = Log;
        InitDictionary();
        LoadExternalJson();

        var harmony = new Harmony("com.nockbone.russian");
        harmony.PatchAll();
        Log.LogInfo($"Nockbone Full Russian Localization v2.0 loaded! ({_exact.Count} entries)");
    }

    private static void LoadExternalJson()
    {
        try
        {
            string path = Path.Combine(Paths.PluginPath, "ru_RU.json");
            if (File.Exists(path))
            {
                var extra = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
                if (extra != null)
                    foreach (var kv in extra) _exact[kv.Key] = kv.Value;
            }
            else
            {
                File.WriteAllText(path, JsonSerializer.Serialize(_exact, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }));
            }
        }
        catch (Exception ex)
        {
            LogSource.LogWarning($"Could not load/save ru_RU.json: {ex.Message}");
        }
    }

    private static string MapKeyChar(string keyStr)
    {
        if (string.IsNullOrEmpty(keyStr)) return keyStr;
        string t = keyStr.Trim();
        if (t.Length == 1 && _rusToEngKey.TryGetValue(t[0], out string eng))
            return eng;
        return t;
    }

    private static string FixStandaloneKeycap(string input)
    {
        if (string.IsNullOrEmpty(input)) return null;
        string tr = input.Trim();
        // Single Cyrillic keycap badge (e.g. "П" -> "G", "А" -> "F", "К" -> "R")
        if (tr.Length == 1 && _rusToEngKey.TryGetValue(tr[0], out string eng))
            return eng;
        // "Shift Ч" -> "Shift X"
        if (tr.StartsWith("Shift ", StringComparison.OrdinalIgnoreCase) && tr.Length == 7 && _rusToEngKey.TryGetValue(tr[6], out string engShift))
            return "Shift " + engShift;
        // "Ш / MMB" -> "I / MMB"
        if (tr.Length >= 5 && _rusToEngKey.TryGetValue(tr[0], out string engCombo) && tr.Substring(1).StartsWith(" / "))
            return engCombo + tr.Substring(1);
        return null;
    }

    public static string Translate(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return input;

        // 1. Keycap badges ALWAYS become English QWERTY letters!
        string keycap = FixStandaloneKeycap(input);
        if (keycap != null) return keycap;

        // 2. Exact match (trimmed, also normalized multi-space)
        string trimmed = input.Trim();
        if (_exact.TryGetValue(trimmed, out string translated))
            return input.Replace(trimmed, translated);

        string norm = Regex.Replace(trimmed, @"\s+", " ");
        if (norm != trimmed && _exact.TryGetValue(norm, out string normTrans))
            return normTrans;

        // 3. Dynamic regex patterns (preserves numbers, converts embedded Russian keycaps to English!)
        string res = input;
        var mh = _rxHeadlock.Match(res);
        if (mh.Success)
            res = "Удушающий (зажать: душить · 2x: свернуть шею · " + MapKeyChar(mh.Groups[1].Value) + ": отпустить)";
        var mc = _rxCarrying.Match(res);
        if (mc.Success)
            res = "В инвентаре " + mc.Groups[1].Value + ". Клик — осмотр; Взять / 2x клик — в руку. 1-9 слоты · 0 пустая рука · " + MapKeyChar(mc.Groups[2].Value) + " выбросить · " + MapKeyChar(mc.Groups[3].Value) + " подобрать";
        var me = _rxEmptyHold.Match(res);
        if (me.Success)
            res = "ПУСТО · УДЕРЖ. " + MapKeyChar(me.Groups[1].Value);
        var mt = _rxTapChamber.Match(res);
        if (mt.Success)
            res = "НАЖМИ " + MapKeyChar(mt.Groups[1].Value) + " — ЗАТВОР";
        var ms = _rxSyringePrefix.Match(res.Trim());
        if (ms.Success)
        {
            string inner = ms.Groups[1].Value.Trim();
            res = "Шприц · " + (_exact.TryGetValue(inner, out string it) ? it : inner);
        }
        var mfc = _rxFullChart.Match(res);
        if (mfc.Success)
            res = _rxFullChart.Replace(res, MapKeyChar(mfc.Groups[1].Value) + " — ПОЛНАЯ МЕДКАРТА");
        var mfv = _rxFullMedView.Match(res);
        if (mfv.Success)
            res = _rxFullMedView.Replace(res, MapKeyChar(mfv.Groups[1].Value) + ": полный медосмотр");
        if (_rxPlusMore.IsMatch(res))
            res = _rxPlusMore.Replace(res, "+ ЕЩЁ $1");
        if (_rxMiddleSelect.IsMatch(res))
            res = _rxMiddleSelect.Replace(res, "СКМ / J: выбрать / закрыть");
        var mer = _rxEmptyReload.Match(res);
        if (mer.Success)
            res = "Пусто: зажми " + MapKeyChar(mer.Groups[1].Value) + " для перезарядки";

        foreach (var (rx, repl) in _patterns)
        {
            if (rx.IsMatch(res))
                res = rx.Replace(res, repl);
        }
        return res;
    }

    public static bool HasCyrillic(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if ((c >= 'А' && c <= 'я') || c == 'Ё' || c == 'ё')
                return true;
        }
        return false;
    }

    public static void EnsureCyrillicFont(Text text)
    {
        if (text == null) return;
        try
        {
            if (text.font != null && text.font.HasCharacter('А')) return;
            if (_cyrillicFont == null)
            {
                _cyrillicFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial", "Tahoma" }, 24);
                if (_cyrillicFont != null) UnityEngine.Object.DontDestroyOnLoad(_cyrillicFont);
            }
            if (_cyrillicFont != null)
                text.font = _cyrillicFont;
        }
        catch { }
    }

    [HarmonyPatch(typeof(Text), nameof(Text.text), MethodType.Setter)]
    public static class UiTextSetPatch
    {
        public static void Prefix(Text __instance, ref string value)
        {
            if (_inTranslate || string.IsNullOrEmpty(value)) return;
            _inTranslate = true;
            try
            {
                string t = Translate(value);
                if (t != value) value = t;
                if (HasCyrillic(value)) EnsureCyrillicFont(__instance);
            }
            finally { _inTranslate = false; }
        }
    }

    // Catches static / prefab / InputField placeholder texts set before setter hook
    [HarmonyPatch(typeof(Text), nameof(Text.OnEnable))]
    public static class UiTextEnablePatch
    {
        public static void Postfix(Text __instance)
        {
            if (_inTranslate || __instance == null) return;
            string cur = __instance.text;
            if (string.IsNullOrEmpty(cur)) return;
            string t = Translate(cur);
            if (t != cur)
            {
                _inTranslate = true;
                try
                {
                    __instance.text = t;
                    if (HasCyrillic(t)) EnsureCyrillicFont(__instance);
                }
                finally { _inTranslate = false; }
            }
        }
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.text), MethodType.Setter)]
    public static class TmpTextPatch
    {
        public static void Prefix(ref string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            string t = Translate(value);
            if (t != value) value = t;
        }
    }

    private static void InitDictionary()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // ===== MAIN MENU & NAVIGATION =====
            ["Play"] = "Играть",
            ["Singleplayer"] = "Одиночная игра",
            ["Play solo"] = "Одиночная игра",
            ["Multiplayer"] = "Мультиплеер",
            ["Online"] = "Онлайн",
            ["Settings"] = "Настройки",
            ["Options"] = "Настройки",
            ["Character"] = "Персонаж",
            ["Customize"] = "Кастомизация",
            ["What's New"] = "Что нового",
            ["Support"] = "Поддержка",
            ["Credits"] = "Авторы",
            ["Quit"] = "Выход",
            ["Exit"] = "Выход",
            ["Back"] = "Назад",
            ["Close"] = "Закрыть",
            ["Resume"] = "Продолжить",
            ["Pause"] = "Пауза",
            ["Main Menu"] = "Главное меню",
            ["Leave"] = "Покинуть",
            ["Disconnect"] = "Отключиться",
            ["Reconnect"] = "Переподключиться",
            ["Yes"] = "Да",
            ["No"] = "Нет",
            ["OK"] = "ОК",
            ["Cancel"] = "Отмена",
            ["Apply"] = "Применить",
            ["Save"] = "Сохранить",
            ["Reset"] = "Сброс",
            ["Reset to defaults"] = "Сбросить по умолчанию",
            ["Reset view"] = "Сбросить вид",
            ["Default"] = "По умолчанию",
            ["Confirm"] = "Подтвердить",
            ["Continue"] = "Продолжить",
            ["Choose a map"] = "Выбор карты",
            ["Host: choose a map"] = "Хост: выберите карту",

            // ===== ALL 12 MAPS & FULL DESCRIPTIONS =====
            ["Facility"] = "Комплекс",
            ["A ten-storey test complex round an open atrium: galleries, a lift, a catwalk with a drop, labs, cells and a morgue."] =
                "Десятиэтажный испытательный комплекс вокруг открытого атриума: галереи, лифт, мостик над пропастью, лаборатории, камеры и морг.",

            ["Tower"] = "Башня",
            ["Fifty metres of concrete in a container yard: ten floors round an open shaft, and a crane to climb. Start on the roof."] =
                "Пятьдесят метров бетона на контейнерной площадке: десять этажей вокруг открытой шахты и кран, на который можно залезть. Старт на крыше.",

            ["Subway"] = "Метро",
            ["An express station under a city street: platforms, tunnels and a train through every minute. Up top, a gas station and the road."] =
                "Станция метро под городской улицей: платформы, туннели и поезд каждую минуту. Наверху — заправка и дорога.",

            ["Factory"] = "Мясокомбинат",
            ["A meat plant at the top of a 100 m tower: grinders, belts, an atrium of catwalks and a balcony round it all. The street is a long way down."] =
                "Мясокомбинат на вершине 100-метровой башни: мясорубки, конвейеры, атриум с мостками и балкон по периметру. До улицы лететь далеко.",

            ["Frogger"] = "Шоссе (Frogger)",
            ["Six lanes of traffic that never stops, and a footbridge 25 m above it with a gap in the railing. Get across."] =
                "Шесть полос безостановочного движения и пешеходный мост на высоте 25 м с проёмом в перилах. Попробуй перебраться.",

            ["Backroads"] = "Просёлок",
            ["A winding two-lane road through wooded hills, dead-ending at both ends, and a log cabin up a dirt driveway."] =
                "Извилистая двухполосная дорога среди лесистых холмов с тупиками на обоих концах и бревенчатая хижина у грунтового съезда.",

            ["Moving Train"] = "Поезд в движении",
            ["A subway car racing through a tunnel that never ends. The doors open. The pillars come by at 75 km/h."] =
                "Вагон метро, несущийся по бесконечному туннелю. Двери открыты. Колонны проносятся на скорости 75 км/ч.",

            ["Frontline"] = "Линия фронта",
            ["Two trench lines across a cratered no-man's-land, shell-torn concrete towers behind each. Wire, mud and a grey dawn."] =
                "Две линии окопов по краям изрытой воронками ничейной земли и разбитые снарядами бетонные башни. Колючая проволока, грязь и серый рассвет.",

            ["Lost In Space"] = "Затерянный в космосе",
            ["A derelict station adrift. Dark corridors, dead terminals, and an airlock out to the vacuum, where nothing breathes and nothing is heard."] =
                "Заброшенная станция в дрейфе. Тёмные коридоры, мёртвые терминалы и шлюз в вакуум, где нет ни воздуха, ни звуков.",

            ["The Block"] = "Квартал",
            ["A walled suburb round one four-way stop: four houses, a three-storey apartment block, a gas station and a Dickdonalds with its drive-thru. Every door opens."] =
                "Огороженный пригород вокруг перекрёстка: четыре дома, трёхэтажка, заправка и закусочная Dickdonalds с автораздачей. Открывается каждая дверь.",

            ["Prison"] = "Тюрьма",
            ["A walled state prison: a barred main gate off the parking lot, a guard tower, a yard with a court and weights, and two tiers of cells. Every cell door slides."] =
                "Огороженная государственная тюрьма: решётчатые ворота у парковки, вышка охраны, двор с площадкой и штангами, два яруса камер с раздвижными дверями.",

            ["Duga Desert"] = "Пустыня Дуга",
            ["A fenced research site out in the Duga dunes: towers joined by catwalks 12 m up, some without railings, and a nine-level bunker under it all, round an atrium that drops through every level."] =
                "Огороженный научный объект в дюнах Дуги: башни, соединённые мостками на высоте 12 м (местами без перил), и девятиуровневый бункер под ними со сквозным атриумом.",

            ["Oak Avenue, north"] = "Оук-авеню, север",
            ["Maple Street, east"] = "Мэйпл-стрит, восток",
            ["Back yards"] = "Задние дворы",
            ["Back rooms"] = "Подсобки",

            // ===== MULTIPLAYER & LOBBY =====
            ["Host"] = "Создать игру",
            ["Host Game"] = "Создать игру",
            ["Create Room"] = "Создать комнату",
            ["Create Lobby"] = "Создать лобби",
            ["Join"] = "Присоединиться",
            ["Join Game"] = "Войти в игру",
            ["Join Room"] = "Войти в комнату",
            ["Room Code"] = "Код комнаты",
            ["Lobby Code"] = "Код лобби",
            ["Copy"] = "Копировать",
            ["Copied"] = "Скопировано",
            ["Show"] = "Показать",
            ["Hide"] = "Скрыть",
            ["Public"] = "Публичная",
            ["Private"] = "Приватная",
            ["Friends Only"] = "Только для друзей",
            ["Players"] = "Игроки",
            ["Player List"] = "Список игроков",
            ["Kick"] = "Кикнуть",
            ["Ban"] = "Забанить",
            ["Mute"] = "Заглушить",
            ["Unmute"] = "Включить звук",
            ["Ready"] = "Готов",
            ["Start"] = "Начать",
            ["Start Match"] = "Начать матч",
            ["Maps"] = "Карты",
            ["Map"] = "Карта",
            ["Modes"] = "Режимы",
            ["Mode"] = "Режим",
            ["Match"] = "Матч",
            ["Sandbox"] = "Песочница",
            ["No rounds, no rules. Spawn any gun, tool, vehicle or Pip, build contraptions and try them out on each other."] =
                "Без раундов и правил. Спавните любое оружие, инструменты, транспорт или Пипов, стройте механизмы и проверяйте их друг на друге.",
            ["Teams"] = "Команды",
            ["Team"] = "Команда",
            ["Spectate"] = "Наблюдать",
            ["Kill"] = "Убить",
            ["Respawn"] = "Возродиться",
            ["Clean Up"] = "Очистить карту",
            ["Clear"] = "Очистить",
            ["Sky"] = "Небо и погода",
            ["Weather"] = "Погода",
            ["Time"] = "Время",
            ["Rules"] = "Правила",
            ["Vote"] = "Голосование",

            // ===== SPAWN MENU CATEGORIES, SUBHEADERS & SPECS =====
            ["Spawn"] = "Спавн",
            ["Spawn Menu"] = "Меню спавна",
            ["Search"] = "Поиск",
            ["Search..."] = "Поиск...",
            ["Search every item..."] = "Поиск по всем предметам...",
            ["Search every feature and item"] = "Поиск функций и предметов",
            ["Take"] = "Взять",
            ["Equip"] = "Взять",
            ["Drop"] = "Выбросить",
            ["All"] = "Все",
            ["Guns"] = "Огнестрел",
            ["Firearms"] = "Огнестрел",
            ["Firearm"] = "Огнестрельное",
            ["Weapons"] = "Оружие",
            ["Pistols"] = "Пистолеты",
            ["Handguns"] = "Пистолеты",
            ["Revolvers"] = "Револьверы",
            ["Submachine guns"] = "Пистолеты-пулемёты",
            ["SMGs"] = "Пистолеты-пулемёты",
            ["Shotguns"] = "Дробовики",
            ["Rifles"] = "Винтовки",
            ["Machine Guns"] = "Пулемёты",
            ["Heavy"] = "Тяжёлое",
            ["Launchers"] = "Гранатомёты",
            ["Special"] = "Особое",
            ["Specialty"] = "Специальное",
            ["Snipers"] = "Снайперские",
            ["Melee"] = "Ближний бой",
            ["Blades"] = "Холодное",
            ["Blunt"] = "Ударное",
            ["Explosives"] = "Взрывчатка",
            ["Grenades"] = "Гранаты",
            ["Bombs"] = "Бомбы",
            ["Fireworks"] = "Фейерверки",
            ["Air strikes"] = "Авиаудары",
            ["Tools"] = "Инструменты",
            ["Tool"] = "Инструмент",
            ["Cleaning"] = "Уборка",
            ["Lights & vision"] = "Свет и оптика",
            ["Vehicle"] = "Транспорт",
            ["Gadgets"] = "Гаджеты",
            ["Restraints"] = "Ограничители",
            ["Medical"] = "Медицина",
            ["Medicine"] = "Медицина",
            ["Syringe"] = "Шприцы",
            ["Syringes"] = "Шприцы",
            ["Drugs"] = "Препараты",
            ["Drinks"] = "Напитки",
            ["Alcohol"] = "Алкоголь",
            ["Soft drinks"] = "Безалкогольные",
            ["Clothing"] = "Одежда",
            ["Armor"] = "Броня",
            ["Gear"] = "Снаряжение",
            ["Constructs"] = "Конструкции",
            ["Props"] = "Предметы",
            ["Vehicles"] = "Транспорт",
            ["Pips"] = "Пипы (NPC)",
            ["Allow All"] = "Разрешить всё",
            ["Block All"] = "Запретить всё",

            // SpawnMenu Specs & Preview
            ["TYPE"] = "ТИП",
            ["AMMUNITION"] = "БОЕПРИПАСЫ",
            ["FIRE MODE"] = "РЕЖИМ ОГНЯ",
            ["FIRE RATE"] = "СКОРОСТРЕЛЬНОСТЬ",
            ["MAG/CLIP HOLD"] = "МАГАЗИН",
            ["RELOAD"] = "ПЕРЕЗАРЯДКА",
            ["SPREAD"] = "РАЗБРОС",
            ["EFFECT"] = "ЭФФЕКТ",
            ["USE"] = "ПРИМЕНЕНИЕ",
            ["CALIBRE"] = "КАЛИБР",
            ["CALIBER"] = "КАЛИБР",
            ["DAMAGE"] = "УРОН",
            ["REACH"] = "ДАЛЬНОСТЬ",
            ["Semi-automatic"] = "Полуавтомат",
            ["Semi-Auto"] = "Полуавтомат",
            ["Full-automatic"] = "Автоматический",
            ["Full-Auto"] = "Автомат",
            ["Automatic"] = "Автомат",
            ["Single shot"] = "Одиночный",
            ["Single-shot"] = "Одиночный",
            ["Bolt-action"] = "Скользящий затвор",
            ["Pump-action"] = "Помповый",
            ["Lever-action"] = "Рычажный",
            ["Break-action"] = "Переломный",
            ["Consume"] = "Употребление",
            ["Smokable"] = "Курение",
            ["Drag: turn · Right-drag: move · Wheel: zoom"] = "ЛКМ: вращать · ПКМ: двигать · Колесо: зум",

            // ===== ALL 159 VANILLA ITEMS + ANTON CHIGURH WEAPONS + TACTICAL GEAR =====
            ["Chigurh Shotgun (Suppressed)"] = "Дробовик Чигура",
            ["Chigurh Air Tank Stunner"] = "Пневмобаллон Чигура",
            ["Active Tactical Headset"] = "Активные наушники",
            ["Tactical Shooting Glasses"] = "Тактические очки",
            ["Glock 19"] = "Глок 19",
            ["Glock 17"] = "Глок 17",
            ["AK"] = "АК",
            ["Shotgun"] = "Дробовик",
            [".308 Sniper"] = "Снайперская .308",
            ["Machete"] = "Мачете",
            ["Gravity Gun"] = "Гравипушка",
            ["Bandage"] = "Бинт",
            ["Tourniquet"] = "Жгут",
            ["Adrenaline"] = "Адреналин",
            ["Cannabis"] = "Каннабис",
            ["Featherweight"] = "Невесомость",
            ["Mendrex"] = "Мендрекс (заживление)",
            ["Lullium"] = "Луллиум (седатив)",
            ["Lumen"] = "Люмен (свечение)",
            ["Rigor"] = "Ригор (окоченение)",
            ["Thinwater"] = "Разжижитель крови",
            ["Twitch"] = "Судорогин (Twitch)",
            ["Cigarette"] = "Сигарета",
            ["Joint"] = "Косяк",
            ["Lighter"] = "Зажигалка",
            ["Handcuffs"] = "Наручники",
            ["Blood syringe"] = "Шприц с кровью",
            ["Empty syringe"] = "Пустой шприц",
            ["DMT"] = "ДМТ",
            ["LSD"] = "ЛСД",
            ["Frag grenade"] = "Осколочная граната",
            ["Screwdriver"] = "Отвёртка",
            ["C4"] = "Заряд C4",
            ["C4 Detonator"] = "Детонатор C4",
            ["Fentanyl"] = "Фентанил",
            ["Empty bottle"] = "Пустая бутылка",
            ["Soda"] = "Газировка",
            ["Narcan"] = "Наркан (антидот)",
            ["MP5"] = "MP5",
            ["Uzi"] = "Узи",
            ["Revolver"] = "Револьвер",
            ["Desert Eagle"] = "Desert Eagle",
            ["Heavy Machine Gun"] = "Тяжёлый пулемёт",
            ["Baseball Bat"] = "Бейсбольная бита",
            ["Vape Cart"] = "Вейп",
            ["Gauze"] = "Марля",
            ["Water Hose"] = "Водяной шланг",
            ["Towel"] = "Полотенце",
            ["Molotov"] = "Коктейль Молотова",
            ["Flamethrower"] = "Огнемёт",
            ["Pipe bomb"] = "Самодельная бомба",
            ["Sticky bomb"] = "Бомба-липучка",
            ["Cluster bomb"] = "Кассетная бомба",
            ["Proximity mine"] = "Мина с датчиком",
            ["Barrel bomb"] = "Бочка-бомба",
            ["Nuke"] = "Ядерная бомба",
            ["Rope"] = "Верёвка",
            ["Noose"] = "Петля",
            ["Straps"] = "Ремни",
            ["Guillotine"] = "Гильотина",
            ["Executioner's chair"] = "Стул палача",
            ["Kitchen knife"] = "Кухонный нож",
            ["Firework rocket"] = "Ракета-фейерверк",
            ["Firecrackers"] = "Петарды",
            ["Firework fountain"] = "Фонтан-фейерверк",
            ["Scrub Brush"] = "Щётка",
            ["Wheelchair"] = "Инвалидное кресло",
            ["Longsword"] = "Длинный меч",
            ["Stocks"] = "Колодки",
            ["Gurney"] = "Каталка",
            ["Treadmill"] = "Беговая дорожка",
            ["Chain hoist"] = "Цепная лебёдка",
            ["Launch pad"] = "Прыжковая платформа",
            ["Glass pane"] = "Стеклянная панель",
            ["Go-Kart"] = "Карт (Go-Kart)",
            ["Gas Pump"] = "Бензоколонка",
            ["Car key"] = "Ключ от машины",
            ["Jerry can"] = "Канистра",
            ["Zipline"] = "Зиплайн",
            ["Go-Kart key"] = "Ключ от карта",
            ["Dildo Bat"] = "Резиновая дубинка",
            ["Katana"] = "Катана",
            ["Flashlight"] = "Фонарик",
            ["Head Lamp"] = "Налобный фонарь",
            ["Grapple"] = "Крюк-кошка",
            ["Space Suit"] = "Скафандр",
            ["Lazarine"] = "Лазарин (воскрешение)",
            ["Regenix"] = "Регеникс (полное исцеление)",
            ["Draco"] = "Draco (укороченный АК)",
            ["FPV drone"] = "FPV-дрон",
            ["Drone controller"] = "Пульт от дрона",
            ["Light carrier"] = "Лёгкий бронежилет",
            ["Plate carrier"] = "Плитник",
            ["Heavy carrier"] = "Тяжёлый бронежилет",
            ["Juggernaut suit"] = "Костюм Джаггернаута",
            ["Big firework rocket"] = "Большой фейерверк",
            ["Giant firework rocket"] = "Гигантский фейерверк",
            ["Flutter rocket"] = "Вертлявая ракета",
            ["Barrett M82"] = "Barrett M82",
            ["M4A1"] = "M4A1",
            ["Axe"] = "Топор",
            ["Saw"] = "Пила",
            ["Hammer"] = "Молоток",
            [".38 Snub Revolver"] = "Револьвер .38 (короткий)",
            ["Double-barrel Shotgun"] = "Двустволка",
            ["GL-06 Grenade Launcher"] = "Гранатомёт GL-06",
            ["LP-34 Flare Gun"] = "Сигнальный пистолет LP-34",
            ["Taser"] = "Электрошокер",
            ["Nail Gun"] = "Гвоздомёт",
            ["Crossbow"] = "Арбалет",
            ["Henry Lever-action"] = "Винтовка Henry",
            ["Minigun"] = "Миниган",
            ["M14"] = "M14",
            ["M16A4"] = "M16A4",
            ["P90"] = "P90",
            ["Skorpion vz. 61"] = "Skorpion vz. 61",
            ["SKS"] = "СКС",
            ["Cocaine"] = "Кокаин",
            ["Meth"] = "Мет",
            ["Defibrillator"] = "Дефибриллятор",
            ["Energy Drink"] = "Энергетик",
            ["Bomb"] = "Бомба",
            ["Mortar shell"] = "Миномётная мина",
            ["Cautery Pen"] = "Прижигатель",
            ["Ibeprofing"] = "Ибупрофен",
            ["Night Vision Goggles"] = "Очки ночного видения (ПНВ)",
            ["Suicide vest"] = "Пояс смертника",
            ["Gag"] = "Кляп",
            ["Hood"] = "Мешок на голову",
            ["Spray paint"] = "Баллончик с краской",
            ["Zombie syringe"] = "Зомби-шприц",
            ["Wrench"] = "Гаечный ключ",
            ["Chainsaw"] = "Бензопила",
            ["Cast"] = "Гипс",
            ["Tactical Splint"] = "Тактическая шина",
            ["Splint"] = "Шина",
            ["RPG-7"] = "РПГ-7",
            ["Blindfold"] = "Повязка на глаза",
            ["Morphine"] = "Морфин",
            ["Air strike (missile)"] = "Авиаудар (ракета)",
            ["Air strike (bomb run)"] = "Авиаудар (ковровая бомбёжка)",
            ["Air strike (napalm)"] = "Авиаудар (напалм)",
            ["TB syringe"] = "Шприц с туберкулёзом",
            ["Tool gun"] = "Тулган (клонер)",
            ["Air strike (machine gun)"] = "Авиаудар (вертолёт-пулемёт)",
            ["Laser Tool"] = "Лазерный резак",
            ["Ladder"] = "Лестница",
            ["Beast syringe"] = "Шприц Зверя",
            ["Light helmet"] = "Лёгкий шлем",
            ["Plate helmet"] = "Тактический шлем",
            ["Heavy helmet"] = "Тяжёлый шлем",
            ["Juggernaut helmet"] = "Шлем Джаггернаута",
            ["Armor stand"] = "Стойка для брони",
            ["Zombie cure"] = "Антидот от зомби",
            ["Crusher"] = "Пресс-дробилка",
            ["Tommy Gun"] = "Томми-ган",
            ["Blunderbuss"] = "Мушкетон",
            ["Tranquillizer Gun"] = "Транквилизатор",
            ["Body Camera"] = "Нагрудная камера",
            ["Sawtable"] = "Циркулярная пила",
            ["Pip syringe"] = "Шприц маскировки под Пипа",
            ["Handcuff Key"] = "Ключ от наручников",
            ["Titan syringe"] = "Шприц Титана",

            // ===== SYRINGE & ITEM DESCRIPTIONS =====
            ["A sedative: the body goes limp, the heart slows and pain fades for about two minutes. Two or more stop the breathing."] =
                "Седативное: тело обмякает, пульс замедляется, боль уходит на ~2 минуты. Две и более дозы останавливают дыхание.",
            ["A transfusion: puts 450 mL of blood back into them over about a minute."] =
                "Переливание: восполняет 450 мл крови примерно за минуту.",
            ["A very strong opioid: blocks nearly all pain, slows heart and breathing. Just over one syringe stops the breathing; Narcan reverses it."] =
                "Мощнейший опиоид: блокирует почти всю боль, замедляет пульс и дыхание. Чуть больше одного шприца останавливает дыхание; снимается Нарканом.",
            ["An opioid: masks most pain and slows the breathing a little for several minutes. Past two doses it stops the breathing; Narcan reverses it."] =
                "Опиоид: глушит большую часть боли и слегка замедляет дыхание на несколько минут. Более двух доз останавливают дыхание; снимается Нарканом.",
            ["Antiviral: clears the zombie infection, turns a live zombie back, and keeps the virus from taking hold for a couple of minutes."] =
                "Антивирус: очищает от зомби-инфекции, возвращает живого зомби в норму и защищает от вируса на пару минут.",
            ["Heals the body completely, as if nothing happened: wounds grow back, blood washes off, burns fade. It raises the dead and cures TB too."] =
                "Полностью исцеляет тело: раны затягиваются, кровь и ожоги исчезают. Воскрешает мёртвых и лечит туберкулёз.",
            ["Heals: bleeding slows, wounds clot and close, blood comes back and shock eases over a few minutes. Over two doses it harms."] =
                "Лечит: замедляет кровотечение, затягивает раны, восполняет кровь и снимает шок за пару минут. Свыше двух доз — вредно.",
            ["In a player: turns them into a Pip, undercover, for about six minutes. Does nothing to a Pip."] =
                "На игроке: маскирует под обычного Пипа примерно на 6 минут. На Пипах не действует.",
            ["Infects them with TB: over about five minutes a cough turns to bloody fits that can choke them. Mendrex holds it; Regenix cures it."] =
                "Заражает туберкулёзом: за ~5 минут кашель переходит в кровавые приступы удушья. Мендрекс сдерживает, Регеникс лечит.",
            ["Locks the muscles stiff and strong, holding the body rigid even out cold, for about 90 s. Overdosed, it harms."] =
                "Сковывает мышцы в жёстком тонусе, удерживая тело прямым даже без сознания (~90 с). Передозировка опасна.",
            ["Makes the body glow brightly in the serum's colour for about four minutes. Harmless."] =
                "Заставляет тело ярко светиться цветом сыворотки около 4 минут. Безвредно.",
            ["Takes most of the body's weight away for about 90 s, so it floats and drifts. Past two doses it lifts off the ground."] =
                "Убирает почти весь вес тела на ~90 с, заставляя парить. Более двух доз поднимают в воздух.",
            ["Thins the blood: wounds bleed two and a half times as fast and barely clot for a few minutes. Mendrex blunts it."] =
                "Разжижает кровь: раны кровоточат в 2.5 раза сильнее и почти не свёртываются несколько минут. Мендрекс ослабляет эффект.",
            ["A heavy trip for about two minutes: faster heart, weaker limbs; a player also sees colours cycle and the room warp. Overdosed, it seizes."] =
                "Сильный трип на ~2 минуты: учащённый пульс, слабость в теле, переливание цветов и искажение пространства. При передозировке — судороги.",
            ["A mild high: limbs go a little weak and some pain dulls for a few minutes. One syringe is a light dose."] =
                "Лёгкий эффект на пару минут: тело слегка расслабляется, боль немного притупляется. Один шприц — лёгкая доза.",
            ["A stimulant: faster heart, more strength and violent twitching for about 90 s. Two strain the heart and can stop it; worse with adrenaline."] =
                "Стимулятор: учащённый пульс, прилив сил и сильные судороги на ~90 с. Две дозы перегружают сердце и могут его остановить; с адреналином опаснее.",
            ["Draws a unit of blood (450 mL) out of whoever it goes in; it is then a full blood syringe."] =
                "Забирает 450 мл крови у того, кому вколот, превращаясь в полный шприц с кровью.",
            ["Infects them with the zombie virus: the skin greys and in about 25 s they turn and hunt the living. A corpse gets up as one."] =
                "Заражает зомби-вирусом: кожа сереет, и через ~25 с цель превращается в зомби. Поднимает даже трупы.",
            ["Opioid antidote: all but cancels fentanyl and morphine in the blood, so breathing comes back. Little effect on its own."] =
                "Антидот от опиоидов: нейтрализует фентанил и морфин в крови, возвращая дыхание. Сам по себе почти не действует.",
            ["Races the heart, masks most pain and adds strength for about a minute, then a weak crash. Two at once strain the heart and can stop it."] =
                "Разгоняет сердце, глушит боль и даёт силу на ~1 минуту, затем наступает упадок сил. Две дозы сразу могут остановить сердце.",
            ["You're a Titan for two minutes: no sprinting, no items. Punch hard, rip limbs off, throw far."] =
                "Превращает в Титана на 2 минуты: без бега и предметов, но сокрушительные удары, отрыв конечностей и дальние броски.",
            ["An injection of any of the game's chemicals, as the syringe gives it."] =
                "Инъекция любого препарата в игре, вводимая шприцем.",
            ["A whole bottle of alcohol in the blood."] =
                "Целая бутылка алкоголя в крови.",
            ["Set off your C4 and suicide vests"] = "Подрывает ваши заряды C4 и пояса смертника",
            ["Put a cast on (holds a break)"] = "Наложить гипс (фиксирует перелом)",
            ["Lights the way"] = "Освещает путь",
            ["gunship air strike: a helicopter circles and fires its machine gun at the target"] = "Авиаудар: вертолёт кружит и обстреливает цель из пулемёта",
            ["laser tool that cuts bodies at any angle"] = "Лазерный резак, разрезающий тела под любым углом",

            // ===== CONTROLS / HELP OVERLAY =====
            ["ITEMS"] = "ПРЕДМЕТЫ",
            ["Carried items"] = "Предметы в инвентаре",
            ["Empty hand (again: fists / hand)"] = "Пустая рука (повторно: кулаки / рука)",
            ["Drop item"] = "Выбросить предмет",
            ["Pick up"] = "Подобрать",
            ["Smoke: hold draw, tap auto"] = "Курить: зажать — затяжка, нажать — авто",
            ["YOURSELF"] = "ПЕРСОНАЖ",
            ["Check yourself (hold)"] = "Панель здоровья (открыть / закрыть)",
            ["Go limp"] = "Упасть (рэгдолл)",
            ["Urinate (hold)"] = "Справить нужду (удерживать)",
            ["Fly (noclip)"] = "Полёт (noclip)",
            ["Free camera"] = "Свободная камера",
            ["Night vision down / up (worn)"] = "ПНВ опустить / поднять (надет)",
            ["Night vision goggles off"] = "Выключить ПНВ",
            ["Body camera: chest / head / side view (worn)"] = "Нагрудная камера: грудь / голова / сбоку",
            ["Body camera off"] = "Выключить нагрудную камеру",
            ["Body camera live view (worn)"] = "Просмотр нагрудной камеры",
            ["Actions: hands up, wave..."] = "Действия: руки вверх, помахать...",
            ["Tap: rack · hold: reload"] = "Нажать: передёрнуть · зажать: перезарядка",
            ["Fire mode: semi / auto"] = "Режим огня: одиночный / авто",
            ["Stab (blade)"] = "Удар клинком (колющий)",
            ["Kick (hold: power kick)"] = "Пинок (зажать: сильный пинок)",
            ["Weapon on yourself, or at a hostage's head (then LMB)"] = "Оружие на себя или к голове заложника (затем ЛКМ)",
            ["Revolver: turn / hold: spin"] = "Револьвер: провернуть / зажать: крутить барабан",
            ["Bite (as a zombie)"] = "Укусить (за зомби)",
            ["Customize weapon (attachments)"] = "Кастомизация оружия (обвесы)",
            ["Gun flashlight / laser on / off"] = "Фонарик / лазер на оружии вкл / выкл",
            ["Direct the Pip aimed at"] = "Указать действие Пипу в прицеле",
            ["Select a Pip or body"] = "Выбрать Пипа или тело",
            ["Spawn Pip"] = "Заспавнить Пипа",
            ["Revive"] = "Оживить",
            ["Despawn"] = "Удалить",
            ["Despawn all"] = "Удалить всех",
            ["X-ray"] = "Рентген",
            ["X-ray all"] = "Рентген всех",
            ["Medical view"] = "Медицинский осмотр",
            ["Freeze time"] = "Остановить время",
            ["Slow-mo"] = "Замедление времени",
            ["Step one frame (frozen)"] = "Шаг на 1 кадр (на паузе)",
            ["MENU"] = "МЕНЮ",
            ["Menu"] = "Меню",
            ["Close this list"] = "Закрыть этот список",

            // ===== CONDITION, VITALS & HUD =====
            ["YOUR CONDITION"] = "ВАШЕ СОСТОЯНИЕ",
            ["UNHURT"] = "ЗДОРОВ",
            ["INJURED"] = "РАНЕН",
            ["CRITICAL"] = "КРИТИЧЕСКОЕ",
            ["DEAD"] = "МЁРТВ",
            ["OUT COLD"] = "БЕЗ СОЗНАНИЯ",
            ["OUT OF AMMO"] = "НЕТ ПАТРОНОВ",
            ["OUT OF BREATH"] = "ЗАДЫХАЕТЕСЬ",
            ["OVERDOSE"] = "ПЕРЕДОЗИРОВКА",
            ["HALLUCINATING"] = "ГАЛЛЮЦИНАЦИИ",
            ["BLOOD LOST"] = "ПОТЕРЯ КРОВИ",
            ["PAIN"] = "БОЛЬ",
            ["WOUNDS · NONE FOUND"] = "РАНЫ · НЕ ОБНАРУЖЕНО",
            ["WOUNDS"] = "РАНЫ",
            ["NONE FOUND"] = "НЕ ОБНАРУЖЕНО",
            ["VITALS · YOU"] = "ПОКАЗАТЕЛИ · ВЫ",
            ["VITALS"] = "ПОКАЗАТЕЛИ",
            ["STABLE"] = "СТАБИЛЬНО",
            ["UNSTABLE"] = "НЕСТАБИЛЬНО",
            ["HEART"] = "ПУЛЬС",
            ["BPM"] = "УД/МИН",
            ["Hand"] = "Рука",
            ["Fists"] = "Кулаки",
            ["SEMI"] = "ОДИН.",
            ["AUTO"] = "АВТО",
            ["SAFE"] = "ПРЕД.",
            ["none"] = "нет",
            ["mild"] = "слабая",
            ["moderate"] = "умеренная",
            ["severe"] = "сильная",
            ["extreme"] = "нестерпимая",
            ["Health"] = "Здоровье",
            ["Stamina"] = "Выносливость",
            ["Ammo"] = "Патроны",
            ["Reloading"] = "Перезарядка",
            ["Empty"] = "Пусто",
            ["KEYS"] = "КЛАВИШИ",
            ["PATIENT"] = "ПАЦИЕНТ",
            ["TRIAGE"] = "ОСМОТР",
            ["VOLUME"] = "ОБЪЁМ",
            ["BLEED"] = "КРОВОТЕЧЕНИЕ",
            ["CONDITION"] = "СОСТОЯНИЕ",
            ["LIFE"] = "ЖИЗНЬ",
            ["ALIVE"] = "ЖИВ",
            ["MIND"] = "СОЗНАНИЕ",
            ["AWAKE"] = "В СОЗНАНИИ",
            ["POSTURE"] = "ПОЗА",
            ["WALKING"] = "ИДЁТ",
            ["STANDING"] = "СТОИТ",
            ["LYING"] = "ЛЕЖИТ",
            ["BREATHING"] = "ДЫХАНИЕ",
            ["BREATHING NORMALLY"] = "ДЫШИТ НОРМАЛЬНО",
            ["PART"] = "ЧАСТЬ ТЕЛА",
            ["INJURY"] = "ТРАВМА",
            ["NO INJURIES FOUND"] = "ТРАВМ НЕ ОБНАРУЖЕНО",
            ["Middle click: select / close"] = "СКМ / J: выбрать / закрыть",
            ["M: full medical view"] = "M: полный медосмотр",
            ["CRITICAL IN"] = "ДО КРИТ. СОСТ.",
            ["DECEASED"] = "МЁРТВ",
            ["IMMEDIATE"] = "КРИТИЧНО",
            ["DELAYED"] = "СРЕДНЕЙ ТЯЖ.",
            ["SERIOUS"] = "ТЯЖЁЛОЕ",
            ["MINOR"] = "ЛЁГКИЕ РАНЫ",
            ["EXPECTANT"] = "ТЕРМИНАЛЬНО",
            ["NOT BREATHING"] = "НЕ ДЫШИТ",
            ["LABOURED"] = "ТЯЖЁЛОЕ",
            ["LABOURED BREATHING"] = "ТЯЖЁЛОЕ ДЫХАНИЕ",
            ["SHALLOW"] = "ПОВЕРХНОСТНОЕ",
            ["SHALLOW BREATHING"] = "ПОВЕРХНОСТНОЕ ДЫХАНИЕ",
            ["GASPING"] = "ЗАДЫХАЕТСЯ",
            ["CHOKING"] = "УДУШЬЕ",
            ["DOWNED"] = "СБИТ С НОГ",
            ["UNCONSCIOUS"] = "БЕЗ СОЗНАНИЯ",
            ["LIMBS"] = "КОНЕЧНОСТИ",
            ["IN THE BLOOD"] = "В КРОВИ",
            ["LEVEL"] = "УРОВЕНЬ",
            ["HEAD"] = "ГОЛОВА",
            ["NECK"] = "ШЕЯ",
            ["CHEST"] = "ГРУДЬ",
            ["ABDOMEN"] = "ЖИВОТ",
            ["PELVIS"] = "ТАЗ",
            ["TORSO"] = "ТОРС",
            ["L ARM"] = "ЛЕВ. РУКА",
            ["R ARM"] = "ПРАВ. РУКА",
            ["L LEG"] = "ЛЕВ. НОГА",
            ["R LEG"] = "ПРАВ. НОГА",
            ["LEFT UPPER ARM"] = "ЛЕВОЕ ПЛЕЧО",
            ["RIGHT UPPER ARM"] = "ПРАВОЕ ПЛЕЧО",
            ["LEFT LOWER ARM"] = "ЛЕВОЕ ПРЕДПЛЕЧЬЕ",
            ["RIGHT LOWER ARM"] = "ПРАВОЕ ПРЕДПЛЕЧЬЕ",
            ["LEFT HAND"] = "ЛЕВАЯ КИСТЬ",
            ["RIGHT HAND"] = "ПРАВАЯ КИСТЬ",
            ["LEFT THIGH"] = "ЛЕВОЕ БЕДРО",
            ["RIGHT THIGH"] = "ПРАВОЕ БЕДРО",
            ["LEFT SHIN"] = "ЛЕВАЯ ГОЛЕНЬ",
            ["RIGHT SHIN"] = "ПРАВАЯ ГОЛЕНЬ",
            ["LEFT FOOT"] = "ЛЕВАЯ СТОПА",
            ["RIGHT FOOT"] = "ПРАВАЯ СТОПА",
            ["SEVERED"] = "ОТОРВАНО",
            ["HEART RATE UP, PAIN MASKED, STRONGER"] = "ПУЛЬС ВЫШЕ, БОЛЬ ПРИТУПЛЕНА, СИЛА+",
            ["Grab"] = "Взять",
            ["Push"] = "Толкнуть",
            ["Hold LMB"] = "Зажать ЛКМ",
            ["LMB on tourniquet"] = "ЛКМ по жгуту",
            ["Drag: tighten / loosen"] = "Тянуть: затянуть / ослабить",
            ["Direct a Pip"] = "Приказ Пипу",

            // ===== WEAPON CUSTOMIZER =====
            ["Weapon Customizer"] = "Кастомизация оружия",
            ["Attachments"] = "Обвесы",
            ["Muzzle"] = "Дуло",
            ["Optic"] = "Прицел",
            ["Rail"] = "Планка",
            ["Grip"] = "Рукоять",
            ["Foregrip"] = "Цевьё / Рукоять",
            ["Magazine"] = "Магазин",
            ["None"] = "Нет",
            ["Iron"] = "Мушка",
            ["Iron Sights"] = "Механический прицел",
            ["Suppressor"] = "Глушитель",
            ["Compensator"] = "Компенсатор",
            ["Red Dot"] = "Коллиматор",
            ["Holo"] = "Голографический",
            ["Scope"] = "Оптика",
            ["Laser"] = "Лазер",
            ["Extended Mag"] = "Увеличенный магазин",
            ["Auto Switch"] = "Авто-переключатель",

            // ===== SETTINGS =====
            ["Graphics"] = "Графика",
            ["Video"] = "Видео",
            ["Audio"] = "Звук",
            ["Sound"] = "Звук",
            ["Controls"] = "Управление",
            ["Gameplay"] = "Геймплей",
            ["General"] = "Общие",
            ["Interface"] = "Интерфейс",
            ["HUD"] = "Интерфейс (HUD)",
            ["Quality"] = "Качество",
            ["Low"] = "Низкое",
            ["Medium"] = "Среднее",
            ["High"] = "Высокое",
            ["Ultra"] = "Ультра",
            ["Fullscreen"] = "Полный экран",
            ["Windowed"] = "В окне",
            ["Borderless"] = "Без рамок",
            ["VSync"] = "Вертикальная синхронизация",
            ["Resolution"] = "Разрешение",
            ["FOV"] = "Поле зрения (FOV)",
            ["Field of View"] = "Поле зрения",
            ["Sensitivity"] = "Чувствительность",
            ["Invert Y"] = "Инверсия оси Y",
            ["Master Volume"] = "Общая громкость",
            ["SFX Volume"] = "Громкость эффектов",
            ["Music Volume"] = "Громкость музыки",
            ["Voice Volume"] = "Громкость голоса",
            ["Voice Chat"] = "Голосовой чат",
            ["Microphone"] = "Микрофон",
            ["Push to Talk"] = "Нажми чтобы говорить",
            ["Blood"] = "Кровь",
            ["Gore"] = "Расчленение",
            ["Shadows"] = "Тени",
            ["Bloom"] = "Свечение (Bloom)",
            ["Motion Blur"] = "Размытие в движении",
            ["On"] = "Вкл",
            ["Off"] = "Выкл",
            ["Enabled"] = "Включено",
            ["Disabled"] = "Выключено",
            ["Loading..."] = "Загрузка...",
            ["Connecting..."] = "Подключение...",
        };

        _exact = d;

        // ===== DYNAMIC PATTERNS =====
        _patterns.Add((new Regex(@"\bARTERIAL BLEED\b", RegexOptions.IgnoreCase), "АРТЕР. КРОВОТЕЧЕНИЕ"));
        _patterns.Add((new Regex(@"\bVENOUS BLEED\b", RegexOptions.IgnoreCase), "ВЕНОЗН. КРОВОТЕЧЕНИЕ"));
        _patterns.Add((new Regex(@"\bINTERNAL BLEED\b", RegexOptions.IgnoreCase), "ВНУТР. КРОВОТЕЧЕНИЕ"));
        _patterns.Add((new Regex(@"\bBLEEDING\b", RegexOptions.IgnoreCase), "КРОВОТЕЧЕНИЕ"));
        _patterns.Add((new Regex(@"\bCOLLAPSED LUNG\b", RegexOptions.IgnoreCase), "КОЛЛАПС ЛЁГКОГО"));
        _patterns.Add((new Regex(@"\bPNEUMOTHORAX\b", RegexOptions.IgnoreCase), "ПНЕВМОТОРАКС"));
        _patterns.Add((new Regex(@"\bCARDIAC ARREST\b", RegexOptions.IgnoreCase), "ОСТАНОВКА СЕРДЦА"));
        _patterns.Add((new Regex(@"\bBRAIN DAMAGE\b", RegexOptions.IgnoreCase), "ТРАВМА МОЗГА"));
        _patterns.Add((new Regex(@"\bCONCUSSION\b", RegexOptions.IgnoreCase), "СОТРЯСЕНИЕ"));
        _patterns.Add((new Regex(@"\bBRUISED BONE\b", RegexOptions.IgnoreCase), "УШИБ КОСТИ"));
        _patterns.Add((new Regex(@"\bBROKEN\b", RegexOptions.IgnoreCase), "ПЕРЕЛОМ"));
        _patterns.Add((new Regex(@"\bFRACTURED\b", RegexOptions.IgnoreCase), "ПЕРЕЛОМ"));
        _patterns.Add((new Regex(@"\bCRUSHED\b", RegexOptions.IgnoreCase), "РАЗДРОБЛЕНО"));
        _patterns.Add((new Regex(@"\bBURNED\b", RegexOptions.IgnoreCase), "ОЖОГ"));
        _patterns.Add((new Regex(@"\bPUNCTURED\b", RegexOptions.IgnoreCase), "ПРОБИТО"));
        _patterns.Add((new Regex(@"\bLACERATION\b", RegexOptions.IgnoreCase), "РВАНАЯ РАНА"));
        _patterns.Add((new Regex(@"\bTOURNIQUET\b", RegexOptions.IgnoreCase), "ЖГУТ"));
        _patterns.Add((new Regex(@"\bBANDAGED\b", RegexOptions.IgnoreCase), "ПЕРЕВЯЗАНО"));
        _patterns.Add((new Regex(@"\bL ARM SEVERED\b", RegexOptions.IgnoreCase), "Л. РУКА ОТОРВАНА"));
        _patterns.Add((new Regex(@"\bR ARM SEVERED\b", RegexOptions.IgnoreCase), "П. РУКА ОТОРВАНА"));
        _patterns.Add((new Regex(@"\bL LEG SEVERED\b", RegexOptions.IgnoreCase), "Л. НОГА ОТОРВАНА"));
        _patterns.Add((new Regex(@"\bR LEG SEVERED\b", RegexOptions.IgnoreCase), "П. НОГА ОТОРВАНА"));
        _patterns.Add((new Regex(@"\bL ARM BROKEN\b", RegexOptions.IgnoreCase), "Л. РУКА СЛОМАНА"));
        _patterns.Add((new Regex(@"\bR ARM BROKEN\b", RegexOptions.IgnoreCase), "П. РУКА СЛОМАНА"));
        _patterns.Add((new Regex(@"\bL LEG BROKEN\b", RegexOptions.IgnoreCase), "Л. НОГА СЛОМАНА"));
        _patterns.Add((new Regex(@"\bR LEG BROKEN\b", RegexOptions.IgnoreCase), "П. НОГА СЛОМАНА"));
        _patterns.Add((new Regex(@"\bSEVERED\b", RegexOptions.IgnoreCase), "ОТОРВАНО"));
        _patterns.Add((new Regex(@"\b(\d+)\s+HOLES\b", RegexOptions.IgnoreCase), "$1 РАН"));
        _patterns.Add((new Regex(@"\b1\s+HOLE\b", RegexOptions.IgnoreCase), "1 РАНА"));
        _patterns.Add((new Regex(@"PIP\s+(\d+)\s*·\s*DEAD", RegexOptions.IgnoreCase), "ПИП $1 · МЁРТВ"));
        _patterns.Add((new Regex(@"PIP\s+(\d+)\s*·\s*OUT COLD", RegexOptions.IgnoreCase), "ПИП $1 · БЕЗ СОЗНАНИЯ"));
        _patterns.Add((new Regex(@"(\d+)\s*rounds/min", RegexOptions.IgnoreCase), "$1 выстр/мин"));
        _patterns.Add((new Regex(@"(\d+%)\s*·\s*none", RegexOptions.IgnoreCase), "$1 · нет"));
        _patterns.Add((new Regex(@"Drag:\s*turn\s*·\s*Right-drag:\s*move\s*·\s*Wheel:\s*zoom", RegexOptions.IgnoreCase), "ЛКМ: вращать · ПКМ: двигать · Колесо: зум"));
        _patterns.Add((new Regex(@"\bOnline:\s*(\d+)", RegexOptions.IgnoreCase), "В сети: $1"));
        _patterns.Add((new Regex(@"\b(\d+)\s+online\b", RegexOptions.IgnoreCase), "В сети: $1"));
        _patterns.Add((new Regex(@"\bPlayers:\s*(\d+\s*/\s*\d+)", RegexOptions.IgnoreCase), "Игроки: $1"));
        _patterns.Add((new Regex(@"\bAmmo:\s*", RegexOptions.IgnoreCase), "Патроны: "));
        _patterns.Add((new Regex(@"\bRoom Code:\s*", RegexOptions.IgnoreCase), "Код комнаты: "));
        _patterns.Add((new Regex(@"\bMap:\s*", RegexOptions.IgnoreCase), "Карта: "));
        _patterns.Add((new Regex(@"\bMode:\s*", RegexOptions.IgnoreCase), "Режим: "));
        _patterns.Add((new Regex(@"\bWave\s+(\d+)", RegexOptions.IgnoreCase), "Волна $1"));
    }
}
