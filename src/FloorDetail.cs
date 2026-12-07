using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace SpirePractice;

// 12/4: 各階で何があったか(戦う敵・イベントの選択・報酬で選んだ/選ばなかったもの・ショップ・休憩など)を、ゲーム内の文字で出す。
// 材料はランの履歴(map_point_history)で、ビューアと同じもの。
internal static class FloorDetail
{
    static JsonElement P(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) ? v : default;
    static string S(JsonElement e, string n) { var v = P(e, n); return v.ValueKind == JsonValueKind.String ? v.GetString() : null; }
    static int I(JsonElement e, string n) { var v = P(e, n); return v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0; }
    static string Esc(string s) => (s ?? "").Replace("[", "[lb]");
    static string Pretty(string entry)
    {
        var t = (entry ?? "").Replace('_', ' ').ToLowerInvariant();
        return t.Length == 0 ? "?" : char.ToUpperInvariant(t[0]) + t.Substring(1);
    }
    static IEnumerable<JsonElement> Arr(JsonElement e, string n) { var v = P(e, n); return v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToList() : new List<JsonElement>(); }

    static string Loc2(string table, string key)
    {
        try {
            var t = new MegaCrit.Sts2.Core.Localization.LocString(table, key).GetFormattedText();
            if (!string.IsNullOrEmpty(t) && t != key && !t.Contains(".title")) return t;
        } catch { }
        return null;
    }
    // 「RELIC.X」「CARD.X」…は LogView の名前引きに任せる
    static string N(string id) => id == null ? "?" : LogView.Name(id);
    static string Strip(string t) => System.Text.RegularExpressions.Regex.Replace(t ?? "", "\\[[^\\]]*\\]|\\{[^}]*\\}", "");

    internal static string EventName(string modelId)
    {
        string entry = modelId != null && modelId.Contains('.') ? modelId.Substring(modelId.IndexOf('.') + 1) : modelId;
        return Strip(Loc2("events", entry + ".title")) is { Length: > 0 } s ? s : Pretty(entry);
    }

    static string OptName(string key) { var p = (key ?? "").Split('.'); return p.Length >= 2 ? p[p.Length - 2] : (key ?? ""); }

    static string Pick(string text, bool picked) => picked ? $"[color=#7fd3a0]▶ {Esc(text)}[/color]" : $"[color=#8a93a6]・ {Esc(text)}[/color]";
    static string Join(IEnumerable<string> xs) => string.Join(Loc.L("、", ", "), xs);

    internal static string Build(JsonElement e)
    {
        var sb = new StringBuilder();
        void Line(string k, string v) { if (!string.IsNullOrEmpty(v)) sb.Append($"[b]{k}[/b]  {v}\n"); }
        void Block(string k, IEnumerable<string> lines) { var l = lines.ToList(); if (l.Count > 0) sb.Append($"[b]{k}[/b]\n  " + string.Join("\n  ", l) + "\n"); }

        var rooms = Arr(e, "rooms").ToList();
        if (rooms.Count > 0) {
            var mons = Arr(rooms[0], "monster_ids").Select(m => N(m.GetString())).ToList();
            if (mons.Count > 0) Line(Loc.L("敵", "Enemies"), Esc(Join(mons)));
        }
        var ps0 = Arr(e, "player_stats").ToList();
        if (ps0.Count == 0) return sb.ToString().TrimEnd();
        var s = ps0[0];

        Block(Loc.L("古き者の選択", "Ancient's offer"), Arr(s, "ancient_choice").Select(c => {
            var t = P(c, "title"); string name = Strip(Loc2(S(t, "table") ?? "relics", S(t, "key") ?? "")) ?? "";
            if (string.IsNullOrEmpty(name)) name = N("RELIC." + S(c, "TextKey"));
            return Pick(name, P(c, "was_chosen").ValueKind == JsonValueKind.True);
        }));
        var evs = Arr(s, "event_choices").Select(c => {
            var t = P(c, "title"); var tx = Strip(Loc2(S(t, "table") ?? "events", S(t, "key") ?? ""));
            return string.IsNullOrEmpty(tx) ? Pretty(OptName(S(t, "key"))) : tx;
        }).ToList();
        if (evs.Count > 0) Line(Loc.L("イベントで選んだもの", "Event choice"), Esc(Join(evs)));
        bool shop = (S(e, "map_point_type") ?? "").ToLowerInvariant() == "shop";
        var cc = Arr(s, "card_choices").ToList();
        if (shop) {
            // 買ったカードは cards_gained が実体(bought_* が無い記録もある)。無色は品揃えに載らないのでここで足す
            var boughtCards = Arr(s, "cards_gained").Select(c => N(S(c, "id"))).ToList();
            foreach (var x in Arr(s, "bought_colorless").Concat(Arr(s, "bought_cards")).Select(y => N(y.GetString()))) if (!boughtCards.Contains(x)) boughtCards.Add(x);
            Block(Loc.L("ショップのカード", "Shop cards"), boughtCards.Select(n => Pick(n, true)).Concat(cc.Select(c => Pick(N(S(P(c, "card"), "id")), false))));
            var removed = Arr(s, "cards_removed").Select(c => N(S(c, "id"))).ToList();
            Block(Loc.L("カード削除", "Card removal"), removed.Count > 0 ? removed.Select(n => Pick(n + Loc.L("　を削除", " removed"), true)) : new[] { Pick(Loc.L("(使わなかった)", "(not used)"), false) });
        }
        else if (cc.Count > 0) {
            Block(Loc.L("カード報酬", "Card reward"), cc.Select(c => Pick(N(S(P(c, "card"), "id")), P(c, "was_picked").ValueKind == JsonValueKind.True)));
            if (!cc.Any(c => P(c, "was_picked").ValueKind == JsonValueKind.True)) sb.Append("  " + Loc.L("(どれも取らなかった)", "(skipped all)") + "\n");
        }
        else Line(Loc.L("入手カード", "Cards gained"), Esc(Join(Arr(s, "cards_gained").Select(c => N(S(c, "id"))))));
        Block(shop ? Loc.L("ショップの品揃え(レリック)", "Shop stock (relics)") : Loc.L("レリック", "Relic reward"), Arr(s, "relic_choices").Select(c => Pick(N(S(c, "choice")), P(c, "was_picked").ValueKind == JsonValueKind.True)));
        Block(shop ? Loc.L("ショップの品揃え(ポーション)", "Shop stock (potions)") : Loc.L("ポーション報酬", "Potion reward"), Arr(s, "potion_choices").Select(c => Pick(N(S(c, "choice")), P(c, "was_picked").ValueKind == JsonValueKind.True)));
        Line(Loc.L("ショップで買ったレリック", "Bought relics"), Esc(Join(Arr(s, "bought_relics").Select(x => N(x.GetString())))));
        Line(Loc.L("ショップで買ったポーション", "Bought potions"), Esc(Join(Arr(s, "bought_potions").Select(x => N(x.GetString())))));
        Line(Loc.L("使ったポーション", "Potions used"), Esc(Join(Arr(s, "potion_used").Select(x => N(x.GetString())))));
        Line(Loc.L("捨てたポーション", "Potions discarded"), Esc(Join(Arr(s, "potion_discarded").Select(x => N(x.GetString())))));
        Line(Loc.L("休憩", "Rest site"), Esc(Join(Arr(s, "rest_site_choices").Select(x => {
            var k = x.GetString();
            return k == "HEAL" ? Loc.L("休む", "Rest") : k == "SMITH" ? Loc.L("鍛える", "Smith") : Pretty(k);
        }))));
        Line(Loc.L("強化", "Upgraded"), Esc(Join(Arr(s, "upgraded_cards").Select(x => N(x.GetString())))));
        if (!shop) Line(Loc.L("削除", "Removed"), Esc(Join(Arr(s, "cards_removed").Select(c => N(S(c, "id"))))));
        Line(Loc.L("エンチャント", "Enchanted"), Esc(Join(Arr(s, "cards_enchanted").Select(c => N(S(P(c, "card"), "id")) + " ← " + (S(c, "enchantment") ?? "").Replace("ENCHANTMENT.", "")))));

        var g = new List<string>();
        if (I(s, "gold_gained") > 0) g.Add("+" + I(s, "gold_gained"));
        if (I(s, "gold_spent") > 0) g.Add(Loc.L("使用 ", "spent ") + I(s, "gold_spent"));
        if (I(s, "gold_lost") > 0) g.Add(Loc.L("失う ", "lost ") + I(s, "gold_lost"));
        if (I(s, "gold_stolen") > 0) g.Add(Loc.L("盗まれた ", "stolen ") + I(s, "gold_stolen"));
        Line(Loc.L("ゴールド", "Gold"), I(s, "current_gold") + (g.Count > 0 ? "  (" + string.Join(" / ", g) + ")" : ""));
        if (I(s, "max_hp_gained") > 0) Line(Loc.L("最大HP", "Max HP"), "+" + I(s, "max_hp_gained"));
        if (I(s, "max_hp_lost") > 0) Line(Loc.L("最大HP", "Max HP"), "-" + I(s, "max_hp_lost"));
        if (I(s, "hp_healed") > 0) Line(Loc.L("回復", "Healed"), "+" + I(s, "hp_healed"));
        return sb.ToString().TrimEnd();
    }
}
