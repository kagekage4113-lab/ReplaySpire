using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Multiplayer.Replay;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace SpirePractice;
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
static class RecordSmoke
{
    static bool started;
    static void Postfix()
    {
        if (started || System.Environment.GetEnvironmentVariable("SPIRE_QA_RECORD") != "1") return;
        started = true;
        Callable.From(() => { _ = Run(); }).CallDeferred();
    }
    static async Task Run()
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var root = Path.GetDirectoryName(OS.GetExecutablePath());
        string result = Path.Combine(root, "smoke-result.json");
        try {
            await NGame.Instance.GameStartupComplete;
            if (!ProjectSettings.GlobalizePath("user://").Contains("SpirePracticeSmoke", StringComparison.OrdinalIgnoreCase))
                throw new Exception("Expected isolated profile");
            Directory.CreateDirectory(Library.Folder);
            var before = Directory.GetFiles(Library.Folder, "*" + Library.Extension).ToHashSet();
            var reader = new PacketReader();
            reader.Reset(File.ReadAllBytes(Path.Combine(root, "fixture.mcr")));
            var sample = reader.Read<CombatReplay>();
            var save = new SaveManager(new MegaCrit.Sts2.Core.Saves.Test.MockGodotFileIo("user://qa_record"), true);
            SaveManager.MockInstanceForTesting(save);
            save.InitSettingsDataForTest(); save.InitProfileId(1); save.InitPrefsDataForTest(); save.InitProgressData(); save.SetFtuesEnabled(false);
            save.PrefsSave.UploadData = false; save.PrefsSave.FastMode = MegaCrit.Sts2.Core.Settings.FastModeType.Instant;
            sample.serializableRun.Players[0].NetId = new MegaCrit.Sts2.Core.Multiplayer.NetSingleplayerGameService().NetId;
            foreach (var item in sample.serializableRun.MapPointHistory.SelectMany(act => act).SelectMany(point => point.PlayerStats)) item.PlayerId = sample.serializableRun.Players[0].NetId;
            var state = RunState.FromSerializable(sample.serializableRun);
            await RunManager.Instance.SetUpSavedSingleplayer(state, sample.serializableRun);
            await NGame.Instance.LoadRun(state, sample.serializableRun.PreFinishedRoom);
            var player = state.Players[0];
            int ended = 0;
            for (int i = 0; i < 4800; i++) {
                await tree.Root.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                if (player.PlayerCombatState?.Phase == PlayerTurnPhase.Play && player.PlayerCombatState.TurnNumber > ended) {
                    var b = tree.Root.FindChildren("*","",true,false).OfType<NEndTurnButton>().FirstOrDefault();
                    if (b != null) { b.CallReleaseLogic(); ended=player.PlayerCombatState.TurnNumber; }
                }
                if (i % 20 != 0) continue;
                var paths = Directory.GetFiles(Library.Folder, "*" + Library.Extension).Where(p => !before.Contains(p)).ToArray();
                if (paths.Length != 1) continue;
                using var envelope = JsonDocument.Parse(File.ReadAllBytes(paths[0]));
                reader.Reset(envelope.RootElement.GetProperty("mcr").GetBytesFromBase64());
                var recorded = reader.Read<CombatReplay>();
                if (recorded.events.Count == 0 || ended < 2 || (CombatManager.Instance.IsInProgress && player.Creature.CurrentHp > 0)) continue;
                var exported = Path.Combine(root, "exchange.stspuzzle");
                File.Copy(paths[0], exported, true);
                var imported = Library.Read(Library.Import(exported));
                File.WriteAllText(result, JsonSerializer.Serialize(new { nativeEvents=recorded.events.Count, deck=imported.serializableRun.Players[0].Deck.Count,
                    encounter=envelope.RootElement.GetProperty("encounter").GetString(), ended, capture=Path.GetFileName(paths[0]) }));
                tree.Quit(); return;
            }
            throw new Exception("No completed recording, turns ended=" + ended);
        } catch(Exception e) { File.WriteAllText(result, e.ToString()); tree.Quit(1); }
    }
}
