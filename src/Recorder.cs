using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Replay;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace SpirePractice;

public static class Recorder
{
    static string path, encounter;
    static CombatReplay active;
    static string logJson, mapJson, snapJson; static int logCount, snapCount;   // 12/3: 戦闘ログ(終了時に取る)とマップ
    // 12/4: 1本のMODにまとめたので、起動は Practice.Init から呼ぶ(Harmony の PatchAll も向こうで1回だけ)
    internal static void Setup(Harmony harmony)
    {
        PatchExtras(harmony);
        CombatManager.Instance.CombatEnded += room => Finish(room?.Encounter?.Id.Entry);
    }
    static bool Solo(SerializableRun run) => run?.Players?.Count == 1 &&
        System.Environment.GetEnvironmentVariable("SPIRE_PRACTICE_SESSION") == null && RunManager.Instance.NetService is not NetReplayGameService;

    [HarmonyPatch(typeof(CombatReplayWriter), nameof(CombatReplayWriter.RecordInitialState))]
    static class Start
    {
        static void Prefix(CombatReplayWriter __instance, SerializableRun __0)
        {
            Finish(null);
            encounter = null;
            if (Solo(__0)) __instance.IsEnabled = true;
        }
        static void Postfix(CombatReplay ____replay)
        {
            if (!Solo(____replay?.serializableRun)) return;
            active = ____replay;
            logJson = null; logCount = 0; mapJson = null; snapJson = null; snapCount = 0; Extras.ClearExt();
            path = Path.Combine(Library.Folder, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + Library.Extension);
            Capture();
        }
    }
    static void Capture(bool final = false)
    {
        try {
            // 終了時だけでなく途中の保存でもログを取る(戦闘終了時には履歴が消えている場合に備える)。件数が減る時は更新しない
            var l = Extras.Log(); if (l.count > 0 && l.count >= logCount) { logJson = l.json; logCount = l.count; }
            // 終了時には履歴が空のことがあるので、消える直前・ターン切替時に取っておいた控えを使う
            if (final && logCount == 0 && snapCount > 0) { logJson = snapJson; logCount = snapCount; }
            try { File.AppendAllText(Path.Combine(Library.Folder, "..", "debug_log.txt"), DateTime.Now.ToString("HH:mm:ss") + " final=" + final + " " + Extras.Diag + " kept=" + logCount + "\n"); } catch { }
            var m = Extras.Map(); if (m != null) mapJson = m;
            Library.Save(active, path, encounter, logJson, mapJson);
        }
        catch (Exception e) { GD.PushWarning("Replay Recorder: " + e.Message); }
    }
    static void Finish(string name)
    {
        if (active == null) return;
        encounter = name ?? encounter;
        Capture(true);
        active = null; path = null;
    }
    [HarmonyPatch(typeof(CombatManager), nameof(CombatManager.SetUpCombat))]
    static class Encounter
    {
        static void Postfix(CombatState __0)
        {
            encounter = __0.Encounter?.Id.Entry;
            if (active != null) Capture();
        }
    }
    // 12/4: ゲームの履歴に載らないもの(エネルギーの増減・ターン開始時の状態)を拾う。失敗しても記録そのものは止めない
    static void PatchExtras(Harmony h)
    {
        string res = "";
        void Try(string typeName, string method, string patch, string tag)
        {
            try {
                var t = AccessTools.TypeByName(typeName);
                var m = t == null ? null : AccessTools.Method(t, method);
                if (m == null) { res += tag + "=none "; return; }
                h.Patch(m, prefix: new HarmonyMethod(AccessTools.Method(typeof(Recorder), patch)));
                res += tag + "=ok ";
            } catch (Exception e) { res += tag + "=ERR(" + e.GetType().Name + ") "; }
        }
        Try("MegaCrit.Sts2.Core.Commands.PlayerCmd", "GainEnergy", nameof(OnGainEnergy), "gain");
        Try("MegaCrit.Sts2.Core.Commands.PlayerCmd", "LoseEnergy", nameof(OnLoseEnergy), "lose");
        Try("MegaCrit.Sts2.Core.Hooks.Hook", "AfterPlayerTurnStart", nameof(OnTurnStart), "turn");
        try { File.AppendAllText(Path.Combine(Library.Folder, "..", "debug_log.txt"), DateTime.Now.ToString("HH:mm:ss") + " extras " + res + "\n"); } catch { }
    }
    static void OnGainEnergy(decimal __0) { if (active != null) Extras.AddEnergy((double)__0); }
    static void OnLoseEnergy(decimal __0) { if (active != null) Extras.AddEnergy(-(double)__0); }
    static void OnTurnStart(object __0, object __2) { if (active != null) Extras.TurnStart(__0, __2); }

    // 戦闘履歴は戦闘終了前に消える(終了時に読むと空)ので、ターンの切替時と履歴クリア直前に控えを取る
    static void Snap()
    {
        try {
            var l = Extras.Log();
            if (l.count > 0 && l.count >= snapCount) { snapJson = l.json; snapCount = l.count; }
            File.AppendAllText(Path.Combine(Library.Folder, "..", "debug_log.txt"), DateTime.Now.ToString("HH:mm:ss") + " snap " + Extras.Diag + "\n");
        } catch { }
    }
    [HarmonyPatch]
    static class SnapPatches
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var n in new[] { "SwitchSides", "SwitchFromPlayerToEnemySide", "EndEnemyTurn", "LoseCombat", "Reset", "CancelCombat" }) {
                var m = AccessTools.Method(typeof(CombatManager), n);
                if (m != null) yield return m;
            }
            var c = AccessTools.Method(typeof(CombatHistory), "Clear");
            if (c != null) yield return c;
        }
        static void Prefix() => Snap();
    }
    [HarmonyPatch(typeof(CombatReplayWriter), nameof(CombatReplayWriter.StopRecording))]
    static class Stop { static void Prefix() => Finish(null); }
    [HarmonyPatch(typeof(NGameOverScreen), "_Ready")]
    static class GameOver { static void Postfix() => Finish(null); }
}
