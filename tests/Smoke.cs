// Compiled only into the isolated runtime test, never shipped.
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
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace SpirePractice;
[HarmonyPatch(typeof(Practice), "StartPractice")]
static class SmokeFixture
{
    static void Prefix()
    {
        var root = Path.GetDirectoryName(OS.GetExecutablePath());
        var actual = ProjectSettings.GlobalizePath("user://");
        if (!actual.Contains("SpirePracticeSmoke", StringComparison.OrdinalIgnoreCase))
            throw new Exception("Unexpected test user directory " + actual);
        var reader = new PacketReader();
        reader.Reset(File.ReadAllBytes(Path.Combine(root, "fixture.mcr")));
        var clip = reader.Read<CombatReplay>();
        var recorded = clip.checksumData.FirstOrDefault(c => c.context?.StartsWith("After player turn start", StringComparison.OrdinalIgnoreCase) == true);
        var piles = recorded.fullState?.Players?.FirstOrDefault().piles;
        if (piles != null) File.WriteAllText(Path.Combine(root,"recorded-start.json"),JsonSerializer.Serialize(piles.Select(p => new { pile=p.pileType.ToString(), cards=p.cards.Select(c => c.card.Id.Entry + "+" + c.card.CurrentUpgradeLevel) })));
        Directory.CreateDirectory(Library.Folder);
        string path = Path.Combine(Library.Folder, "fixture.stspuzzle");
        Library.Save(clip, path);
        string imported = Library.Import(path);
        var copy = Library.Read(imported);
        if (copy.serializableRun.Players[0].Deck.Count != clip.serializableRun.Players[0].Deck.Count)
            throw new Exception("Round trip changed the deck");
        File.WriteAllText(Path.Combine(root, "fixture-summary.txt"), $"version={clip.version} events={clip.events.Count} checks={clip.checksumData.Count} imported={Path.GetFileName(imported)} originalHP={clip.serializableRun.Players[0].CurrentHp}");
    }
}
[HarmonyPatch(typeof(LibraryScreen), "PracticeBar")]
static class SmokePlay
{
    static void Postfix() { _ = Inspect(); }
    static async Task Inspect()
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var output = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()), "smoke-result.json");
        try {
            var state = RunManager.Instance.DebugOnlyGetState();
            var p = state.Players[0];
            for (int i = 0; i < 600 && (p.PlayerCombatState.Hand.Cards.Count == 0 || p.PlayerCombatState.Phase != PlayerTurnPhase.Play); i++)
                await tree.Root.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            string[] Ids(System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Models.CardModel> cards) =>
                cards.Select(c => c.Id.Entry + "+" + c.CurrentUpgradeLevel).ToArray();
            var hand = Ids(p.PlayerCombatState.Hand.Cards);
            var draw = Ids(p.PlayerCombatState.DrawPile.Cards);
            var combat = CombatManager.Instance.DebugOnlyGetState();
            var enemies = combat.HittableEnemies.Select(e => new { id=e.Monster.Id.Entry, hp=e.CurrentHp, intent=e.Monster.NextMove?.Id }).ToArray();
            var buttons = tree.Root.FindChildren("*", "", true, false).OfType<NEndTurnButton>().ToList();
            int start = combat.RoundNumber;
            if (buttons.Count != 1 || hand.Length == 0) throw new Exception("Combat input not ready");
            buttons[0].CallReleaseLogic();
            for (int i = 0; i < 1200 && combat.RoundNumber <= start; i++)
                await tree.Root.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var report = new { hand, draw, enemies, start, next = combat.RoundNumber, buttonCount = buttons.Count };
            File.WriteAllText(output, JsonSerializer.Serialize(report));
            tree.Quit(combat.RoundNumber > start ? 0 : 1);
        } catch (Exception e) { File.WriteAllText(output, e.ToString()); tree.Quit(1); }
    }
}
