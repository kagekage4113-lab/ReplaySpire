using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace SpirePractice;

// 戦闘ログ(ゲーム自身の CombatHistory)とマップ全体(RunState.Map)を、軽いJSON文字列にして返す。
// ゲームの型には名前で触る(リフレクション)ので、ゲームの更新で名前が変わっても「落ちずに空になる」だけで済む。
// 失敗は全部握りつぶす(記録そのものを止めない)。
internal static class Extras
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    const int MaxEntries = 4000, MaxChars = 2_000_000;
    // 巨大な参照(戦闘全体・ラン全体)につながる項目や、見ても意味の薄い項目は読まない
    static readonly HashSet<string> Skip = new() { "History", "CombatState", "RunState", "Owner", "Parent", "Node", "Scene",
        "FollowUpState", "Intents", "NextMove", "Description", "HumanReadableString", "HoverTips" };
    static readonly HashSet<string> BaseProps = new() { "Actor", "RoundNumber", "CurrentSide", "History", "Description", "HumanReadableString" };

    static object Get(object o, params string[] names)
    {
        if (o == null) return null;
        var t = o.GetType();
        foreach (var name in names) {
            try {
                var p = t.GetProperty(name, All);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o);
                var f = t.GetField(name, All);
                if (f != null) return f.GetValue(o);
            } catch { }
        }
        return null;
    }
    static bool Inherits(Type t, string name) { for (; t != null; t = t.BaseType) if (t.Name == name) return true; return false; }
    static string IdOf(object model)
    {
        var id = Get(model, "Id");
        if (id == null) return model.GetType().Name;
        var cat = Get(id, "Category"); var ent = Get(id, "Entry");
        return ent != null ? (cat != null ? cat + "." + ent : ent.ToString()) : id.ToString();
    }
    static int Num(object o) { try { return o == null ? -1 : Convert.ToInt32(o); } catch { return -1; } }

    static object Conv(object v, int depth)
    {
        if (v == null) return null;
        var t = v.GetType();
        if (v is string || v is bool) return v;
        if (v is double d) return double.IsFinite(d) ? v : null;
        if (v is float f) return float.IsFinite(f) ? v : null;
        if (t.IsPrimitive || v is decimal) return v;
        if (t.IsEnum) return v.ToString();
        if (t.Name == "ModelId") return Get(v, "Category") + "." + Get(v, "Entry");
        if (Inherits(t, "AbstractModel")) {
            var m = new Dictionary<string, object> { ["id"] = IdOf(v) };
            var up = Get(v, "CurrentUpgradeLevel", "_currentUpgradeLevel");
            if (up is int n && n > 0) m["up"] = n;
            return m;
        }
        if (t.Name == "Creature") {
            var c = new Dictionary<string, object>();
            var mon = Get(v, "Monster");
            if (mon != null) c["m"] = IdOf(mon); else c["p"] = true;
            var cid = Get(v, "CombatId"); if (cid != null) c["i"] = Num(cid);
            if (Get(v, "Name") is string nm) c["n"] = nm;
            return c;
        }
        if (t.Name == "Player") return "PLAYER";
        if (t.Name == "MoveState") return new Dictionary<string, object> { ["id"] = Get(v, "StateId", "Id")?.ToString() };
        if (v is IEnumerable en) {
            var l = new List<object>(); int k = 0;
            foreach (var x in en) { if (++k > 24) break; l.Add(Conv(x, depth + 1)); }
            return l;
        }
        if (depth >= 3) return null;
        var dict = new Dictionary<string, object>();
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance)) {
            if (!p.CanRead || p.GetIndexParameters().Length > 0 || Skip.Contains(p.Name)) continue;
            object val; try { val = p.GetValue(v); } catch { continue; }
            var cv = Conv(val, depth + 1);
            if (cv != null) dict[p.Name] = cv;
        }
        return dict;
    }

    // ---- 12/4: ゲームの履歴に載らない出来事(エネルギー獲得・ターン開始時の状態)を、履歴の「その時点の位置」つきで自前に覚えておく ----
    static readonly List<Dictionary<string, object>> Ext = new();
    internal static void ClearExt() { lock (Ext) Ext.Clear(); RealCache = new(); }
    static int EntryCount()
    {
        try {
            var ent = Get(Get(CombatManager.Instance, "History"), "Entries");
            if (ent is ICollection c) return c.Count;
            if (ent is IEnumerable en) { int n = 0; foreach (var _ in en) n++; return n; }
        } catch { }
        return 0;
    }
    static void AddExt(string kind, Dictionary<string, object> d, int round = -1, string side = null)
    {
        try { d["k"] = kind; d["pos"] = EntryCount(); d["r"] = round; d["s"] = side; lock (Ext) Ext.Add(d); } catch { }
    }
    internal static void AddEnergy(double amount)
    {
        AddExt("EnergyChanged", new Dictionary<string, object> { ["Amount"] = amount });
    }
    static Dictionary<string, object> CreatureState(object cr)
    {
        var d = new Dictionary<string, object>();
        if (cr == null) return d;
        try {
            if (Conv(cr, 0) is Dictionary<string, object> id) foreach (var kv in id) d[kv.Key] = kv.Value;
            d["hp"] = Num(Get(cr, "CurrentHp")); d["maxHp"] = Num(Get(cr, "MaxHp")); d["block"] = Num(Get(cr, "Block"));
            var pw = new List<object>();
            if (Get(cr, "Powers") is IEnumerable ps) foreach (var p in ps) { if (p != null) pw.Add(new Dictionary<string, object> { ["id"] = IdOf(p), ["amt"] = Num(Get(p, "Amount")) }); }
            d["powers"] = pw;
            // 敵の「次の手」(インテント表示用)。読めなければ付けない
            try { var mv = Get(Get(cr, "Monster"), "NextMove"); var sid = Get(mv, "StateId", "Id"); if (sid != null) d["next"] = sid.ToString(); } catch { }
        } catch { }
        return d;
    }
    // プレイヤーのターン開始時(手札を引き終え、エネルギーが入った後)の状態を覚える
    internal static void TurnStart(object state, object player)
    {
        try {
            var d = new Dictionary<string, object>();
            int round = Num(Get(state, "RoundNumber"));
            var pcs = Get(player, "PlayerCombatState", "CombatState");
            var cr = Get(player, "Creature");
            d["me"] = CreatureState(cr);
            d["energy"] = Num(Get(pcs, "Energy", "CurrentEnergy"));
            d["stars"] = Num(Get(pcs, "Stars", "CurrentStars"));
            try {
                var orbs = new List<object>();
                var q = Get(pcs, "OrbQueue", "Orbs");
                var oq = Get(q, "Orbs") ?? q;
                if (oq is IEnumerable oe) foreach (var o in oe) { if (o != null) orbs.Add(IdOf(o)); }
                if (orbs.Count > 0) d["orbs"] = orbs;
            } catch { }
            try {
                var pets = new List<object>();
                if (Get(cr, "Pets") is IEnumerable pe) foreach (var pt in pe) { if (pt != null) pets.Add(CreatureState(pt)); }
                if (pets.Count > 0) d["pets"] = pets;
            } catch { }
            try {
                var en = new List<object>();
                if (Get(state, "Enemies") is IEnumerable ee) foreach (var x in ee) { if (x != null) en.Add(CreatureState(x)); }
                d["enemies"] = en;
            } catch { }
            // 名前の推測が外れた時のために、戦闘中のプレイヤー情報そのものも軽く添えておく(後で確認用)
            try { var dump = Conv(pcs, 1); if (dump != null) d["pcs"] = dump; } catch { }
            AddExt("TurnStartState", d, round, "Player");
        } catch { }
    }

    // 戻り値: (JSON文字列, 件数)。件数は「後から減らない」判定に使う
    internal static string Diag = "";   // 診断用: 直近のLog()で何が起きたか(Recorderがファイルに書く)
    // 戦闘終了後は履歴が空になるので、取れていた分を覚えておく(件数が増える時だけ更新)
    static List<KeyValuePair<int, Dictionary<string, object>>> RealCache = new();
    internal static (string json, int count) Log()
    {
        try {
            var hist = Get(CombatManager.Instance, "History");
            var ent = Get(hist, "Entries");
            Diag = "hist=" + (hist == null ? "null" : hist.GetType().Name) + " entries=" + (ent == null ? "null" : ent.GetType().Name);
            var real = new List<KeyValuePair<int, Dictionary<string, object>>>(); int idx = 0, chars = 0;
            if (ent is IEnumerable entries) {
                foreach (var e in entries) {
                    int myIdx = idx++;
                    if (e == null) continue;
                    if (real.Count >= MaxEntries) break;
                    var d = new Dictionary<string, object> {
                        ["k"] = e.GetType().Name.Replace("Entry", ""),
                        ["r"] = Num(Get(e, "RoundNumber")),
                        ["s"] = Get(e, "CurrentSide")?.ToString(),
                        ["a"] = Conv(Get(e, "Actor"), 0)
                    };
                    foreach (var p in e.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)) {
                        if (!p.CanRead || p.GetIndexParameters().Length > 0 || BaseProps.Contains(p.Name)) continue;
                        object val; try { val = p.GetValue(e); } catch { continue; }
                        var cv = Conv(val, 1);
                        if (cv != null) d[p.Name] = cv;
                    }
                    // 形が想定と違う項目でも読めるように、ゲームが作る英語の説明文も短く添える
                    try { if (Get(e, "HumanReadableString") is string h) d["h"] = h.Length > 160 ? h.Substring(0, 160) : h; } catch { }
                    chars += 80; real.Add(new KeyValuePair<int, Dictionary<string, object>>(myIdx, d));
                    if (chars > MaxChars) break;
                }
            }
            if (real.Count >= RealCache.Count) RealCache = real; else real = RealCache;
            List<Dictionary<string, object>> ex2; lock (Ext) ex2 = new(Ext);
            var list = new List<object>(); int xi = 0;
            foreach (var kv in real) {
                while (xi < ex2.Count && ex2[xi].TryGetValue("pos", out var pv) && pv is int pi && pi <= kv.Key) list.Add(ex2[xi++]);
                list.Add(kv.Value);
            }
            while (xi < ex2.Count) list.Add(ex2[xi++]);
            Diag += " real=" + real.Count + " ext=" + ex2.Count;
            if (list.Count == 0) return (null, 0);
            return (JsonSerializer.Serialize(list), list.Count);
        } catch (Exception exc) { Diag += " EX=" + exc.GetType().Name + ":" + exc.Message; return (null, 0); }
    }

    // 今の層のマップ全体: 各ノードの座標・種類・つながり
    internal static string Map()
    {
        try {
            var state = RunManager.Instance.DebugOnlyGetState();
            var map = Get(state, "Map");
            if (map == null) return null;
            var all = map.GetType().GetMethod("GetAllMapPoints", All)?.Invoke(map, null) as IEnumerable;
            var pts = new List<object>(); var seen = new HashSet<int>();
            void Add(object pt)
            {
                if (pt == null) return;
                var coord = Get(pt, "coord", "Coord");
                int col = Num(Get(coord, "col")), row = Num(Get(coord, "row"));
                if (!seen.Add(col * 1000 + row)) return;
                var ch = new List<object>();
                if (Get(pt, "Children") is IEnumerable kids)
                    foreach (var k in kids) { var kc = Get(k, "coord", "Coord"); ch.Add(new[] { Num(Get(kc, "col")), Num(Get(kc, "row")) }); }
                pts.Add(new Dictionary<string, object> { ["c"] = col, ["r"] = row, ["t"] = Get(pt, "PointType")?.ToString(), ["ch"] = ch });
            }
            if (all != null) foreach (var pt in all) Add(pt);
            Add(Get(map, "StartingMapPoint")); Add(Get(map, "BossMapPoint")); Add(Get(map, "SecondBossMapPoint"));
            if (pts.Count == 0) return null;
            // この層のボス(マップ上部に出るボス)。どのボスかは層の開始時に決まっているのでここで読める
            string boss = null, boss2 = null;
            try {
                var acts = Get(state, "Acts") as IEnumerable; int idx = Num(Get(state, "CurrentActIndex")), i = 0;
                if (acts != null) foreach (var act in acts) {
                    if (i++ != idx) continue;
                    var b1 = Get(act, "BossEncounter"); if (b1 != null) boss = IdOf(b1);
                    var b2 = Get(act, "SecondBossEncounter"); if (b2 != null) boss2 = IdOf(b2);
                    break;
                }
            } catch { }
            return JsonSerializer.Serialize(new Dictionary<string, object> { ["act"] = Num(Get(state, "CurrentActIndex")), ["boss"] = boss, ["boss2"] = boss2, ["pts"] = pts });
        } catch { return null; }
    }
}
