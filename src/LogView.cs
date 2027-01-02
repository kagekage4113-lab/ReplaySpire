using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace SpirePractice;

// 12/4: 記録した戦闘ログを、ゲーム内の文字(BBCode)で読める形にする。見せ方はビューア(run_viewer)に合わせた簡易版。
// 名前はゲーム自身の文字表から引く(英語名のままの時は、ID を整形して出す)。
internal static class LogView
{
    internal sealed class Turn { public int R; public string Title, Summary, Body; }
    sealed class Ev { public JsonElement J; public string K, S; public int R; public bool Tail; }
    static JsonElement P(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) ? v : default;
    static string S(JsonElement e, string n) { var v = P(e, n); return v.ValueKind == JsonValueKind.String ? v.GetString() : null; }
    static int I(JsonElement e, string n, int def = 0) { var v = P(e, n); return v.ValueKind == JsonValueKind.Number ? v.GetInt32() : def; }
    static string Esc(string s) => (s ?? "").Replace("[", "[lb]");

    // ---- 名前 ----
    static readonly Dictionary<string, string> nameCache = new();
    static readonly Dictionary<string, string> modelTypes = new() {
        ["CARD"] = "MegaCrit.Sts2.Core.Models.CardModel", ["POWER"] = "MegaCrit.Sts2.Core.Models.PowerModel", ["MONSTER"] = "MegaCrit.Sts2.Core.Models.MonsterModel",
        ["POTION"] = "MegaCrit.Sts2.Core.Models.PotionModel", ["RELIC"] = "MegaCrit.Sts2.Core.Models.RelicModel", ["ENCOUNTER"] = "MegaCrit.Sts2.Core.Models.EncounterModel" };
    static string Pretty(string entry)
    {
        var t = Regex.Replace(entry ?? "", "_(POWER|MOVE(_\\d+)?)$", "").Replace('_', ' ').ToLowerInvariant();
        return t.Length == 0 ? "?" : char.ToUpperInvariant(t[0]) + t.Substring(1);
    }
    internal static string Name(string id)
    {
        if (string.IsNullOrEmpty(id)) return "?";
        if (nameCache.TryGetValue(id, out var c)) return c;
        string res = null; int dot = id.IndexOf('.');
        string cat = dot > 0 ? id.Substring(0, dot) : "", entry = dot > 0 ? id.Substring(dot + 1) : id;
        string seg = null; var m = Regex.Match(entry, "_(FRONT|MIDDLE|BACK)$");
        if (m.Success) { seg = m.Groups[1].Value == "FRONT" ? Loc.L("前","Front") : m.Groups[1].Value == "MIDDLE" ? Loc.L("中","Mid") : Loc.L("後","Back"); entry = entry.Substring(0, m.Index); }
        if (modelTypes.TryGetValue(cat, out var tn)) {
            foreach (var e in new[] { entry, id.Substring(dot + 1), Regex.Replace(entry, "_POWER$", "") }) {
                try {
                    var type = AccessTools.TypeByName(tn); if (type == null) break;
                    var model = typeof(ModelDb).GetMethods().First(mi => mi.Name == "GetById" && mi.IsGenericMethodDefinition && mi.GetParameters().Length == 1).MakeGenericMethod(type).Invoke(null, new object[] { new ModelId(cat, e) });
                    var title = model?.GetType().GetProperty("Title")?.GetValue(model);
                    if (title is string ts) res = ts;
                    else if (title != null) res = title.GetType().GetMethod("GetFormattedText", Type.EmptyTypes)?.Invoke(title, null) as string;
                    if (!string.IsNullOrEmpty(res)) break;
                } catch { }
            }
        }
        res = string.IsNullOrEmpty(res) ? Pretty(entry) : res;
        if (seg != null) res += "(" + seg + ")";
        nameCache[id] = res; return res;
    }
    static readonly Dictionary<string, string> moveCache = new();
    static string MoveName(string mon, string mv)
    {
        string key = mon + "|" + mv;
        if (moveCache.TryGetValue(key, out var c)) return c;
        string res = null;
        try {
            string m = Regex.Replace((mon ?? "").Replace("MONSTER.", ""), "_(FRONT|MIDDLE|BACK)$", ""), v = Regex.Replace(mv ?? "", "_MOVE(_\\d+)?$", "");
            var ls = new MegaCrit.Sts2.Core.Localization.LocString("monsters", $"{m}.moves.{v}.title");
            var t = ls.GetFormattedText();
            if (!string.IsNullOrEmpty(t) && !t.Contains(".moves.")) res = t;
        } catch { }
        res ??= (mv == "STUNNED" ? Loc.L("気絶", "Stunned") : Pretty(mv));
        moveCache[key] = res; return res;
    }
    static string Cr(JsonElement c)
    {
        if (c.ValueKind == JsonValueKind.String) return c.GetString() == "PLAYER" ? Loc.L("自分", "You") : Name(c.GetString());
        if (P(c, "p").ValueKind == JsonValueKind.True) return Loc.L("自分", "You");
        var m = S(c, "m"); return m != null ? Name(m) : (S(c, "n") ?? "?");
    }
    static bool IsPlayer(JsonElement c) => (c.ValueKind == JsonValueKind.String && c.GetString() == "PLAYER") || P(c, "p").ValueKind == JsonValueKind.True;
    static string CardTxt(JsonElement c)
    {
        if (c.ValueKind == JsonValueKind.Undefined) return "?";
        string id = c.ValueKind == JsonValueKind.String ? c.GetString() : S(c, "id"); int up = I(c, "up");
        return $"[color=#e8d9a8]{Esc(Name(id))}{(up > 0 ? (up > 1 ? "+" + up : "+") : "")}[/color]";
    }

    // ---- 画像(ゲームのもの)。無ければ文字で代用 ----
    static readonly Dictionary<string, bool> existsCache = new();
    static bool Has(string path) { if (!existsCache.TryGetValue(path, out var b)) { try { b = ResourceLoader.Exists(path); } catch { b = false; } existsCache[path] = b; } return b; }
    static string Img(string path, int size, string fallback) => Has(path) ? $"[img={size}]{path}[/img]" : fallback;
    static string Block() => Img("res://images/ui/combat/block.png", 16, Loc.L("盾", "Block"));
    static string Star() => Img("res://images/packed/sprite_fonts/star_icon.png", 16, "★");
    static string Energy(string ch) => Img($"res://images/packed/sprite_fonts/{(ch ?? "colorless").ToLowerInvariant()}_energy_icon.png", 16, "E");
    static string PowerIcon(string id)
    {
        string e = (id ?? "").Replace("POWER.", "").ToLowerInvariant();
        return Img($"res://images/powers/{e}.png", 16, "");
    }
    static readonly string[] Debuffs = { "weak", "vulnerable", "frail", "poison", "doom", "slow", "constrict", "entangle", "no_block", "confus", "hex", "shackle", "chains", "strangle", "down", "lose_", "dying" };
    static string Chips(JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array) return "";
        var sb = new List<string>();
        foreach (var q in list.EnumerateArray()) {
            int amt = I(q, "amt"); if (amt == 0) continue;
            string id = S(q, "id") ?? ""; bool deb = amt < 0 || Debuffs.Any(k => id.ToLowerInvariant().Contains(k));
            sb.Add($"{PowerIcon(id)}[color={(deb ? "#e07a7a" : "#8fd19e")}]{Esc(Name(id))} {amt}[/color]");
        }
        return string.Join("　", sb);
    }
    static readonly Dictionary<string, string> orbJp = new() { ["LIGHTNING_ORB"] = "電気", ["FROST_ORB"] = "氷結", ["DARK_ORB"] = "闇", ["PLASMA_ORB"] = "プラズマ", ["GLASS_ORB"] = "ガラス" };
    static readonly Dictionary<string, string> orbEn = new() { ["LIGHTNING_ORB"] = "Lightning", ["FROST_ORB"] = "Frost", ["DARK_ORB"] = "Dark", ["PLASMA_ORB"] = "Plasma", ["GLASS_ORB"] = "Glass" };
    static string OrbName(string id) { var d = Loc.Ja ? orbJp : orbEn; return d.TryGetValue(id, out var v) ? v : id; }

    static List<Turn> One(string msg) => new() { new Turn { R = -99, Title = Loc.L("ログなし", "No log"), Summary = "", Body = msg } };
    static string HpBar(int hp, int mx, string col)
    {
        if (mx < hp) mx = hp; if (mx <= 0) return "";
        int cells = 16, on = (int)Math.Round(Math.Max(0, hp) / (double)mx * cells);
        return $"[color={col}]{new string('█', on)}[/color][color=#3a3f4b]{new string('█', cells - on)}[/color] {hp}/{mx}" + (mx > hp ? $" (-{mx - hp})" : "");
    }
    static string Piles(JsonElement pc)
    {
        var hand = P(pc, "Hand"); if (hand.ValueKind != JsonValueKind.Object) return "";
        string N(string k) { var c = P(P(pc, k), "Cards"); return c.ValueKind == JsonValueKind.Array ? (c.GetArrayLength() >= 24 ? "24+" : c.GetArrayLength().ToString()) : "?"; }
        var cards = P(hand, "Cards"); var names = cards.ValueKind == JsonValueKind.Array ? cards.EnumerateArray().Select(CardTxt) : Enumerable.Empty<string>();
        return $"　　[color=#8a93a6]{Loc.L("手札", "Hand")} {N("Hand")}・{Loc.L("山札", "Draw")} {N("DrawPile")}・{Loc.L("捨て札", "Discard")} {N("DiscardPile")}・{Loc.L("廃棄", "Exhaust")} {N("ExhaustPile")}[/color]\n　　{Loc.L("手札", "Hand")}: {string.Join(Loc.L("、", ", "), names)}\n";
    }
    public static List<Turn> Build(string path, string character)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(File.ReadAllBytes(path)); } catch { return One(Loc.L("記録を読めません。", "Cannot read the recording.")); }
        using (doc) {
            if (!doc.RootElement.TryGetProperty("log", out var log) || log.ValueKind != JsonValueKind.Array || log.GetArrayLength() == 0)
                return One(Loc.L("この戦闘のログはありません(ログ記録に対応する前の記録です)。", "This combat has no log (recorded before logging was supported)."));
            var evs = new List<Ev>(); int lr = -1; string ls = null;
            foreach (var j in log.EnumerateArray()) {
                var ev = new Ev { J = j, K = S(j, "k"), R = I(j, "r", -1), S = S(j, "s") };
                if (ev.R < 0 || ev.S == null) {
                    var mm = Regex.Match(S(j, "h") ?? "", @"^Rd (\d+) \((Player|Enemy) turn\)");
                    if (mm.Success) { ev.R = int.Parse(mm.Groups[1].Value); ev.S = mm.Groups[2].Value; }
                }
                if (ev.R >= 0 && ev.S != null) { lr = ev.R; ls = ev.S; } else if (lr >= 0) { ev.R = lr; ev.S = ls; }
                evs.Add(ev);
            }
            // 敵の「効果→行動」の記録順を、「行動→効果」に直す
            var ordered = new List<Ev>(); var seg = new List<Ev>(); bool had = false;
            void Flush(Ev mv) { if (mv != null) { ordered.Add(mv); had = true; } ordered.AddRange(seg); seg.Clear(); }
            void Tail() { if (seg.Count > 0 && had) seg[0].Tail = true; Flush(null); had = false; }
            foreach (var e in evs) {
                if (e.S == "Enemy") { if (e.K == "MonsterPerformedMove") Flush(e); else seg.Add(e); }
                else { Tail(); ordered.Add(e); }
            }
            Tail();
            var ts = new Dictionary<int, JsonElement>();
            foreach (var e in ordered) if (e.K == "TurnStartState" && e.R >= 0) ts[e.R] = e.J;
            bool hasStars = ordered.Any(e => e.K == "StarsModified");
            string en = Energy(character), bl = Block(), st = Star();

            var turns = new List<Turn>(); var buf = new StringBuilder();
            int curR = int.MinValue, plays = 0, dealt = 0, taken = 0; string lastSide = null;
            List<string> draw = null; string playHead = null; var playSubs = new List<string>();
            List<JsonElement> dg = null; string pgKey = null; JsonElement pgActor = default; List<string> pgItems = null;
            var killed = new HashSet<string>();
            void SubLine(string q) { if (playHead != null) playSubs.Add(q); else buf.Append("　　" + q + "\n"); }
            void FlushDraw() { if (draw != null) { buf.Append("　" + Loc.L("ドロー", "Draw") + ": " + string.Join(Loc.L("、", ", "), draw) + "\n"); draw = null; } }
            void FlushPlay() { if (playHead != null) { buf.Append("　" + playHead + "\n"); foreach (var q in playSubs) buf.Append("　　" + q + "\n"); playHead = null; playSubs.Clear(); } }
            string CrKey(JsonElement c) => (IsPlayer(c) ? "p" : "m") + "|" + (P(c, "i").ValueKind == JsonValueKind.Number ? I(c, "i").ToString() : (S(c, "n") ?? ""));
            void FlushDmg()
            {
                if (dg == null) return;
                var order = new List<string>(); var by = new Dictionary<string, (JsonElement r, List<int> hits, int tot, int blk, bool kill, JsonElement dealer)>();
                foreach (var d in dg) {
                    var r = P(d, "r"); var recv = P(r, "Receiver"); string k = CrKey(recv);
                    int unb = P(r, "UnblockedDamage").ValueKind == JsonValueKind.Number ? I(r, "UnblockedDamage") : I(r, "TotalDamage");
                    if (!by.ContainsKey(k)) { by[k] = (r, new List<int>(), 0, 0, false, P(d, "d")); order.Add(k); }
                    var o = by[k]; o.hits.Add(unb); o.tot += unb; o.blk += I(r, "BlockedDamage"); if (P(r, "WasTargetKilled").ValueKind == JsonValueKind.True) o.kill = true; by[k] = o;
                }
                foreach (var k in order) if (by[k].kill) killed.Add(k);
                foreach (var k in order) {
                    var o = by[k]; var recv = P(o.r, "Receiver"); bool isP = IsPlayer(recv);
                    string q = isP ? $"{(o.dealer.ValueKind != JsonValueKind.Undefined && !IsPlayer(o.dealer) ? Esc(Cr(o.dealer)) + Loc.L("から ", " from ") : "")}{o.tot} {Loc.L("ダメージ", "damage")}" : $"{Esc(Cr(recv))} {Loc.L("に", "takes")} {o.tot} {Loc.L("ダメージ", "damage")}";
                    if (!isP && (S(o.r, "Props") ?? "").Contains("Unpowered")) q += Loc.L(" (効果)", " (effect)");
                    if (o.hits.Count > 1) q += o.hits.All(h => h == o.hits[0]) ? $"({o.hits[0]}×{o.hits.Count})" : $"({string.Join("+", o.hits)})";
                    if (o.blk > 0) q += $"({Loc.L("ブロック", "Block")} {o.blk})";
                    if (o.kill) q += Loc.L(" ・倒した", " - defeated");
                    SubLine(isP ? $"[color=#e07a7a]{q}[/color]" : q);
                }
                dg = null;
            }
            void FlushPow()
            {
                if (pgItems == null) return;
                string txt = string.Join(Loc.L("・", " / "), pgItems);
                SubLine(IsPlayer(pgActor) ? txt : $"{txt}({Esc(Cr(pgActor))})");
                pgItems = null; pgKey = null;
            }
            void FlushAll() { FlushDmg(); FlushPow(); FlushDraw(); FlushPlay(); }
            void CloseTurn()
            {
                if (curR == int.MinValue) return;
                FlushAll();
                var stats = new List<string>();
                // 次のターン開始時の状態との差から、与えたダメージ・受けたダメージを出す(操作の記録が無い戦闘でも分かる)
                int? dealtS = null, takenS = null;
                if (curR >= 0 && ts.TryGetValue(curR, out var t0)) {
                    var me0 = P(t0, "me");
                    if (P(me0, "hp").ValueKind == JsonValueKind.Number && I(me0, "hp") >= 0) stats.Add($"HP {I(me0, "hp")}/{I(me0, "maxHp")}");
                    if (ts.TryGetValue(curR + 1, out var t1)) {
                        var me1 = P(t1, "me");
                        if (P(me0, "hp").ValueKind == JsonValueKind.Number && P(me1, "hp").ValueKind == JsonValueKind.Number)
                            takenS = Math.Max(0, I(me0, "hp") - I(me1, "hp"));
                        var next = new Dictionary<string, int>();
                        var en1 = P(t1, "enemies"); if (en1.ValueKind == JsonValueKind.Array) foreach (var x in en1.EnumerateArray()) next[CrKey(x)] = I(x, "hp");
                        int d = 0; var en0 = P(t0, "enemies");
                        if (en0.ValueKind == JsonValueKind.Array) foreach (var x in en0.EnumerateArray()) { int h0 = Math.Max(0, I(x, "hp")); next.TryGetValue(CrKey(x), out var h1); d += Math.Max(0, h0 - Math.Max(0, h1)); }
                        dealtS = d;
                    }
                }
                int showDealt = dealtS ?? dealt, showTaken = takenS ?? taken;
                if (curR >= 0 || dealt > 0 || taken > 0) {
                    if (dealtS != null || plays > 0 || dealt > 0) stats.Add(Loc.L("与", "Dealt ") + showDealt);
                    if (takenS != null || showTaken > 0) stats.Add(Loc.L("被", "Taken ") + showTaken);
                }
                if (plays > 0) stats.Add(plays + Loc.L("枚", " cards"));
                turns.Add(new Turn { R = curR, Title = curR < 0 ? Loc.L("戦闘開始", "Combat start") : $"{Loc.L("ターン", "Turn")} {curR}", Summary = string.Join("　", stats), Body = buf.ToString() });
                buf.Clear(); plays = dealt = taken = 0; lastSide = null;
            }
            foreach (var e in ordered) {
                try {
                    var j = e.J; int gk = e.R >= 0 ? e.R : -1;
                    if (curR == int.MinValue || curR != gk) {
                        CloseTurn(); curR = gk;
                        if (gk >= 0) {
                            buf.Append("[color=#7fd3a0]" + Loc.L("自分の行動", "Your actions") + "[/color]\n");
                            if (ts.TryGetValue(gk, out var t) && P(P(t, "me"), "hp").ValueKind == JsonValueKind.Number && I(P(t, "me"), "hp") >= 0) {
                                var me = P(t, "me");
                                buf.Append($"　[b]{Loc.L("自分", "You")}[/b]  {HpBar(I(me, "hp"), I(me, "maxHp"), "#4caf7a")}\n");
                                buf.Append($"　　{bl}{I(me, "block")}　{en}{(I(t, "energy", -1) >= 0 ? I(t, "energy").ToString() : "?")}" +
                                    (hasStars && I(t, "stars", -1) >= 0 ? $"　{st}{I(t, "stars")}" : "") + "\n");
                                var pc = Chips(P(me, "powers")); if (pc != "") buf.Append("　　" + pc + "\n");
                                var orbs = P(t, "orbs");
                                if (orbs.ValueKind == JsonValueKind.Array && orbs.GetArrayLength() > 0)
                                    buf.Append("　　" + Loc.L("オーブ", "Orbs") + ": " + string.Join(Loc.L("・", " / "), orbs.EnumerateArray().Select(o => { var s = (o.ValueKind == JsonValueKind.String ? o.GetString() : "").Replace("ORB.", ""); return OrbName(s); })) + "\n");
                                buf.Append(Piles(P(t, "pcs")));
                                var enemies = P(t, "enemies");
                                if (enemies.ValueKind == JsonValueKind.Array) foreach (var x in enemies.EnumerateArray()) {
                                    string nx = S(x, "next");
                                    buf.Append($"　[b][color=#e0a0a0]{Esc(Cr(x))}[/color][/b]  {HpBar(I(x, "hp"), I(x, "maxHp"), "#c0504d")}\n");
                                    buf.Append($"　　{bl}{I(x, "block")}" + (nx != null ? $"　{Loc.L("次の手", "Next")}: {Esc(MoveName(S(x, "m"), nx))}" : "") + "\n");
                                    var ec = Chips(P(x, "powers")); if (ec != "") buf.Append("　　　" + ec + "\n");
                                }
                            }
                        }
                    }
                    if (e.K != "DamageReceived") FlushDmg();
                    if (e.K != "PowerReceived") FlushPow();
                    if (e.S != null && e.S != lastSide) {
                        if (e.S == "Enemy" && lastSide != null) { FlushAll(); buf.Append("[color=#e0a0a0]" + Loc.L("敵の行動", "Enemy actions") + "[/color]\n"); }
                        lastSide = e.S;
                    }
                    if (e.Tail) { FlushAll(); buf.Append("[color=#8a93a6]　" + Loc.L("敵ターン終了時", "End of enemy turn") + "[/color]\n"); }
                    if (e.K != "CardDrawn") FlushDraw();
                    switch (e.K) {
                        case "CardDrawn": FlushPlay(); (draw ??= new List<string>()).Add(CardTxt(P(j, "Card"))); break;
                        case "CardPlayStarted": {
                            FlushPlay(); plays++;
                            var cp = P(j, "CardPlay"); var rs = P(cp, "Resources"); var cs = new List<string>();
                            if (I(rs, "EnergySpent") > 0) cs.Add(en + I(rs, "EnergySpent")); if (I(rs, "StarsSpent") > 0) cs.Add(st + I(rs, "StarsSpent"));
                            var tg = P(cp, "Target");
                            playHead = $"{Loc.L("プレイ", "Play")}: {CardTxt(P(cp, "Card"))}{(cs.Count > 0 ? " [color=#8a93a6](" + string.Join(" ", cs) + ")[/color]" : "")}" +
                                (tg.ValueKind != JsonValueKind.Undefined && tg.ValueKind != JsonValueKind.Null && !IsPlayer(tg) ? " → " + Esc(Cr(tg)) : "");
                            break; }
                        case "CardPlayFinished": FlushPlay(); break;
                        case "DamageReceived": {
                            var r = P(j, "Result"); (dg ??= new List<JsonElement>()).Add(JsonSerializer.SerializeToElement(new { r, d = P(j, "Dealer") }, new JsonSerializerOptions()));
                            int uh = P(r, "UnblockedDamage").ValueKind == JsonValueKind.Number ? I(r, "UnblockedDamage") : I(r, "TotalDamage");
                            if (IsPlayer(P(r, "Receiver"))) taken += uh; else dealt += uh;
                            break; }
                        case "BlockGained": {
                            var rc = P(j, "Receiver");
                            SubLine($"{bl} +{I(j, "Amount")}" + (rc.ValueKind != JsonValueKind.Undefined && !IsPlayer(rc) ? $" ({Esc(Cr(rc))})" : "") +
                                (P(j, "CardPlay").ValueKind == JsonValueKind.Undefined && !(S(j, "Props") ?? "").Contains("Move") && IsPlayer(rc) ? Loc.L(" (効果)", " (effect)") : ""));
                            break; }
                        case "EnergyChanged": SubLine($"{en} {(I(j, "Amount") > 0 ? "+" : "")}{I(j, "Amount")}"); break;
                        case "MonsterPerformedMove": {
                            FlushPlay();
                            var mo = P(j, "Monster"); var tgs = P(j, "Targets");
                            var names = tgs.ValueKind == JsonValueKind.Array ? tgs.EnumerateArray().Where(x => !IsPlayer(x)).Select(x => Esc(Cr(x))) : Enumerable.Empty<string>();
                            buf.Append($"　{Esc(Name(S(mo, "id")))}{Loc.L(" が ", " uses ")}{Esc(MoveName(S(mo, "id"), S(P(j, "Move"), "id")))}{Loc.L(" を使用", "")}{(names.Any() ? " → " + string.Join(Loc.L("、", ", "), names) : "")}\n");
                            break; }
                        case "PowerReceived": {
                            var a = P(j, "a"); string k = CrKey(a);
                            string item = $"{PowerIcon(S(P(j, "Power"), "id"))}{Esc(Name(S(P(j, "Power"), "id")))} {(I(j, "Amount") > 0 ? "+" : "")}{I(j, "Amount")}";
                            if (pgItems != null && pgKey == k) pgItems.Add(item); else { FlushPow(); pgKey = k; pgActor = a; pgItems = new List<string> { item }; }
                            break; }
                        case "StarsModified": {
                            int amt = I(j, "Amount"); int idx = ordered.IndexOf(e); var nx = idx + 1 < ordered.Count ? ordered[idx + 1] : null;
                            if (amt < 0 && nx != null && nx.K == "CardPlayStarted" && I(P(P(nx.J, "CardPlay"), "Resources"), "StarsSpent") == -amt) break;
                            SubLine($"{st} {(amt > 0 ? "+" : "")}{amt}"); break; }
                        case "CreatureAttacked": {
                            var drs = P(j, "DamageResults");
                            if (drs.ValueKind == JsonValueKind.Array) foreach (var r in drs.EnumerateArray()) {
                                var rc = P(r, "Receiver");
                                if (P(r, "WasTargetKilled").ValueKind != JsonValueKind.True || rc.ValueKind == JsonValueKind.Undefined || IsPlayer(rc)) continue;
                                string k = CrKey(rc); if (killed.Contains(k)) continue; killed.Add(k); SubLine($"{Esc(Cr(rc))}{Loc.L(" を倒した", " defeated")}");
                            }
                            break; }
                        case "CardGenerated": SubLine($"{CardTxt(P(j, "Card"))}{Loc.L(" を生成", " generated")}"); break;
                        case "CardExhausted": SubLine($"{CardTxt(P(j, "Card"))}{Loc.L(" を", " ")}{(playHead != null ? Loc.L("消耗", "exhausted") : Loc.L("廃棄(エセリアル)", "exhausted (Ethereal)"))}"); break;
                        case "CardDiscarded": SubLine($"{CardTxt(P(j, "Card"))}{Loc.L(" を捨てる", " discarded")}"); break;
                        case "OrbChanneled": { var oid = (S(P(j, "Orb"), "id") ?? "").Replace("ORB.", ""); SubLine($"{Loc.L("オーブ生成", "Orb channeled")}: {OrbName(oid)}"); break; }
                        case "Summoned": SubLine($"{Loc.L("召喚", "Summon")} {I(j, "Amount")}"); break;
                        case "ArrowShot": SubLine(Loc.L("矢を放つ", "Arrow shot")); break;
                        case "PotionUsed": FlushPlay(); buf.Append($"　{Loc.L("ポーション使用", "Potion used")}: {Esc(Name(S(P(j, "Potion"), "id")))}\n"); break;
                        case "EnergySpent": case "TurnStartState": case "CardAfflicted": break;
                        default: SubLine(Esc(e.K + (S(j, "h") != null ? ": " + S(j, "h") : ""))); break;
                    }
                } catch { buf.Append("[color=#8a93a6]　" + Loc.L("(表示できない項目)", "(unreadable item)") + "[/color]\n"); }
            }
            CloseTurn();
            return turns;
        }
    }
}
