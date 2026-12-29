using System;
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
    internal static readonly string Selected = System.Environment.GetEnvironmentVariable("SPIRE_PRACTICE_SESSION");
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

    static async Task StartPractice()
    {
        try {
            await NGame.Instance.GameStartupComplete;
            if (Selected != Path.GetFileName(Selected) || !Selected.EndsWith(Library.Extension, StringComparison.Ordinal))
                throw new InvalidDataException(Loc.L("練習ファイル名が不正です。", "Invalid practice file name."));
            var clip = Library.Read(Path.Combine(Library.Folder, Selected));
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
            // 途中のターンから始める時は、記録の操作列を持つ本物のリプレイを使う(戦闘の頭から早送りする)
            var movie = turn > 1 ? Library.ReadMovie(Path.Combine(Library.Folder, Selected)) : null;
            var state = RunState.FromSerializable((movie ?? clip).serializableRun);
            var manager = RunManager.Instance;
            ClearStaleRun(manager);
            try { manager.SetUpReplay(state, movie ?? clip, state.Players[0].NetId); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("already set")) {
                Log("setup: " + ex.Message + " -> cleanup and retry");
                ClearStaleRun(manager, true);
                state = RunState.FromSerializable((movie ?? clip).serializableRun);
                manager.SetUpReplay(state, movie ?? clip, state.Players[0].NetId);
            }
            bool shuffle = System.Environment.GetEnvironmentVariable("SPIRE_PRACTICE_SHUFFLE") == "1";
            // 早送りは「同じ乱数」でないと記録と食い違うので、引き直しは到着した後で行う
            if (shuffle && turn <= 1) {
                foreach (var stream in new[] { RunRngType.Shuffle, RunRngType.MonsterAi })
                    state.Rng.MockRng(stream, BitConverter.ToUInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)));
            }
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
            live = turn <= 1;
            Action<NetChecksumData, string, NetFullCombatState> onTurnStart = (d, c, st) => { if (c != null && c.StartsWith("After player turn start", StringComparison.OrdinalIgnoreCase)) turnStarts++; };
            if (turn > 1) { turnStarts = 0; manager.ChecksumTracker.ChecksumGenerated += onTurnStart; }
            await manager.LoadIntoLatestMapCoord(AbstractRoom.FromSerializable(clip.serializableRun.PreFinishedRoom, state));
            if (turn > 1) {
                var fast = SaveManager.Instance.PrefsSave.FastMode;
                SaveManager.Instance.PrefsSave.FastMode = FastModeType.Instant;
                try { await FastForward(movie, state, turn); }
                finally { SaveManager.Instance.PrefsSave.FastMode = fast; manager.ChecksumTracker.ChecksumGenerated -= onTurnStart; }
                try { manager.ChecksumTracker.LoadReplayChecksums(null, manager.ChecksumTracker.NextId); } catch { }
                live = true;
                if (!CombatManager.Instance.IsInProgress) throw new InvalidDataException(Loc.L("指定のターンに届く前に戦闘が終わりました。ターン数を減らしてください。", "The fight ended before reaching that turn. Choose an earlier turn."));
                if (shuffle) foreach (var stream in new[] { RunRngType.Shuffle, RunRngType.MonsterAi })
                    state.Rng.MockRng(stream, BitConverter.ToUInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)));
            }
            CombatManager.Instance.CombatEnded += _ => LibraryScreen.Finished();
            LibraryScreen.PracticeBar(shuffle, turn);
            Quiet.SetMute(false);
            GD.Print("SpirePractice combat ready");
        } catch (Exception e) {
            GD.PushError(e.ToString());
            Quiet.SetMute(false);
            LibraryScreen.PracticeError(e.Message);
        }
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
    // 12/4: 記録の操作を、指定ターンの最初の操作の前まで流す(開発用ラボ SimProbe の load tN と同じ手順)
    static async Task FastForward(CombatReplay replay, RunState state, int stopRound)
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var manager = RunManager.Instance;
        while (manager.ActionExecutor.IsPaused) await root.AwaitProcessFrame();
        foreach (var ev in replay.events) {
            var cs = CombatManager.Instance.DebugOnlyGetState();
            if (!CombatManager.Instance.IsInProgress && cs == null) break;
            if (ev.eventType == CombatReplayEventType.GameAction && (cs?.RoundNumber ?? 0) >= stopRound) break;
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
                            int guard = 0;
                            while (CombatManager.Instance.IsInProgress && turnStarts <= before && guard++ < 3000) await root.AwaitProcessFrame();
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
        }
        var done = manager.ActionExecutor.FinishedExecutingActions();
        var sw = Stopwatch.StartNew();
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
            bool other = Process.GetProcessesByName(name).Length > 1;   // 自分以外のゲーム(=練習の窓)が動いている
            if (other) { SetMute(true); muted = true; }   // 毎秒かけ直す(ゲーム側が音を戻しても、また消す)
            else if (muted) { SetMute(false); muted = false; }
        } catch { }
    }
}
