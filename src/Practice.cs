using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Multiplayer.Replay;
using MegaCrit.Sts2.Core.Settings;
using MegaCrit.Sts2.Core.Entities.Rngs;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Leaderboard;

namespace SpirePractice;

[ModInitializer(nameof(Init))]
public static class Practice
{
    internal static string Selected = System.Environment.GetEnvironmentVariable("SPIRE_PRACTICE_SESSION");
    internal static bool IsChild => !string.IsNullOrEmpty(Selected);
    static bool begun, live;
    public static void Init()
    {
        var harmony = new Harmony("spirereplay");
        harmony.PatchAll(typeof(Practice).Assembly);   // 記録(Recorder)・練習(Practice)の両方の差し替えをここで1回だけ
        Recorder.Setup(harmony);
        if (!IsChild) { Bridge.Start(); Quiet.Start(); }
        GD.Print("SpirePractice player ready");
    }

    internal static int StartTurn => int.TryParse(System.Environment.GetEnvironmentVariable("SPIRE_PRACTICE_TURN"), out var t) && t > 1 ? t : 1;
    internal static void Launch(string file, bool shuffle, int turn = 1)
    {
        var exe = OS.GetExecutablePath();
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
        if (!MegaCrit.Sts2.Core.Platform.Steam.SteamInitializer.Initialized) start.ArgumentList.Add("--force-steam=off");
        start.Environment["SPIRE_PRACTICE_SESSION"] = Path.GetFileName(file);
        start.Environment["SPIRE_PRACTICE_SHUFFLE"] = shuffle ? "1" : "0";
        start.Environment["SPIRE_PRACTICE_TURN"] = turn.ToString();
        using var process = Process.Start(start) ?? throw new IOException(Loc.L("練習画面を起動できません。", "Could not launch the practice window."));
        Quiet.SetMute(true);   // 練習の窓が立ち上がる前から、元の画面の音を消す
    }

    [HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
    static class Menu
    {
        static void Postfix(NMainMenu __instance)
        {
            if (!IsChild) { LibraryScreen.Attach(__instance); return; }
            if (begun) { ((SceneTree)Engine.GetMainLoop()).Quit(); return; }
            begun = true;
            Quiet.SetMute(true);   // 練習側のロビーのBGMは、戦闘が始まるまで消す
            Callable.From(() => { _ = StartPractice(); }).CallDeferred();
        }
    }

    // 練習側のゲームで、RunManager に前の状態が残っていると SetUpReplay が失敗する。状態を調べて(ログに残し)、残っていれば片付ける
    static void ClearStaleRun(RunManager manager, bool force = false)
    {
        try {
            var bf = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            bool stale = false;
            foreach (var f in typeof(RunManager).GetFields(bf))
                if ((f.Name == "_state" || f.Name == "state" || f.Name == "<State>k__BackingField") && f.GetValue(manager) != null) { stale = true; Log("setup: stale " + f.Name + "=" + f.GetValue(manager).GetType().Name); }
            if (!stale && !force) { Log("setup: no stale state"); return; }
            var clean = typeof(RunManager).GetMethod("CleanUp", bf);
            if (clean != null) { clean.Invoke(manager, clean.GetParameters().Length == 1 ? new object[] { false } : new object[0]); Log("setup: CleanUp done"); }
        } catch (Exception e) { Log("setup: cleanup failed " + (e.InnerException ?? e).Message); }
    }

    static void Log(string m) { try { File.AppendAllText(Path.Combine(Library.Folder, "..", "debug_log.txt"), DateTime.Now.ToString("HH:mm:ss") + " " + m + "\n"); } catch { } }

    static ulong Dice() => BitConverter.ToUInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
    /// 窓を閉じずに、この戦闘を最初から(または、そのターンから)やり直す。できない時は false(呼んだ側が、窓ごと開き直す)
    internal static bool Retry(bool shuffle, int turn)
    {
        if (!Ready || broken) return false;
        try {
            if (shuffle) { seeds = new[] { Dice(), Dice() }; origin = own = null; originKeys = tapeKeys = null; tape = new(); turns = 1; }      // 引く順番が変わるので、元の記録とは比べられない
            else {
                if (origin == null || seeds != null) { seeds = null; own = null; origin = Library.ReadMovie(Path.Combine(Library.Folder, Selected)); originKeys = Keys(origin); }
                Load(origin);
            }
            lateShuffle = false; ai = null;
            LibraryScreen.Mode(shuffle, turn);
            seeking = true; _ = Move(turn);
            return true;
        } catch (Exception e) { Log("retry: " + e.Message); return false; }
    }
    /// 窓を閉じずに、ほかの戦闘の記録を開く(ふり返りの表を、裏で続けて作る時に使う)
    internal static string Open(string file)
    {
        if (!Ready) return "not ready";
        try { Library.Read(Path.Combine(Library.Folder, file)); } catch (Exception e) { return e.Message; }
        Selected = file; origin = null;
        return Retry(false, 1) ? null : "failed";
    }
    /// 裏で動かしている分の番号。元のゲームの音を消すかどうかを決める時に、数えない
    internal static int Hidden;

    static async Task StartPractice()
    {
        try {
            await NGame.Instance.GameStartupComplete;
            if (Selected != Path.GetFileName(Selected) || !Selected.EndsWith(Library.Extension, StringComparison.Ordinal))
                throw new InvalidDataException(Loc.L("練習ファイル名が不正です。", "Invalid practice file name."));
            string file = Path.Combine(Library.Folder, Selected);
            Library.Read(file);      // 版が違う・壊れている時は、ここで止まる
            var realSaves = SaveManager.Instance;   // 起動時に読み込んだ本物の設定(高速モードなど)。練習側へ写す
            var storage = new SaveManager(new MegaCrit.Sts2.Core.Saves.Test.MockGodotFileIo("user://spire_practice/volatile"), true);
            SaveManager.MockInstanceForTesting(storage);
            storage.InitSettingsDataForTest();
            storage.InitProfileId(1);
            storage.InitPrefsDataForTest();
            storage.InitProgressData();
            storage.SetFtuesEnabled(false);
            CopySettings(realSaves, storage);
            storage.PrefsSave.UploadData = false;
            UnlockAll(storage);
            int turn = StartTurn;
            bool shuffle = System.Environment.GetEnvironmentVariable("SPIRE_PRACTICE_SHUFFLE") == "1";
            if (shuffle) seeds = new[] { Dice(), Dice() };
            try { if (!shuffle || turn > 1) { origin = Library.ReadMovie(file); originKeys = Keys(origin); Load(origin); } } catch (Exception e) { Log("tape: " + e.Message); if (turn > 1) throw; }   // 途中のターンから始める時は、記録の操作列で、戦闘の頭から早送りする
            await Begin(turn, shuffle && turn <= 1);
            if (shuffle && turn > 1) { Mock(RunManager.Instance.DebugOnlyGetState()); lateShuffle = true; }   // 早送りは「同じ乱数」でないと記録と食い違うので、引き直しは到着した後で行う
            CombatManager.Instance.CombatEnded += _ => { try { Keep(); } catch { } LibraryScreen.Finished(); };
            LibraryScreen.PracticeBar(shuffle, turn);
            Quiet.SetMute(false);
            GD.Print("SpirePractice combat ready");
        } catch (Exception e) {
            GD.PushError(e.ToString());
            Quiet.SetMute(false);
            LibraryScreen.PracticeError(e.Message);
        }
    }

    // ---- 1/2: 同じ窓の中で、戦闘のほかのターンへ移る(巻き戻し・早送り) ----
    // ゲームは練習の間も、打った手を自分で記録している(CombatReplayWriter)。その記録を「テープ」として持っておき、戦闘の頭から、行きたいターンまで流し直す。
    // テープは2本ある: origin = 元のランで打った手(ずっと変わらない)、own = この窓で打った手(AIの手も。元と違う手を打った時だけできる)。tape = 今、乗っている方
    static List<CombatReplayEvent> tape; static ulong[] seeds; static bool lateShuffle, seeking, rolling, halt, single, broken; static object writing; static int turns; static CombatReplay origin, own; static List<string> originKeys, tapeKeys;
    static void Mock(RunState state)
    {
        if (seeds == null) return;
        state.Rng.MockRng(RunRngType.Shuffle, seeds[0]); state.Rng.MockRng(RunRngType.MonsterAi, seeds[1]);
    }
    static CombatReplay Written() => AccessTools.Field(typeof(CombatReplayWriter), "_replay").GetValue(RunManager.Instance.CombatReplayWriter) as CombatReplay;
    static int Acts(List<CombatReplayEvent> e) => e?.Count(x => x.eventType == CombatReplayEventType.GameAction) ?? 0;
    // 1つの操作を、そのまま比べられる文字にする
    static string Key(CombatReplayEvent x) { var to = new MegaCrit.Sts2.Core.Multiplayer.Serialization.PacketWriter { WarnOnGrow = false }; x.Serialize(to); return Convert.ToHexString(to.Buffer, 0, to.BytePosition); }
    static List<string> Keys(CombatReplay r) => r?.events.Select(Key).ToList();
    static CombatReplay keyed; static List<string> keys = new();      // 今の戦闘の分は、増えた所だけ作る
    static List<string> Now(CombatReplay w) { if (!ReferenceEquals(keyed, w)) { keyed = w; keys = new(); } while (w != null && keys.Count < w.events.Count) keys.Add(Key(w.events[keys.Count])); return keys; }
    static bool Starts(List<string> part, List<string> all) { if (all == null || part.Count > all.Count) return false; for (int i = part.Count - 1; i >= 0; i--) if (part[i] != all[i]) return false; return true; }      // 違いは後ろの方にあるので、後ろから見る
    /// 今の戦闘が、ここまで元の記録と同じか
    static bool OnOrigin() => Starts(Now(Written()), originKeys);
    /// 今の戦闘で、乗っているテープと違う手を打っていたら、乗りかえる(元の記録は、書きかえない)
    static void Keep()
    {
        var w = Written();
        if (rolling || w == null || !ReferenceEquals(w, writing)) return;      // 次の部屋へ進んだ後は、前の戦闘のテープのまま
        if (Starts(Now(w), tapeKeys)) return;
        if (OnOrigin()) Load(origin); else { own = w; Load(w); }
    }
    static List<CombatReplayEvent> Picks(IEnumerable<CombatReplayEvent> e) => (e ?? Enumerable.Empty<CombatReplayEvent>()).Where(x => x.eventType == CombatReplayEventType.PlayerChoice).ToList();      // 「カードを選ぶ」の答え
    /// テープの中で、次に流す手の場所
    static int Spot() { int at = 0, played = Acts(Written()?.events); for (int n = 0; at < tape.Count; at++) if (tape[at].eventType == CombatReplayEventType.GameAction && n++ == played) break; return at; }
    static void Load(CombatReplay r) { tape = r.events.ToList(); tapeKeys = ReferenceEquals(r, origin) ? originKeys : ReferenceEquals(r, keyed) ? keys.ToList() : Keys(r); turns = Starting(r).Count(); }
    // ターンの数は、ゲームが記録に残す「ターンの始まり」の印で数える(番を終えた数だと、敵の番に負けた時に1つ多くなる)
    static IEnumerable<ReplayChecksumData> Starting(CombatReplay r) => (r?.checksumData ?? new()).Where(c => c.context != null && c.context.StartsWith("After player turn start", StringComparison.OrdinalIgnoreCase));
    /// いま手を打てる戦闘の途中か。ReviewSpire の観戦の帯も、ここを見る
    internal static bool Ready => live && !seeking && !rolling;
    /// 移れる一番後ろのターン。引く順番を途中から変えた時は、同じ並びを作り直せないので 0
    internal static int Last()
    {
        if (!IsChild || lateShuffle || seeking) return 0;
        try { Keep(); } catch { return 0; }
        return Math.Max(1, turns);
    }
    /// 戦闘の、そのターンの頭へ移る。返すのは、できない時の訳か null
    internal static string Seek(int turn)
    {
        if (!Ready) return Loc.L("今は移れません。", "Not now.");
        int last = Last();
        if (turn < 1 || turn > last) return Loc.L("そのターンの記録がありません。", "That turn is not recorded.");
        seeking = true;
        _ = Move(turn);
        return null;
    }
    /// 元の記録と、この窓で打った手の、それぞれのターンの数(無ければ 0)と、今どちらに乗っているか
    internal static int[] Lines()
    {
        if (!IsChild || lateShuffle || seeking) return new[] { 0, 0, 0 };
        try { Keep(); return new[] { origin == null ? 0 : Starting(origin).Count(), own == null ? 0 : Starting(own).Count(), origin != null && ReferenceEquals(tapeKeys, originKeys) ? 1 : 0 }; } catch { return new[] { 0, 0, 0 }; }
    }
    /// どちらの手で行くかを選んで、そのターンの頭へ移る。original = 元の記録
    internal static string SeekLine(int turn, bool original)
    {
        var to = original ? origin : own;
        if (!Ready || to == null || turn < 1 || turn > Starting(to).Count()) return Loc.L("そのターンの記録がありません。", "That turn is not recorded.");
        Keep(); Load(to);
        return Seek(turn);
    }
    static int Round() => CombatManager.Instance.DebugOnlyGetState()?.RoundNumber ?? 0;
    /// 元の記録の通りに進められるか。違う手を打った後でも、そのターンの記録があれば、そのターンの頭に戻って進められる
    internal static bool More { get {
        if (!Ready || lateShuffle || origin == null || !CombatManager.Instance.IsInProgress) return false;
        try { Keep(); return OnOrigin() ? Acts(origin.events) > Acts(Written().events) : Round() <= Starting(origin).Count(); } catch { return false; } } }
    /// 元の記録と、この窓で打った手を、ターンごとに比べるための表(ReviewSpire の「比べる」が使う)。どれも、画面に見えている数字だけ
    internal static string Compare()
    {
        if (!IsChild) return null;
        try { if (!rolling && !seeking) Keep(); } catch { }
        var doc = new System.Text.Json.Nodes.JsonObject { ["rec"] = Rows(origin), ["own"] = Rows(own), ["v"] = 2, ["ai"] = ai != null && own != null && Starts(ai, Keys(own)) };
        return doc.ToJsonString();
    }
    // この窓で打った手が、1ターン目からずっとAIの手か。ReviewSpire が、打ち始める時(AiBegan)と、打っている間(AiMoved)に呼ぶ
    static List<string> ai;
    internal static void AiBegan()
    {
        var w = Written(); if (w == null) { ai = null; return; }
        var k = Now(w);
        if (Acts(w.events) == 0) { ai = k.ToList(); return; }
        if (ai == null || Starts(k, ai)) return;
        // AIが止まった後に増えたのが、番の切りかわりなど、人の手でない物だけなら、続き
        if (!Starts(ai, k) || w.events.Skip(ai.Count).Any(x => x.eventType == CombatReplayEventType.PlayerChoice || x.eventType == CombatReplayEventType.GameAction && x.action is not NetReadyToBeginEnemyTurnAction)) ai = null;
    }
    internal static void AiMoved() { var w = Written(); if (ai == null || w == null) return; var k = Now(w); if (k.Count > ai.Count || !Starts(k, ai)) ai = k.ToList(); }
    static System.Text.Json.Nodes.JsonArray Rows(CombatReplay r)
    {
        var rows = new System.Text.Json.Nodes.JsonArray(); if (r == null) return rows;
        var acts = new List<List<string>> { new() };
        // そのターンに使った札とポーションを、使った順に。ポーションは、記録に入れ物の番号しか無いので、持っていた物から名前を引く
        var held = new Dictionary<int, string>();
        try { foreach (var x in r.serializableRun.Players[0].Potions) held[x.SlotIndex] = x.Id.ToString(); } catch { }
        foreach (var e in r.events.ToList()) {
            if (e.eventType != CombatReplayEventType.GameAction) continue;
            if (e.action is NetPlayCardAction c) acts[^1].Add(LogView.Name(c.modelId.ToString()));
            else if (e.action is NetUsePotionAction q) { acts[^1].Add(held.Remove((int)q.potionIndex, out var id) ? LogView.Name(id) : Loc.L("ポーション", "Potion")); }
            else if (e.action is NetReadyToBeginEnemyTurnAction) acts.Add(new());
        }
        System.Text.Json.Nodes.JsonArray Arr(IEnumerable<System.Text.Json.Nodes.JsonNode> x) => new(x.ToArray());
        int t = 0;
        foreach (var c in Starting(r).ToList()) {
            var st = c.fullState; var me = st.Creatures.First(x => x.playerId != null); var p = st.Players[0];
            rows.Add(new System.Text.Json.Nodes.JsonObject {
                ["t"] = ++t, ["hp"] = me.currentHp, ["max"] = me.maxHp, ["block"] = me.block,
                ["pow"] = Arr(me.powers.Select(x => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonArray(LogView.Name(x.id.ToString()), x.amount))),
                ["pot"] = Arr(p.potions.Select(x => (System.Text.Json.Nodes.JsonNode)LogView.Name(x.id.ToString()))),
                ["foe"] = Arr(st.Creatures.Where(x => x.monsterId != null).Select(x => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonArray(LogView.Name(x.monsterId.ToString()), x.currentHp, x.maxHp, x.block))),
                ["play"] = Arr((t <= acts.Count ? acts[t - 1] : new()).Select(x => (System.Text.Json.Nodes.JsonNode)x)) });
        }
        return rows;
    }
    /// 記録の通りに、目に見える速さで進めている間か
    internal static bool Rolling => rolling;
    internal static void Halt() => halt = true;
    /// 今の所から、記録の手を1つずつ流して、stop ターン目の頭で止まる。戦闘は作り直さない。gap = 手と手の間の秒数(途中で変えてよい)。once = 1手だけ
    internal static string Roll(int stop, Func<double> gap, bool once)
    {
        if (!More) return Loc.L("この先の記録がありません。", "Nothing is recorded after this.");
        (rolling, halt, single) = (true, false, once);
        _ = Play(stop, gap);
        return null;
    }
    static async Task Play(int stop, Func<double> gap)
    {
        try {
            // 「カードを選ぶ」(ギャンブルチップなど)が開いたままの時は、画面の方が答えを待っている。手札から選ぶ画面なら、記録のカードを目の前で選んでいく。
            // ほかの画面だったり、うまく選べなかったりした時は、ターンの頭から作り直して、選ぶ所も記録の通りに済ませる(この時だけ暗転する)
            bool same = OnOrigin();
            Load(origin);
            if (!same) {      // 違う手を打った後は、元の記録の、そのターンの頭から
                int now = Math.Max(1, Round());
                Log("roll: back to the recording, turn " + now);
                await Rebuild(now, now > 1);      // 1ターン目の頭の「選ぶ」は、作り直した後に、下で目の前で選ぶ
            }
            if (Picks(Written()?.events).Count < Picks(tape.Take(Spot())).Count) {
                bool answered = await Answer(gap);
                if (halt || answered && single) return;
                if (!answered) {
                int now = Math.Max(1, CombatManager.Instance.DebugOnlyGetState()?.RoundNumber ?? 1);
                Log("roll: a choice is open. rebuild turn " + now);
                await Rebuild(now, true);
                if (single) return;
                }
            }
            int at = Spot();
            live = false;      // 記録を流す間は、選ぶ場面などの答えも、画面ではなく記録から受け取る
            RunManager.Instance.ChecksumTracker.ChecksumGenerated += CountTurn;      // 敵の番が終わったかどうかを、これで数える
            await FastForward(new CombatReplay { events = tape }, RunManager.Instance.DebugOnlyGetState(), stop, at, gap);
        } catch (Exception e) { GD.PushError(e.ToString()); Log("roll failed: " + e); LibraryScreen.PracticeError(Loc.L("記録の通りに進められませんでした。「再挑戦…」から始め直せます。", "Could not follow the recording. Use Retry to start again.") + "\n" + e.Message); try { Quiet.SetMute(false); await NGame.Instance.Transition.FadeIn(0.2f); } catch { } }
        finally { live = true; try { RunManager.Instance.ChecksumTracker.ChecksumGenerated -= CountTurn; } catch { } rolling = false; }
    }
    /// 開いている「手札から選ぶ」の画面で、記録と同じカードを1枚ずつ選んで、決定する。できたら true
    static async Task<bool> Answer(Func<double> gap)
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        async Task Wait(double s) { var t = Stopwatch.StartNew(); while (!halt && t.Elapsed.TotalSeconds < s) await root.AwaitProcessFrame(); }
        async Task<bool> Until(Func<bool> ok, double s) { var t = Stopwatch.StartNew(); while (!ok()) { if (halt || t.Elapsed.TotalSeconds > s) return false; await root.AwaitProcessFrame(); } return true; }
        int at = Spot(); var want = tape.Take(at).Where(x => x.eventType == CombatReplayEventType.PlayerChoice).ToList();
        int Done() => Written()?.events.Count(x => x.eventType == CombatReplayEventType.PlayerChoice) ?? 0;
        try {
            while (Done() < want.Count) {
                int n = Done(); var cards = want[n].playerChoiceResult.Value.combatCards;
                if (cards == null || !await Until(() => MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand.Instance is { } h && h.IsInCardSelection, 4)) { Log("roll: cannot answer on screen"); return false; }
                var hand = MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand.Instance;
                if (hand.PeekButton is { IsPeeking: true } peek) peek.SetPeeking(false);
                var chosen = (List<MegaCrit.Sts2.Core.Models.CardModel>)AccessTools.Field(hand.GetType(), "_selectedCards").GetValue(hand);
                var tray = AccessTools.Field(hand.GetType(), "_selectedHandCardContainer").GetValue(hand);
                foreach (var c in chosen.ToList()) { AccessTools.Method(tray.GetType(), "DeselectCard", new[] { typeof(MegaCrit.Sts2.Core.Models.CardModel) }).Invoke(tray, new object[] { c }); await root.AwaitProcessFrame(); }      // 自分で途中まで選んでいた分は、いったん手札に戻す
                await Wait(gap());
                foreach (var c in cards.Select(x => x.ToCardModel()).ToList()) {
                    if (halt) return true;
                    var holder = hand.ActiveHolders.FirstOrDefault(x => x.CardNode?.Model == c);
                    if (holder == null) { Log("roll: card not in hand " + c?.Id); return false; }
                    holder.EmitSignal(MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder.SignalName.Pressed, holder);
                    await Wait(Math.Max(.1, gap() * .6));
                }
                await Wait(gap() * .6);
                if (halt) return true;
                if (Done() == n) ((MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl)AccessTools.Field(hand.GetType(), "_selectModeConfirmButton").GetValue(hand)).ForceClick();
                if (!await Until(() => Done() > n, 5)) { Log("roll: the choice did not finish"); return halt; }
            }
            // 選んだ後の続き(捨てて引く、など)が終わるまで待つ。その間は、ふつうに遊んでいる時と同じ形のまま
            int resumes = tape.Take(at).Count(x => x.eventType == CombatReplayEventType.ResumeAction), calm = 0;
            return await Until(() => (calm = Written()?.events.Count(x => x.eventType == CombatReplayEventType.ResumeAction) >= resumes && RunManager.Instance.ActionExecutor.FinishedExecutingActions().IsCompleted ? calm + 1 : 0) >= 10, 20);
        } catch (Exception e) { Log("roll: answer failed " + e); return false; }
    }
    static async Task Rebuild(int turn, bool choices)
    {
        LibraryScreen.HideFinished();
        Quiet.SetMute(true);
        await NGame.Instance.Transition.FadeOut(0.2f);
        RunManager.Instance.CleanUp();
        live = false;
        await Begin(turn, seeds != null, choices);
        await NGame.Instance.Transition.FadeIn(0.2f);
        Quiet.SetMute(false);
    }
    static async Task Move(int turn)
    {
        try {
            Log("seek: turn " + turn + " / tape " + Acts(tape) + " actions");
            await Rebuild(turn, false);
        } catch (Exception e) {
            GD.PushError(e.ToString()); Log("seek failed: " + e); broken = true;
            LibraryScreen.PracticeError(Loc.L("ターンを移れませんでした。「再挑戦…」から始め直せます。", "Could not move to that turn. Use Retry to start again.") + "\n" + e.Message);
            try { await NGame.Instance.Transition.FadeIn(0.2f); } catch { }
        } finally { seeking = false; Quiet.SetMute(false); }
    }

    // 戦闘を、そのターンの頭の形で始める。fromShuffle = 引く順番を変えた並び(1ターン目から変えた時)
    static async Task Begin(int turn, bool fromShuffle, bool choices = false)
    {
            bool run = turn > 1 || choices;      // 記録を流すか。choices = 1ターン目の頭の「選ぶ」も、記録の通りに済ませる
            string file = Path.Combine(Library.Folder, Selected);
            var clip = Library.Read(file);      // 始まりの形は、ゲームが中身を書きかえるので、毎回読み直す
            var movie = run ? new CombatReplay { version = clip.version, gitCommit = clip.gitCommit, modelIdHash = clip.modelIdHash, serializableRun = clip.serializableRun, events = tape.ToList(), choiceIds = clip.choiceIds, rewardIds = clip.rewardIds, nextActionId = clip.nextActionId, nextChecksumId = clip.nextChecksumId, nextHookId = clip.nextHookId } : null;
            var state = RunState.FromSerializable(clip.serializableRun);
            var manager = RunManager.Instance;
            ClearStaleRun(manager);
            try { manager.SetUpReplay(state, movie ?? clip, state.Players[0].NetId); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("already set")) {
                Log("setup: " + ex.Message + " -> cleanup and retry");
                ClearStaleRun(manager, true);
                state = RunState.FromSerializable(Library.Read(file).serializableRun);
                manager.SetUpReplay(state, movie ?? clip, state.Players[0].NetId);
            }
            if (fromShuffle) Mock(state);
            manager.CombatStateSynchronizer.IsDisabled = true;
            await PreloadManager.LoadRunAssets(state.Players.Select(p => p.Character));
            await PreloadManager.LoadActAssets(state.Act);
            // 12/30: ロビーのBGMは、戦闘のBGMとは別に鳴っている。ふつうのランではゲームが止めてから始まるが、ここでは自分で止める(止めないと、ずっと重なって流れる)
            MegaCrit.Sts2.Core.Nodes.Audio.NAudioManager.Instance?.StopMusic();
            manager.Launch();
            NGame.Instance.RootSceneContainer.SetCurrentScene(NRun.Create(state));
            await manager.GenerateMap();
            manager.ActionQueueSet.FastForwardNextActionId(clip.nextActionId);
            manager.ActionQueueSynchronizer.FastForwardHookId(clip.nextHookId);
            manager.ChecksumTracker.LoadReplayChecksums(null, clip.nextChecksumId);
            manager.PlayerChoiceSynchronizer.FastForwardChoiceIds(clip.choiceIds);
            manager.RewardsSetSynchronizer.FastForwardRewardIds(clip.rewardIds);
            live = !run;
            if (run) { turnStarts = 0; manager.ChecksumTracker.ChecksumGenerated += CountTurn; }
            await manager.LoadIntoLatestMapCoord(AbstractRoom.FromSerializable(clip.serializableRun.PreFinishedRoom, state));
            if (run) {
                var fast = SaveManager.Instance.PrefsSave.FastMode;
                SaveManager.Instance.PrefsSave.FastMode = FastModeType.Instant;
                try { await FastForward(movie, state, turn); }
                finally { SaveManager.Instance.PrefsSave.FastMode = fast; manager.ChecksumTracker.ChecksumGenerated -= CountTurn; }
                try { manager.ChecksumTracker.LoadReplayChecksums(null, manager.ChecksumTracker.NextId); } catch { }
                live = true;
                if (!CombatManager.Instance.IsInProgress) throw new InvalidDataException(Loc.L("指定のターンに届く前に戦闘が終わりました。ターン数を減らしてください。", "The fight ended before reaching that turn. Choose an earlier turn."));
            }
            writing = Written();
    }

    // 12/27: 練習用の一時セーブは空なので、断章・図鑑(カード・レリック・ポーション・敵)が全部0になっていた。ゲームの開発用コマンド unlock all で全部解放にする。
    // 一時セーブはメモリの中だけ(MockGodotFileIo)で、窓を閉じると消える。本物のセーブが相手の時は絶対に実行しない。
    // 戦闘中に出るカードなどの範囲は、記録に入っている解放状態(players[].unlock_state)で決まるので、ここでは変わらない
    static void UnlockAll(SaveManager storage)
    {
        try {
            if (!IsChild || !ReferenceEquals(SaveManager.Instance, storage)) { Log("setup: unlock skipped"); return; }
            var result = new MegaCrit.Sts2.Core.DevConsole.ConsoleCommands.UnlockConsoleCmd().Process(null, new[] { "all" });
            Log("setup: unlock " + result.success + " epochs=" + storage.Progress.Epochs.Count + " cards=" + storage.Progress.DiscoveredCards.Count + " relics=" + storage.Progress.DiscoveredRelics.Count);
        } catch (Exception e) { Log("setup: unlock failed " + (e.InnerException ?? e).Message); }
    }

    // 本物のオプション(高速モード・音量など)を、練習用の一時セーブへ項目ごとに写す。書き込めない項目は黙って飛ばす
    static void CopySettings(SaveManager from, SaveManager to)
    {
        foreach (var name in new[] { "SettingsSave", "PrefsSave" }) {
            try {
                var src = AccessTools.Property(typeof(SaveManager), name)?.GetValue(from);
                var dst = AccessTools.Property(typeof(SaveManager), name)?.GetValue(to);
                if (src == null || dst == null) continue;
                foreach (var prop in src.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)) {
                    if (!prop.CanRead || !prop.CanWrite || prop.GetIndexParameters().Length > 0 || prop.Name == "SchemaVersion") continue;
                    try { prop.SetValue(dst, prop.GetValue(src)); } catch { }
                }
            } catch (Exception e) { GD.PushWarning("設定の引き継ぎ: " + name + " " + e.Message); }
        }
    }

    static int turnStarts;
    static void CountTurn(NetChecksumData d, string c, NetFullCombatState st) { if (c != null && c.StartsWith("After player turn start", StringComparison.OrdinalIgnoreCase)) turnStarts++; }
    // 12/4: 記録の操作を、指定ターンの最初の操作の前まで流す(開発用ラボ SimProbe の load tN と同じ手順)
    static async Task FastForward(CombatReplay replay, RunState state, int stopRound, int from = 0, Func<double> gap = null)
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var manager = RunManager.Instance;
        while (manager.ActionExecutor.IsPaused) await root.AwaitProcessFrame();
        bool did = false;
        for (int i = from; i < replay.events.Count; i++) {
            var ev = replay.events[i];
            var cs = CombatManager.Instance.DebugOnlyGetState();
            if (!CombatManager.Instance.IsInProgress && cs == null) break;
            if (ev.eventType == CombatReplayEventType.GameAction && (cs?.RoundNumber ?? 0) >= stopRound) break;
            if (gap != null && ev.eventType == CombatReplayEventType.GameAction && ev.action is not NetReadyToBeginEnemyTurnAction) {      // 目に見える速さで流す時は、前の手が終わるのを待って、少し間を置く
                var idle = manager.ActionExecutor.FinishedExecutingActions(); var clock = Stopwatch.StartNew();
                uint id = manager.ActionQueueSet.NextActionId;      // 前のカードが「選ぶ」を待つ間に次の手を予約していた記録は、待つと進まなくなるので、待たずに流す
                bool booked = replay.events.Skip(i + 1).Any(x => x.eventType == CombatReplayEventType.ResumeAction && x.actionId < id);
                while (!booked && !idle.IsCompleted && clock.ElapsedMilliseconds < 20000) await root.AwaitProcessFrame();
                if (!booked && !idle.IsCompleted) { Log("roll: stuck before event " + i); return; }      // 進まない時は、次の手を重ねずに、そこで人に渡す
                if (single && did) return;      // 「1手」は、次の手の前で止まる(番を終える手は、次のターンの頭まで)
                did = true;
                clock.Restart();
                while (!halt && clock.Elapsed.TotalSeconds < gap()) await root.AwaitProcessFrame();
                if (halt || !CombatManager.Instance.IsInProgress) return;
            }
            switch (ev.eventType) {
                case CombatReplayEventType.GameAction: {
                    while (CombatManager.Instance.EndingPlayerTurnPhaseOne || CombatManager.Instance.EndingPlayerTurnPhaseTwo) await root.AwaitProcessFrame();
                    var player = state.GetPlayer(ev.playerId.Value);
                    GameAction action = ev.action.ToGameAction(player);
                    if (action.ActionType == GameActionType.CombatPlayPhaseOnly)
                        while (CombatManager.Instance.IsInProgress && CombatManager.Instance.DebugOnlyGetState()?.CurrentSide == CombatSide.Enemy) await root.AwaitProcessFrame();
                    bool endTurn = action is EndPlayerTurnAction || action is ReadyToBeginEnemyTurnAction;
                    int before = turnStarts;
                    manager.ActionQueueSet.EnqueueWithoutSynchronizing(action);
                    if (endTurn) {
                        await manager.ActionExecutor.FinishedExecutingActions();
                        if (action is ReadyToBeginEnemyTurnAction) {
                            int guard = 0; var long1 = Stopwatch.StartNew();
                            while (CombatManager.Instance.IsInProgress && turnStarts <= before && (guard++ < 3000 || gap != null && long1.ElapsedMilliseconds < 60000)) await root.AwaitProcessFrame();
                            await manager.ActionExecutor.FinishedExecutingActions();
                        }
                    }
                    break;
                }
                case CombatReplayEventType.HookAction:
                    manager.ActionQueueSet.EnqueueWithoutSynchronizing(manager.ActionQueueSynchronizer.GetHookActionForId(ev.hookId.Value, ev.playerId.Value, ev.gameActionType.Value));
                    break;
                case CombatReplayEventType.ResumeAction:
                    manager.ActionQueueSet.ResumeActionWithoutSynchronizing(ev.actionId.Value);
                    break;
                case CombatReplayEventType.PlayerChoice:
                    manager.PlayerChoiceSynchronizer.ReceiveReplayChoice(state.GetPlayer(ev.playerId.Value), ev.choiceId.Value, ev.playerChoiceResult.Value);
                    break;
            }
            if (gap != null && i == replay.events.Count - 1) live = true;      // 最後の手で戦闘が終わる時、その後の報酬などは、ふつうの形で始まるように
        }
        var sw = Stopwatch.StartNew();
        // ターンの頭の「選ぶ」は、ターンが始まってから動く。始まって、何も動いていない状態がしばらく続くのを待つ
        if (gap == null) for (int calm = 0; calm < 10 && sw.ElapsedMilliseconds < 20000 && CombatManager.Instance.IsInProgress; ) { await root.AwaitProcessFrame(); calm = (turnStarts >= stopRound || sw.ElapsedMilliseconds > 8000) && manager.ActionExecutor.FinishedExecutingActions().IsCompleted ? calm + 1 : 0; }
        var done = manager.ActionExecutor.FinishedExecutingActions();
        while (!done.IsCompleted && sw.ElapsedMilliseconds < 60000) await root.AwaitProcessFrame();
    }

    [HarmonyPatch(typeof(NetReplayGameService), "get_Type")]
    static class Input
    {
        static bool Prefix(ref NetGameType __result)
        {
            if (!live) return true;
            __result = NetGameType.Singleplayer;
            return false;
        }
    }
    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverScreen), "_Ready")]
    static class Loss { static void Postfix() { if (live) LibraryScreen.Finished(); } }
    // 12/30: 一時停止の「コレクション」は、遊んだ回数が0だと隠れる。練習用の一時セーブは0回なので、いつも出す
    [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.IsCompendiumAvailable))]
    static class Compendium { static void Postfix(ref bool __result) { if (IsChild) __result = true; } }
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.WriteReplay))]
    static class NativeReplayGuard { static bool Prefix() => !IsChild; }
    [HarmonyPatch(typeof(AchievementsUtil), nameof(AchievementsUtil.Unlock))]
    static class AwardGuard { static bool Prefix() => !IsChild; }
    [HarmonyPatch(typeof(LeaderboardManager), nameof(LeaderboardManager.UploadLocalScore))]
    static class ScoreGuard
    {
        static bool Prefix(ref Task __result) {
            if (!IsChild) return true;
            __result = Task.CompletedTask;
            return false;
        }
    }
}


// 12/4: 練習の窓が開いている間、元のゲーム(メニュー側)の音を消す。音が二重になるのを防ぐ。
// ゲームの音は FMOD なので、FMOD のマスターバスをミュートする(設定ファイルの音量は変えない)。
internal static class Quiet
{
    static bool muted, logged; static int misses;
    public static void Start()
    {
        Callable.From(() => {
            try {
                var timer = new Godot.Timer { WaitTime = 1.0, Autostart = true, OneShot = false };
                timer.Timeout += Tick;
                ((SceneTree)Engine.GetMainLoop()).Root.AddChild(timer);
            } catch (Exception e) { Log("quiet start failed: " + e.Message); }
        }).CallDeferred();
    }
    static void Log(string m) { try { File.AppendAllText(Path.Combine(Library.Folder, "..", "debug_log.txt"), DateTime.Now.ToString("HH:mm:ss") + " " + m + "\n"); } catch { } }
    internal static bool SetMute(bool on)
    {
        try {
            if (!Engine.HasSingleton("FmodServer")) { if (!logged) { Log("quiet: FmodServer なし"); logged = true; } return false; }
            var fmod = Engine.GetSingleton("FmodServer");
            var bus = fmod.Call("get_bus", "bus:/").AsGodotObject();
            if (bus == null) { if (!logged) { Log("quiet: bus:/ が取れない"); logged = true; } return false; }
            bus.Call("set_mute", on);
            if (!logged) { Log("quiet: mute=" + on + " ok"); logged = true; }
            return true;
        } catch (Exception e) { if (!logged) { Log("quiet error: " + e.Message); logged = true; } return false; }
    }
    static void Tick()
    {
        try {
            string name = Path.GetFileNameWithoutExtension(OS.GetExecutablePath());
            bool other = Process.GetProcessesByName(name).Count(x => x.Id != Practice.Hidden) > 1;   // 自分以外のゲーム(=練習の窓)が動いている
            if (other) { SetMute(true); muted = true; }   // 毎秒かけ直す(ゲーム側が音を戻しても、また消す)
            else if (muted) { SetMute(false); muted = false; }
        } catch { }
    }
}
