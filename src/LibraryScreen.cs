using System;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace SpirePractice;

internal static class LibraryScreen
{
    static readonly Dictionary<string, string> charJp = new() { ["IRONCLAD"] = "アイアンクラッド", ["SILENT"] = "サイレント", ["DEFECT"] = "ディフェクト",
        ["REGENT"] = "リージェント", ["NECROBINDER"] = "ネクロバインダー", ["FOOL"] = "フール" };
    static readonly string[] CharOrder = { "IRONCLAD", "SILENT", "REGENT", "NECROBINDER", "DEFECT", "FOOL" };
    static string CharName(string c) => Loc.Ja ? (charJp.TryGetValue(c, out var jp) ? jp : c) : (string.IsNullOrEmpty(c) || c.Length < 2 ? c : char.ToUpper(c[0]) + c.Substring(1).ToLowerInvariant());
    // カードを□で囲んだ札風に。左端の細い帯はレアリティ色(コモンは灰)。空白だけで描くのでフォントの字形に依存しない
    // 札は3セル=「ランクの帯」「名前」「隙間」。帯は行の高さいっぱいに塗られ、名前とは詰めて(表の横隙間は0)並ぶ
    internal static string Chip(string label, string bar, string ench)
    {
        string e = "";
        if (!string.IsNullOrEmpty(ench)) {
            var pr = ench.Split('|'); string path = $"res://images/enchantments/{pr[0].ToLowerInvariant()}.png";
            e = Godot.ResourceLoader.Exists(path) ? $"\u00A0[img=20]{path}[/img]" + (pr.Length > 1 && pr[1] != "1" ? pr[1] : "") : "\u00A0" + pr[0];
        }
        return $"[cell bg={bar}]\u00A0\u00A0[/cell][cell expand=1 bg=#232a3a padding=6,3,8,3]{label.Replace("[", "[lb]").Replace(' ', '\u00A0')}{e}[/cell][cell]\u00A0\u00A0[/cell]";
    }
    // セルを cols 列の表にする(最後の行は空セルで埋める)
    static string Grid(IList<string> cells, int cols, int per = 1)
    {
        var sb = new System.Text.StringBuilder($"[table={cols}]");
        foreach (var c in cells) sb.Append(c);
        int perRow = cols / per;
        for (int k = cells.Count; k % perRow != 0; k++) for (int q = 0; q < per; q++) sb.Append("[cell][/cell]");
        return sb.Append("[/table]").ToString();
    }
    static string RelicCell(string entry, string label)
    {
        string path = $"res://images/relics/{(entry ?? "").ToLowerInvariant()}.png";
        string img = Godot.ResourceLoader.Exists(path) ? $"[img=26]{path}[/img]\u00A0" : "";
        return $"[cell expand=1 padding=0,2,8,2]{img}{label.Replace("[", "[lb]")}[/cell]";
    }
    // レアリティはゲーム側の CardModel.Rarity を名前で読む(取れなければ灰色のまま)
    static string RarityBar(object card)
    {
        try {
            var r = card.GetType().GetProperty("Rarity")?.GetValue(card)?.ToString() ?? "";
            if (r == "Uncommon") return "#4aa3ff";
            if (r == "Rare") return "#f2c14e";
            if (r == "Curse") return "#b07cff";
        } catch { }
        return "#8a93a6";
    }
    static object Mem(object o, string name)
    {
        if (o == null) return null;
        var f = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var t = o.GetType();
        return t.GetProperty(name, f)?.GetValue(o) ?? t.GetField(name, f)?.GetValue(o);
    }
    // 「???」は表示から外し、回数を持つレリックは (回数) を付ける
    static string RelicLabel(object relic, string title)
    {
        title = (title ?? "").Replace("???", "").Trim();
        try {
            var ints = Mem(Mem(relic, "Props"), "Ints") as System.Collections.IEnumerable;
            if (ints != null) foreach (var it in ints) {
                var n = Mem(it, "Name")?.ToString() ?? ""; var v = Mem(it, "Value")?.ToString() ?? "";
                if (v != "" && (n.Contains("Turn") || n.Contains("Count") || n.Contains("Charge") || n.Contains("Use"))) return title + " (" + v + ")";
            }
        } catch { }
        return title;
    }
    static readonly Dictionary<string, (string n, string g)> typeEn = new() { ["monster"] = ("Combat", "C"), ["elite"] = ("Elite", "E"), ["boss"] = ("Boss", "B"), ["rest"] = ("Rest", "R"), ["shop"] = ("Shop", "S"), ["treasure"] = ("Chest", "T"), ["unknown"] = ("?", "?"), ["ancient"] = ("Ancient", "A") };
    static string TName(string t) => Loc.Ja ? TypeInfo[t].ja : (typeEn.TryGetValue(t, out var e) ? e.n : t);
    static string TGlyph(string t) => Loc.Ja ? TypeInfo[t].g : (typeEn.TryGetValue(t, out var e) ? e.g : "?");
    static Button Button(string text, Action click)
    {
        var b = new Button { Text = text };
        b.Pressed += click;
        return b;
    }
    public static void Attach(NMainMenu menu)
    {
        var open = Button(Loc.L("リプレイビューア", "Replay Viewer"), () => Open(menu));
        open.AddThemeFontSizeOverride("font_size", 24);
        menu.AddChild(open);
        open.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        open.OffsetLeft = -360; open.OffsetRight = -32;
        open.OffsetTop = 24; open.OffsetBottom = 92;
        MovePatchNotes(menu, 84);
    }
    // 右上のパッチノート(紙のボタン)が、ビューア起動ボタンと重ならないよう、少し下げる
    static void MovePatchNotes(Node root, float dy)
    {
        try {
            var stack = new Stack<Node>(); stack.Push(root); int moved = 0;
            while (stack.Count > 0) {
                var n = stack.Pop();
                if (n is Control c && n.Name.ToString().Contains("patch", StringComparison.OrdinalIgnoreCase) && !c.HasMeta("spire_moved")) {
                    c.OffsetTop += dy; c.OffsetBottom += dy; c.SetMeta("spire_moved", true); moved++;
                    continue;
                }
                foreach (var ch in n.GetChildren()) stack.Push(ch);
            }
            if (moved == 0) GD.Print("SpireReplay: patch notes button not found");
        } catch (Exception e) { GD.PushWarning("MovePatchNotes: " + e.Message); }
    }
    // ---- 12/4: ビューアと同じ「HPグラフ + マップ + 階の詳細」をゲーム内に描く ----
    static readonly Dictionary<string, Texture2D> texCache = new();
    static Texture2D Tex(string res)
    {
        // 12/11: ゲームが使わなくなった画像を解放すると、覚えておいた画像が壊れる(ObjectDisposedException)。生きているか確かめてから使い、壊れていたら読み直す。
        if (texCache.TryGetValue(res, out var t) && (t == null || GodotObject.IsInstanceValid(t))) return t;
        t = null;
        try { if (ResourceLoader.Exists(res)) t = GD.Load<Texture2D>(res); } catch { t = null; }
        texCache[res] = t; return t;
    }
    static readonly string[] Ancients = { "neow", "darv", "orobas", "pael", "tanx", "tezcatara", "vakuu", "nonupeipe" };
    static Texture2D NodeTex(string type, string roomId)
    {
        string id = (roomId ?? "").ToLowerInvariant();
        if (type == "boss" && id.StartsWith("encounter.")) { var b = Tex($"res://images/ui/run_history/{id.Substring(10)}.png"); if (b != null) return b; }
        if (type == "ancient") { var a = Ancients.FirstOrDefault(n => id.Contains(n)); if (a != null) { var t = Tex($"res://images/packed/map/ancients/ancient_node_{a}.png"); if (t != null) return t; } }
        string icon = type switch { "monster" => "map_monster", "elite" => "map_elite", "rest" => "map_rest", "shop" => "map_shop", "treasure" => "map_chest", "unknown" => "map_unknown", _ => null };
        return icon == null ? null : Tex($"res://images/atlases/ui_atlas.sprites/map/icons/{icon}.tres");
    }
    // 12/4: 画面の見た目(ボタン・一覧・文字欄)をそろえる
    static Theme uiTheme;
    internal static Theme UiTheme()
    {
        if (uiTheme != null) return uiTheme;
        var th = new Theme();
        StyleBoxFlat Box(string bg, string border = null, int r = 6, int pad = 8) {
            var sb = new StyleBoxFlat { BgColor = new Color(bg), CornerRadiusTopLeft = r, CornerRadiusTopRight = r, CornerRadiusBottomLeft = r, CornerRadiusBottomRight = r,
                ContentMarginLeft = pad, ContentMarginRight = pad, ContentMarginTop = pad / 2 + 2, ContentMarginBottom = pad / 2 + 2 };
            if (border != null) { sb.BorderColor = new Color(border); sb.BorderWidthLeft = sb.BorderWidthRight = sb.BorderWidthTop = sb.BorderWidthBottom = 1; }
            return sb;
        }
        th.SetStylebox("normal", "Button", Box("#2a3342", "#46536b", 6, 14));
        th.SetStylebox("hover", "Button", Box("#34415a", "#5b8def", 6, 14));
        th.SetStylebox("pressed", "Button", Box("#1f2836", "#5b8def", 6, 14));
        th.SetStylebox("disabled", "Button", Box("#1c212b", "#2c3342", 6, 14));
        th.SetStylebox("focus", "Button", new StyleBoxEmpty());
        th.SetColor("font_color", "Button", new Color("#e6ebf5")); th.SetColor("font_hover_color", "Button", Colors.White); th.SetColor("font_disabled_color", "Button", new Color("#6c7587"));
        th.SetStylebox("panel", "ItemList", Box("#181c23", "#2c3342", 6, 6));
        th.SetStylebox("selected", "ItemList", Box("#34508a", null, 4, 6)); th.SetStylebox("selected_focus", "ItemList", Box("#34508a", "#5b8def", 4, 6));
        th.SetStylebox("normal", "RichTextLabel", Box("#181c23", "#2c3342", 6, 10));
        th.SetStylebox("panel", "TabContainer", Box("#181c23", "#2c3342", 6, 6));
        th.SetStylebox("panel", "Window", Box("#10131a", "#2c3342", 8, 8));
        uiTheme = th; return th;
    }

    sealed class MapPt { public int C, R; public string T; public List<(int c, int r)> Ch = new(); }
    sealed class ActMap { public string Boss; public List<MapPt> Pts = new(); }
    sealed class Floor
    {
        public int N, Act, Idx, Hp = -1, MaxHp, Dmg, Col = -1, Row = -1; public string Type = "unknown", Name = "", File, RoomId, Character, Detail = ""; public bool Pending;
    }
    sealed class RunData
    {
        public List<Floor> Floors = new(); public Dictionary<int, ActMap> Maps = new(); public int Acts = 1; public List<string> ActIds = new(); public string Character = "";
    }
    static readonly Dictionary<string, RunData> runCache = new();
    static string NormType(string t)
    {
        var k = new string((t ?? "").ToLowerInvariant().Where(char.IsLetter).ToArray());
        return k switch { "monster" => "monster", "elite" => "elite", "boss" => "boss", "restsite" => "rest", "shop" => "shop",
            "treasure" => "treasure", "unknown" => "unknown", "ancient" => "ancient", _ => "unknown" };
    }
    static readonly Dictionary<string, (string ja, string g, Color c)> TypeInfo = new() {
        ["monster"] = ("戦闘", "戦", new Color("#9aa0aa")), ["elite"] = ("エリート", "E", new Color("#e5626b")), ["boss"] = ("ボス", "ボ", new Color("#c050d0")),
        ["rest"] = ("休憩", "休", new Color("#3cb371")), ["shop"] = ("店", "店", new Color("#e0a030")), ["treasure"] = ("宝箱", "宝", new Color("#e8c050")),
        ["unknown"] = ("?", "?", new Color("#5b8def")), ["ancient"] = ("古き者", "古", new Color("#d9b84a")) };
    static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static int Int(JsonElement e, string name, int def = 0) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : def;

    static RunData BuildRun(List<Rec> recs, Dictionary<string, byte[]> bytes)
    {
        var rd = new RunData();
        var docs = new List<JsonDocument>();
        try {
            int bestHc = -1; JsonElement bestStart = default; string bestEnc = null;
            var coords = new Dictionary<int, List<(int c, int r)>>();
            var fileOf = new Dictionary<int, string>();
            foreach (var rec in recs.OrderBy(x => x.Time)) {
                JsonDocument doc;
                try { doc = JsonDocument.Parse(bytes[rec.Path]); } catch { continue; }
                docs.Add(doc);
                var root = doc.RootElement; if (!root.TryGetProperty("start", out var st)) continue;
                int hc = 0;
                if (st.TryGetProperty("map_point_history", out var mph) && mph.ValueKind == JsonValueKind.Array) foreach (var act in mph.EnumerateArray()) hc += act.GetArrayLength();
                fileOf[hc + 1] = rec.Path;
                int ai = Int(st, "current_act_index");
                var cs = new List<(int c, int r)>();
                if (st.TryGetProperty("visited_map_coords", out var vc) && vc.ValueKind == JsonValueKind.Array) foreach (var c in vc.EnumerateArray()) cs.Add((Int(c, "col"), Int(c, "row")));
                if (!coords.TryGetValue(ai, out var old) || old.Count < cs.Count) coords[ai] = cs;
                if (root.TryGetProperty("map", out var m) && m.ValueKind == JsonValueKind.Object && m.TryGetProperty("pts", out var pts) && pts.ValueKind == JsonValueKind.Array && pts.GetArrayLength() > 0) {
                    var am = new ActMap { Boss = Str(m, "boss") };
                    foreach (var p in pts.EnumerateArray()) {
                        var mp = new MapPt { C = Int(p, "c"), R = Int(p, "r"), T = Str(p, "t") };
                        if (p.TryGetProperty("ch", out var chs) && chs.ValueKind == JsonValueKind.Array) foreach (var ch in chs.EnumerateArray()) mp.Ch.Add((ch[0].GetInt32(), ch[1].GetInt32()));
                        am.Pts.Add(mp);
                    }
                    rd.Maps[Int(m, "act")] = am;
                }
                if (hc >= bestHc) {
                    bestHc = hc; bestStart = st; bestEnc = Str(root, "encounter");
                    if (st.TryGetProperty("pre_finished_room", out var room) && room.ValueKind == JsonValueKind.Object) bestEnc = Str(room, "encounter_id") ?? bestEnc;
                }
            }
            if (bestHc < 0) return rd;
            string Enc(string id)
            {
                if (id == null) return "";
                string entry = id.Contains('.') ? id.Substring(id.IndexOf('.') + 1) : id;
                try { return ModelDb.GetById<EncounterModel>(new ModelId("ENCOUNTER", entry)).Title.GetFormattedText(); } catch { return entry; }
            }
            int n = 0;
            if (bestStart.TryGetProperty("map_point_history", out var hist) && hist.ValueKind == JsonValueKind.Array) {
                int ai2 = 0;
                foreach (var act in hist.EnumerateArray()) {
                    int idx = 0;
                    foreach (var e in act.EnumerateArray()) {
                        var f = new Floor { N = ++n, Act = ai2, Idx = idx, Type = NormType(Str(e, "map_point_type")) };
                        if (coords.TryGetValue(ai2, out var cl) && idx < cl.Count) { f.Col = cl[idx].c; f.Row = cl[idx].r; }
                        if (e.TryGetProperty("player_stats", out var ps) && ps.ValueKind == JsonValueKind.Array && ps.GetArrayLength() > 0) {
                            f.Hp = Int(ps[0], "current_hp", -1); f.MaxHp = Int(ps[0], "max_hp"); f.Dmg = Int(ps[0], "damage_taken");
                        }
                        if (e.TryGetProperty("rooms", out var rooms) && rooms.ValueKind == JsonValueKind.Array && rooms.GetArrayLength() > 0) {
                            string mid = Str(rooms[0], "model_id");
                            f.RoomId = mid;
                            if (mid != null && mid.StartsWith("ENCOUNTER.")) f.Name = Enc(mid);
                            else if (mid != null && mid.StartsWith("EVENT.")) f.Name = FloorDetail.EventName(mid);
                        }
                        if (f.Name == "") f.Name = TName(f.Type);
                        try { f.Detail = FloorDetail.Build(e); } catch { }
                        fileOf.TryGetValue(n, out f.File);
                        rd.Floors.Add(f); idx++;
                    }
                    ai2++;
                }
            }
            // 最後の記録の戦闘(結果はまだ履歴に無い)
            int cur = Int(bestStart, "current_act_index");
            int inAct = rd.Floors.Count(x => x.Act == cur);
            var pf = new Floor { N = n + 1, Act = cur, Idx = inAct, Pending = true, Type = bestEnc != null && bestEnc.EndsWith("_BOSS") ? "boss" : bestEnc != null && bestEnc.EndsWith("_ELITE") ? "elite" : "monster", Name = Enc(bestEnc) };
            if (pf.Name == "") pf.Name = Loc.L("戦闘", "Combat");
            if (bestEnc != null) pf.RoomId = bestEnc.Contains('.') ? bestEnc : "ENCOUNTER." + bestEnc;
            if (coords.TryGetValue(cur, out var cc) && inAct < cc.Count) { pf.Col = cc[inAct].c; pf.Row = cc[inAct].r; }
            fileOf.TryGetValue(pf.N, out pf.File);
            rd.Floors.Add(pf);
            rd.Acts = Math.Max(cur + 1, rd.Floors.Max(x => x.Act) + 1);
            if (bestStart.TryGetProperty("acts", out var acts) && acts.ValueKind == JsonValueKind.Array) foreach (var ac in acts.EnumerateArray()) rd.ActIds.Add(Str(ac, "id") ?? "");
            if (bestStart.TryGetProperty("players", out var pls) && pls.ValueKind == JsonValueKind.Array && pls.GetArrayLength() > 0) rd.Character = (Str(pls[0], "character_id") ?? "").Replace("CHARACTER.", "");
        } finally { foreach (var d in docs) d.Dispose(); }
        return rd;
    }

    // ①ランを選ぶ → ②HPグラフ/マップから階を選ぶ → ③ターンと始め方を選ぶ(ビューアと同じ流れ)
    // ReviewSpire(Sts2CoachReview)の、ふり返りの画面を開く入口。入っていなければ null
    static Action Review()
    {
        try {
            var m = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Sts2CoachReview")?.GetType("CoachTest.Viewer")?.GetMethod("Reopen", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            return m == null ? null : () => { try { m.Invoke(null, null); } catch (Exception e) { GD.PushWarning("review: " + e.Message); } };
        } catch { return null; }
    }
    static void Open(Node menu)
    {
        var window = new Window { Title = Loc.L("リプレイビューア", "Replay Viewer"), Size = (Vector2I)menu.GetViewport().GetVisibleRect().Size, Borderless = true, Exclusive = false, Transient = true, Theme = UiTheme() };
        menu.AddChild(window);
        window.CloseRequested += window.QueueFree;
        window.WindowInput += e => { if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) window.QueueFree(); };
        var back = new ColorRect { Color = new Color("#10131a") };
        window.AddChild(back);
        back.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var box = new VBoxContainer();
        window.AddChild(box);
        box.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        box.OffsetLeft = 16; box.OffsetRight = -16; box.OffsetTop = 14; box.OffsetBottom = -14;
        // 上: 題名と「閉じる」(ReviewSpire のふり返りと同じ、右上)
        var top = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) }; box.AddChild(top);
        var head = new Label { Text = Loc.L("リプレイビューア", "Replay Viewer"), VerticalAlignment = VerticalAlignment.Center, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        head.AddThemeFontSizeOverride("font_size", 20); top.AddChild(head);
        if (Review() is { } review) top.AddChild(Button(Loc.L("レビュービューア", "Run Review"), () => { window.QueueFree(); review(); }));      // ReviewSpire も入っている時だけ
        top.AddChild(Button(Loc.L("×　閉じる", "×  Close"), window.QueueFree));
        var cols = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill }; box.AddChild(cols);
        var runs = new ItemList { CustomMinimumSize = new Vector2(300, 0), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        runs.TooltipText = Loc.L("右クリックで、このランの記録を削除できます", "Right-click to delete this run's recordings");
        string charFilter = null;   // キャラクターで絞り込み(null=すべて)
        var filterRow = new HFlowContainer();
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(300, 0), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        var reading = new Label { Visible = false };      // 記録を裏で読んでいる間だけ出す
        reading.AddThemeColorOverride("font_color", new Color("#8a93a6"));
        left.AddChild(filterRow); left.AddChild(reading); left.AddChild(runs);
        cols.AddChild(left); cols.AddChild(right);
        var chart = new Control { CustomMinimumSize = new Vector2(0, 170), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipContents = true, MouseFilter = Control.MouseFilterEnum.Stop };
        var tabs = new HBoxContainer();
        var lower = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        var mapView = new Control { CustomMinimumSize = new Vector2(520, 0), SizeFlagsVertical = Control.SizeFlags.ExpandFill, ClipContents = true, MouseFilter = Control.MouseFilterEnum.Stop };
        var info = new RichTextLabel { Name = Loc.L("開始時の状態", "Start state"), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        var logTab = new HBoxContainer { Name = Loc.L("戦闘ログ", "Combat log") };
        var turnList = new ItemList { CustomMinimumSize = new Vector2(300, 0), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        var logBox = new RichTextLabel { BbcodeEnabled = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        logTab.AddChild(turnList); logTab.AddChild(logBox);
        var logTurns = new List<LogView.Turn>();
        var detail = new TabContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        detail.AddChild(info); detail.AddChild(logTab);
        lower.AddChild(mapView); lower.AddChild(detail);
        right.AddChild(chart); right.AddChild(tabs); right.AddChild(lower);
        var row = new HBoxContainer(); box.AddChild(row);

        var groups = new List<List<Rec>>();
        RunData run = null; Floor sel = null; int actTab = 0; string selected = null;
        void Dialog(bool save, Action<string> use)
        {
            var fd = new FileDialog { FileMode = save ? FileDialog.FileModeEnum.SaveFile : FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem, Title = save ? Loc.L("戦闘をエクスポート", "Export combat") : Loc.L("戦闘をインポート", "Import combat"),
                Filters = new[] { "*.stspuzzle ; STS2 combat replay" }, UseNativeDialog = true };
            window.AddChild(fd);
            if (save) fd.CurrentFile = "battle" + Library.Extension;
            fd.FileSelected += p => { try { use(p); } catch (Exception e) { info.Text = e.Message; } finally { fd.QueueFree(); } };
            fd.Canceled += fd.QueueFree;
            fd.PopupCenteredRatio(0.8f);
        }
        var turnBox = new SpinBox { MinValue = 1, MaxValue = 99, Value = 1, CustomMinimumSize = new Vector2(96, 0) };
        var fixedOrder = Button(Loc.L("同じ並びで練習", "Practice (same order)"), () => { try { Practice.Launch(selected, false, (int)turnBox.Value); } catch (Exception e) { info.Text = e.Message; } });
        var randomOrder = Button(Loc.L("シャッフルして1ターン目から", "Practice (shuffled, from turn 1)"), () => { try { Practice.Launch(selected, true, 1); } catch (Exception e) { info.Text = e.Message; } });
        var export = Button(Loc.L("エクスポート", "Export"), () => Dialog(true, p => {
            if (!p.EndsWith(Library.Extension, StringComparison.OrdinalIgnoreCase)) p += Library.Extension;
            if (!Path.GetFullPath(selected).Equals(Path.GetFullPath(p), StringComparison.OrdinalIgnoreCase)) File.Copy(selected, p, true);
        }));
        void SelectFile(Floor f)
        {
            fixedOrder.Disabled = randomOrder.Disabled = export.Disabled = true; selected = null; logBox.Text = ""; turnList.Clear(); logTurns.Clear();
            if (f == null) { info.Text = Loc.L("左でランを選び、HPグラフかマップの階をクリックしてください。記録がまだ無い時は共有ファイルをインポートできます。", "Pick a run on the left, then click a floor on the HP chart or map. With no recordings yet, you can import a shared file."); return; }
            var head = (Loc.Ja ? $"[b]{f.N}階　{f.Act + 1}層　{TName(f.Type)}　{f.Name}[/b]　" : $"[b]Floor {f.N}  Act {f.Act + 1}  {TName(f.Type)}  {f.Name}[/b]  ") + (f.Hp >= 0 ? (Loc.Ja ? $"HP {f.Hp}/{f.MaxHp}（被ダメ {f.Dmg}）" : $"HP {f.Hp}/{f.MaxHp} (damage taken {f.Dmg})") : "");
            var happened = string.IsNullOrEmpty(f.Detail) ? "" : "\n\n" + f.Detail;
            if (f.File == null) { info.Text = head + happened + "\n\n[color=#8a93a6]" + Loc.L("この階には戦闘の記録がありません。練習できるのは、記録された戦闘の開始時点です。", "No combat was recorded on this floor. You can only practice from the start of a recorded combat.") + "[/color]"; return; }
            try {
                var replay = Library.Read(f.File); var rs = replay.serializableRun; var player = rs.Players.Single();
                selected = f.File;
                var deck = player.Deck.Select(c => {
                    var m = ModelDb.GetById<CardModel>(c.Id);
                    string lab = m.Title + (c.CurrentUpgradeLevel > 0 ? (c.CurrentUpgradeLevel > 1 ? "+" + c.CurrentUpgradeLevel : "+") : "");
                    string en = c.Enchantment == null ? "" : c.Enchantment.Id.Entry + "|" + c.Enchantment.Amount;
                    return (lab: lab, en: en, bar: RarityBar(m));
                }).GroupBy(t => t.lab + "~" + t.en).Select(g => Chip(g.Count() > 1 ? g.First().lab + " ×" + g.Count() : g.First().lab, g.First().bar, g.First().en)).ToList();
                var relics = player.Relics.Select(r => RelicCell(r.Id.Entry, RelicLabel(r, ModelDb.GetById<RelicModel>(r.Id).Title.GetFormattedText())).ToString()).ToList();
                var potions = player.Potions.Select(p => ModelDb.GetById<PotionModel>(p.Id).Title.GetFormattedText());
                info.Text = (Loc.Ja ? $"[b]{f.N}階　{f.Act + 1}層　{TName(f.Type)}　{f.Name}[/b]　A{rs.Ascension}\n" : $"[b]Floor {f.N}  Act {f.Act + 1}  {TName(f.Type)}  {f.Name}[/b]  A{rs.Ascension}\n") +
                    (Loc.Ja ? $"この戦闘の開始時: HP {player.CurrentHp}/{player.MaxHp}\n\n" : $"At combat start: HP {player.CurrentHp}/{player.MaxHp}\n\n") +
                    (Loc.Ja ? $"デッキ（{player.Deck.Count}枚）\n{Grid(deck, 15, 3)}\n\nレリック\n{Grid(relics, 4)}" : $"Deck ({player.Deck.Count} cards)\n{Grid(deck, 15, 3)}\n\nRelics\n{Grid(relics, 4)}") +
                    (Loc.Ja ? $"\n\nポーション\n{(player.Potions.Count == 0 ? "なし" : string.Join("、", potions))}" : $"\n\nPotions\n{(player.Potions.Count == 0 ? "None" : string.Join(", ", potions))}");
                if (happened != "") { int nl = info.Text.IndexOf('\n'); info.Text = (nl < 0 ? info.Text : info.Text.Substring(0, nl)) + happened + "\n" + (nl < 0 ? "" : info.Text.Substring(nl)); }
                fixedOrder.Disabled = randomOrder.Disabled = export.Disabled = false;
                logTurns = LogView.Build(f.File, run?.Character);
                foreach (var tn in logTurns) turnList.AddItem(tn.Summary == "" ? tn.Title : $"{tn.Title}　{tn.Summary}");
                if (logTurns.Count > 0) { turnList.Select(0); logBox.Text = logTurns[0].Body; }
            } catch (Exception e) { info.Text = e.Message; }
        }
        void Pick(Floor f) { sel = f; if (f != null) { actTab = f.Act; RebuildTabs(); } SelectFile(f); chart.QueueRedraw(); mapView.QueueRedraw(); }
        void RebuildTabs()
        {
            foreach (var c in tabs.GetChildren()) c.QueueFree();
            if (run == null) return;
            for (int a = 0; a < run.Acts; a++) {
                int act = a;
                var b = Button(Loc.Ja ? $"層{a + 1}" : $"Act {a + 1}", () => { actTab = act; RebuildTabs(); mapView.QueueRedraw(); });
                b.Disabled = a == actTab; tabs.AddChild(b);
            }
        }
        // 記録がまだ読み終わっていない間、進み具合を出す。読めた分は途中でも一覧に出し、終わったら全部で並べ直す(選んでいる階はそのまま)
        bool watching = false;
        async void Watch()
        {
            if (watching || !Catalog.Busy) return;
            watching = true; var tree = window.GetTree(); int shown = 0;
            while (Catalog.Busy) {
                var (n, all) = Catalog.Progress; reading.Visible = all > 3; reading.Text = Loc.L($"記録を読んでいます… {n}/{all}", $"Reading recordings… {n}/{all}");
                if (shown == 0 && groups.Count == 0 && n >= Math.Min(200, all)) { shown = n; Refresh(null); }
                await tree.ToSignal(tree.CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
                if (!GodotObject.IsInstanceValid(window) || window.IsQueuedForDeletion()) return;
            }
            watching = false; if (!reading.Visible) return;
            reading.Visible = false;
            Refresh(sel?.File);
        }
        // 選んだランの記録(数十個)も、読むのは裏で。at = 開いておきたい階の記録
        int asked = 0;
        async void ShowRun(int g, string at = null)
        {
            run = null; sel = null; SelectFile(null); int my = ++asked;
            if (g < 0 || g >= groups.Count) { chart.QueueRedraw(); mapView.QueueRedraw(); return; }
            var recs = groups[g]; string key = string.Join("|", recs.Select(r => r.Path).OrderBy(x => x));
            if (!runCache.TryGetValue(key, out var got)) {
                info.Text = Loc.L("読み込んでいます…", "Loading…"); RebuildTabs(); chart.QueueRedraw(); mapView.QueueRedraw();
                var bytes = await System.Threading.Tasks.Task.Run(() => recs.ToDictionary(r => r.Path, r => { try { return File.ReadAllBytes(r.Path); } catch { return null; } }));
                if (my != asked || !GodotObject.IsInstanceValid(window) || window.IsQueuedForDeletion()) return;     // その間に、別のランを選んだ・閉じた
                got = BuildRun(recs, bytes); runCache[key] = got;
            }
            run = got;
            actTab = run.Floors.Count > 0 ? run.Floors.Last().Act : 0;
            RebuildTabs();
            Pick(run.Floors.FirstOrDefault(f => at != null && f.File == at) ?? run.Floors.LastOrDefault(f => f.File != null) ?? run.Floors.LastOrDefault());
        }
        void Refresh(string prefer)
        {
            Directory.CreateDirectory(Library.Folder); runs.Clear(); groups.Clear();
            var every = Catalog.List(Library.Folder, Path.Combine(Library.Folder, "..", "index.json"));
            RebuildFilter(every.Select(r => r.Char).Where(c => c != "?").Distinct().OrderBy(c => { int k = Array.IndexOf(CharOrder, c); return k < 0 ? 99 : k; }).ThenBy(c => c).ToList());
            var all = charFilter == null ? every : every.Where(r => r.Char == charFilter).ToList();
            // 同じラン = 開始時刻とキャラクターが同じ記録。新しいランが上
            foreach (var grp in all.GroupBy(r => r.RunStart + "|" + r.Char).OrderByDescending(x => x.Max(r => r.Time))) groups.Add(grp.ToList());
            int pick = 0;
            for (int i = 0; i < groups.Count; i++) {
                var gl = groups[i]; var last = gl.OrderBy(r => r.Act).ThenBy(r => r.Floor).Last();
                runs.AddItem($"{gl.Max(r => r.Time):MM/dd HH:mm}　{CharName(gl[0].Char)}\n{gl.Count}" + Loc.L("戦　〜", " fights - to ") + $"{last.FloorText}" + (gl[0].Asc > 0 ? $"  A{gl[0].Asc}" : ""));
                if (prefer != null && gl.Any(r => r.Path == prefer)) pick = i;
            }
            if (groups.Count > 0) { runs.Select(pick); ShowRun(pick, prefer); } else ShowRun(-1);
            Watch();
        }
        runs.ItemSelected += i => ShowRun((int)i);
        // キャラクターのアイコンで絞り込む(アイコンはゲーム本体のもの。無ければ名前)
        void RebuildFilter(List<string> chars)
        {
            foreach (var c in filterRow.GetChildren()) c.QueueFree();
            var all0 = Button(Loc.L("すべて", "All"), () => { charFilter = null; Refresh(null); });
            all0.Disabled = charFilter == null; all0.CustomMinimumSize = new Vector2(56, 44); filterRow.AddChild(all0);
            foreach (var ch in chars) {
                string id = ch;
                var tex = Tex($"res://images/ui/top_panel/character_icon_{id.ToLowerInvariant()}.png");
                var b = Button(tex == null ? CharName(id) : "", () => { charFilter = id; Refresh(null); });
                if (tex != null) { try { b.Icon = tex; b.ExpandIcon = true; b.CustomMinimumSize = new Vector2(48, 44); } catch { b.Text = CharName(id); } }
                b.TooltipText = CharName(id); b.Disabled = charFilter == id; filterRow.AddChild(b);
            }
        }
        // 右クリックで、そのランの記録を消す(ゲームのセーブには触れない。このMODの記録ファイルだけ)
        runs.ItemClicked += (index, pos, btn) => {
            if (btn != (long)MouseButton.Right || index < 0 || index >= groups.Count) return;
            runs.Select((int)index); ShowRun((int)index);
            var victims = groups[(int)index].ToList();
            var dlg = new ConfirmationDialog { Title = Loc.L("記録の削除", "Delete recordings"), Theme = UiTheme(), Exclusive = false,
                DialogText = Loc.Ja ? $"このランの記録 {victims.Count} 件を削除します。元に戻せません。\n(ゲームのセーブデータは消えません)" : $"Delete {victims.Count} recordings of this run? This cannot be undone.\n(Your game saves are not affected.)",
                OkButtonText = Loc.L("削除", "Delete"), CancelButtonText = Loc.L("キャンセル", "Cancel") };
            window.AddChild(dlg);
            dlg.Confirmed += () => {
                string root = Path.GetFullPath(Library.Folder);
                foreach (var r in victims) {
                    try {
                        var full = Path.GetFullPath(r.Path);
                        if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full.EndsWith(Library.Extension, StringComparison.Ordinal)) File.Delete(full);
                        Catalog.Remove(r.Path);
                    } catch (Exception e) { GD.PushWarning("delete: " + e.Message); }
                }
                runCache.Clear(); dlg.QueueFree(); Refresh(null);
            };
            dlg.Canceled += dlg.QueueFree;
            dlg.PopupCentered();
        };

        // ---- HPグラフ ----
        List<Floor> Played() => run == null ? new List<Floor>() : run.Floors.Where(f => !f.Pending && f.Hp >= 0).ToList();
        (float L, float T, float W, float H) ChartBox() => (36f, 10f, Math.Max(10f, chart.Size.X - 46f), Math.Max(10f, chart.Size.Y - 34f));
        Vector2 ChartPt(int i, int count, Floor f, int maxHp)
        {
            var b = ChartBox();
            return new Vector2(b.L + (count < 2 ? 0 : i * b.W / (count - 1)), b.T + b.H - (f.Hp / (float)Math.Max(1, maxHp)) * b.H);
        }
        chart.Draw += () => {
            var its = Played(); var font = chart.GetThemeDefaultFont(); int fs = 13;
            chart.DrawRect(new Rect2(Vector2.Zero, chart.Size), new Color("#14161b"));
            if (its.Count == 0) { chart.DrawString(font, new Vector2(12, 24), Loc.L("記録がありません", "No recordings"), HorizontalAlignment.Left, -1, fs, new Color("#8a93a6")); return; }
            var b = ChartBox(); int maxHp = Math.Max(1, its.Max(f => f.MaxHp));
            for (int v = 0; v <= maxHp; v += 25) {
                float y = b.T + b.H - v / (float)maxHp * b.H;
                chart.DrawLine(new Vector2(b.L, y), new Vector2(b.L + b.W, y), new Color("#2a2e38"), 1);
                chart.DrawString(font, new Vector2(2, y + 4), v.ToString(), HorizontalAlignment.Left, -1, fs, new Color("#8a93a6"));
            }
            int prevAct = -1;
            for (int i = 0; i < its.Count; i++) {
                var f = its[i]; var pt = ChartPt(i, its.Count, f, maxHp);
                if (f.Act != prevAct) {
                    prevAct = f.Act;
                    chart.DrawLine(new Vector2(pt.X - 6, b.T), new Vector2(pt.X - 6, b.T + b.H), new Color("#3a4050"), 1);
                    chart.DrawString(font, new Vector2(pt.X - 3, chart.Size.Y - 8), (Loc.Ja ? $"層{f.Act + 1}" : $"A{f.Act + 1}"), HorizontalAlignment.Left, -1, fs, new Color("#8a93a6"));
                }
                float dh = f.Dmg / (float)maxHp * b.H;
                chart.DrawRect(new Rect2(pt.X - 3, b.T + b.H - dh, 6, dh), new Color(0.9f, 0.38f, 0.42f, 0.35f));
            }
            var hp = its.Select((f, i) => ChartPt(i, its.Count, f, maxHp)).ToArray();
            var mx = its.Select((f, i) => new Vector2(hp[i].X, b.T + b.H - f.MaxHp / (float)maxHp * b.H)).ToArray();
            if (its.Count > 1) { chart.DrawPolyline(mx, new Color("#5c6475"), 1); chart.DrawPolyline(hp, new Color("#e5626b"), 2); }
            for (int i = 0; i < its.Count; i++) {
                chart.DrawCircle(hp[i], its[i] == sel ? 7 : 4.5f, its[i] == sel ? Colors.White : new Color("#14161b"));
                chart.DrawCircle(hp[i], its[i] == sel ? 5 : 3.5f, TypeInfo[its[i].Type].c);
            }
        };
        chart.GuiInput += ev => {
            if (ev is not InputEventMouseButton mb || !mb.Pressed || mb.ButtonIndex != MouseButton.Left) return;
            var its = Played(); if (its.Count == 0) return; int maxHp = Math.Max(1, its.Max(f => f.MaxHp));
            Floor best = null; float bd = 14;
            for (int i = 0; i < its.Count; i++) { float d = Math.Abs(ChartPt(i, its.Count, its[i], maxHp).X - mb.Position.X); if (d < bd) { bd = d; best = its[i]; } }
            if (best != null) Pick(best);
        };
        chart.Resized += chart.QueueRedraw;

        // ---- マップ(通った道)。うすい印は通らなかった道 ----
        const float cw = 46, rh = 30;
        (float s, float ox, float oy, int rows) MapScale()
        {
            int rows = 1;
            if (run != null) {
                if (run.Maps.TryGetValue(actTab, out var am) && am.Pts.Count > 0) rows = Math.Max(rows, am.Pts.Max(p => p.R) + 1);
                var fl = run.Floors.Where(f => f.Act == actTab && f.Row >= 0).ToList(); if (fl.Count > 0) rows = Math.Max(rows, fl.Max(f => f.Row) + 1);
            }
            float W = 6 * cw + 116, H = rows * rh + 58;
            float s = Math.Min(mapView.Size.X / W, mapView.Size.Y / H); if (s <= 0) s = 1;
            return (s, (mapView.Size.X - W * s) / 2, (mapView.Size.Y - H * s) / 2, rows);
        }
        Vector2 MapPos(int col, int row, (float s, float ox, float oy, int rows) m)
        {
            float H = m.rows * rh + 58;
            return new Vector2(m.ox + (58 + col * cw) * m.s, m.oy + (H - 42 - row * rh) * m.s);
        }
        mapView.Draw += () => {
            var font = mapView.GetThemeDefaultFont(); int fs = 12;
            mapView.DrawRect(new Rect2(Vector2.Zero, mapView.Size), new Color("#1d2229"));
            if (run == null) return;
            var m = MapScale();
            string theme = actTab < run.ActIds.Count ? run.ActIds[actTab].ToLowerInvariant().Replace("act.", "") : "";
            Texture2D bgTop = Tex($"res://images/packed/map/map_bgs/{theme}/map_top_{theme}.png"), bgMid = Tex($"res://images/packed/map/map_bgs/{theme}/map_middle_{theme}.png"), bgBot = Tex($"res://images/packed/map/map_bgs/{theme}/map_bottom_{theme}.png");
            bool paper = bgTop != null && bgMid != null && bgBot != null;
            if (paper) {   // 原作の紙のマップ(上・中・下を縦に並べる)
                float W0 = 6 * cw + 116, H0 = m.rows * rh + 58, bh = H0 / 3 * m.s;
                var texs = new[] { bgTop, bgMid, bgBot };
                for (int i = 0; i < 3; i++) mapView.DrawTextureRect(texs[i], new Rect2(m.ox - 14 * m.s, m.oy + i * bh, (W0 + 28) * m.s, bh + 1), false);
            }
            var fl = run.Floors.Where(f => f.Act == actTab && f.Row >= 0).OrderBy(f => f.Idx).ToList();
            var visited = fl.GroupBy(f => f.Col + "," + f.Row).ToDictionary(x => x.Key, x => x.First());
            run.Maps.TryGetValue(actTab, out var am);
            if (am != null) foreach (var p in am.Pts) foreach (var ch in p.Ch)
                mapView.DrawLine(MapPos(p.C, p.R, m), MapPos(ch.c, ch.r, m), paper ? new Color(0.42f, 0.33f, 0.2f, 0.55f) : new Color("#2f3541"), 2);
            for (int i = 1; i < fl.Count; i++)
                mapView.DrawLine(MapPos(fl[i - 1].Col, fl[i - 1].Row, m), MapPos(fl[i].Col, fl[i].Row, m), paper ? (fl[i].Pending ? new Color("#8a6a4a") : new Color("#7a2e22")) : (fl[i].Pending ? new Color("#7d869a") : new Color("#aab3c6")), 3.5f * m.s);
            for (int r = 0; r < m.rows; r += 5) mapView.DrawString(font, new Vector2(m.ox + 8, MapPos(0, r, m).Y + 4), r.ToString(), HorizontalAlignment.Left, -1, fs, new Color("#8a93a6"));
            void Dot(Vector2 pos, string type, float radius, float alpha, bool ring, bool dashed, string roomId = null)
            {
                var tex = NodeTex(type, roomId);
                if (tex != null) {
                    float sz = radius * 2.3f;
                    if (ring) mapView.DrawCircle(pos, radius + 5 * m.s, new Color("#fff3cf"));
                    mapView.DrawTextureRect(tex, new Rect2(pos - new Vector2(sz / 2, sz / 2), new Vector2(sz, sz)), false, new Color(1, 1, 1, dashed ? 0.55f : alpha));
                    return;
                }
                var info2 = TypeInfo[type]; var col = info2.c; col.A = alpha;
                if (ring) mapView.DrawCircle(pos, radius + 4 * m.s, Colors.White);
                mapView.DrawCircle(pos, radius, dashed ? new Color(col.R, col.G, col.B, 0.5f) : col);
                mapView.DrawString(font, pos + new Vector2(-radius, radius * 0.35f), TGlyph(type), HorizontalAlignment.Center, radius * 2, (int)(radius * 1.1f), new Color("#111111"));
            }
            if (am != null) foreach (var p in am.Pts) {
                if (visited.ContainsKey(p.C + "," + p.R)) continue;
                Dot(MapPos(p.C, p.R, m), NormType(p.T), 9 * m.s, paper ? 0.8f : 0.35f, false, false, NormType(p.T) == "boss" ? am.Boss : null);
            }
            foreach (var f in fl) Dot(MapPos(f.Col, f.Row, m), f.Type, (f.Type == "boss" ? 15 : 12) * m.s, 1f, f == sel, f.Pending, f.RoomId);
        };
        mapView.GuiInput += ev => {
            if (ev is not InputEventMouseButton mb || !mb.Pressed || mb.ButtonIndex != MouseButton.Left || run == null) return;
            var m = MapScale(); Floor best = null; float bd = 18 * m.s;
            foreach (var f in run.Floors.Where(f => f.Act == actTab && f.Row >= 0)) { float d = MapPos(f.Col, f.Row, m).DistanceTo(mb.Position); if (d < bd) { bd = d; best = f; } }
            if (best != null) Pick(best);
        };
        mapView.Resized += mapView.QueueRedraw;

        row.AddChild(new Label { Text = Loc.L("ターン", "Turn") }); row.AddChild(turnBox); row.AddChild(new Label { Text = Loc.L("から", "onward") }); row.AddChild(fixedOrder); row.AddChild(randomOrder);
        row.AddChild(Button(Loc.L("インポート", "Import"), () => Dialog(false, p => Refresh(Library.Import(p)))));
        row.AddChild(export);
        info.BbcodeEnabled = true; info.AddThemeConstantOverride("table_h_separation", 0); info.AddThemeConstantOverride("table_v_separation", 6);
        // 左のターン一覧を選ぶと、そのターンの中身を右に出す。開始ターンの指定も同時に合わせる
        turnList.ItemSelected += i => {
            if (i < 0 || i >= logTurns.Count) return;
            logBox.Text = logTurns[(int)i].Body; logBox.ScrollToLine(0);
            if (logTurns[(int)i].R >= 1) turnBox.Value = logTurns[(int)i].R;
        };
        Refresh(null);
        // 画面いっぱいに出す。Popup 系は、ゲームの中の座標をパソコンの画面の大きさと比べて縮めてしまうので使わない(縦置きのモニターや小さい画面で右や下が空く)
        var stage = menu.GetViewport();
        void Fit()
        {
            if (!GodotObject.IsInstanceValid(window) || !GodotObject.IsInstanceValid(stage)) return;
            window.Position = Vector2I.Zero;
            window.Size = (Vector2I)stage.GetVisibleRect().Size;
        }
        stage.SizeChanged += Fit;
        window.TreeExiting += () => { if (GodotObject.IsInstanceValid(stage)) stage.SizeChanged -= Fit; };
        Fit();
    }

    static Label modeLabel;
    internal static void Mode(bool shuffle, int turn) { if (modeLabel != null && GodotObject.IsInstanceValid(modeLabel)) modeLabel.Text = (shuffle ? Loc.L("練習・シャッフル", "Practice - shuffled") : Loc.L("練習・同じ並び", "Practice - same order")) + (turn > 1 ? (Loc.Ja ? $"・{turn}ターン目から" : $" - from turn {turn}") : ""); }
    internal static void PracticeBar(bool shuffle, int turn = 1)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var layer = new CanvasLayer { Layer = 110 };
        tree.Root.AddChild(layer);
        var row = new HBoxContainer { Position = new Vector2(12, 6) }; layer.AddChild(row);
        modeLabel = new Label(); row.AddChild(modeLabel); Mode(shuffle, turn);
        void Go(bool sh, int t) {
            if (Practice.Retry(sh, t)) return;      // 窓は開いたまま。できない時だけ、開き直す
            try { Practice.Launch(Practice.Selected, sh, t); tree.Quit(); } catch (Exception e) { PracticeError(e.Message); }
        }
        row.AddChild(RetryMenu(Go));
        row.AddChild(Button(Loc.L("練習終了", "End practice"), () => tree.Quit()));
    }
    // 再挑戦の選び方: 今のターン/1ターン目 × 同じ並び/引き直し。1つのメニューにまとめて、ゲーム画面の上部をふさがない
    static MenuButton RetryMenu(Action<bool, int> go)
    {
        var mb = new MenuButton { Text = Loc.L("再挑戦…", "Retry…") };
        var pm = mb.GetPopup(); var items = new List<(bool sh, int turn)>();
        void Add(string text, bool sh, int t) { pm.AddItem(text, items.Count); items.Add((sh, t)); }
        int cur = Practice.StartTurn;
        if (cur > 1) {
            Add(Loc.Ja ? $"{cur}ターン目から・同じ並び" : $"From turn {cur} - same order", false, cur);
            Add(Loc.L("1ターン目から・同じ並び", "From turn 1 - same order"), false, 1);
            Add(Loc.L("1ターン目から・引き直し", "From turn 1 - reshuffle"), true, 1);
        } else {
            Add(Loc.L("同じ並び", "Same order"), false, 1);
            Add(Loc.L("引き直し", "Reshuffle"), true, 1);
        }
        pm.IdPressed += id => { var it = items[(int)id]; go(it.sh, it.turn); };
        return mb;
    }
    static bool finished;
    static Window finishedWindow;
    internal static void HideFinished() { finished = false; if (finishedWindow != null && GodotObject.IsInstanceValid(finishedWindow)) finishedWindow.QueueFree(); finishedWindow = null; }
    internal static void Finished()
    {
        if (finished) return;
        finished = true;
        var tree = (SceneTree)Engine.GetMainLoop();
        // 12/4: 閉じるだけで続き(報酬→マップ→次の部屋)を遊べるように、画面を塞がない小窓にする
        var w = new Window { Title = Loc.L("戦闘終了", "Combat finished"), Size = new Vector2I(640, 120), Transient = true, Exclusive = false, Theme = UiTheme() };
        tree.Root.AddChild(w); finishedWindow = w; var row = new HBoxContainer(); w.AddChild(row);
        row.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        void Go(bool sh, int t) { if (Practice.Retry(sh, t)) return; try { Practice.Launch(Practice.Selected, sh, t); tree.Quit(); } catch (Exception e) { PracticeError(e.Message); } }
        row.AddChild(Button(Loc.L("続きを遊ぶ", "Keep playing"), () => w.Hide()));
        int cur = Practice.StartTurn;
        if (cur > 1) row.AddChild(Button(Loc.Ja ? $"{cur}ターン目から再挑戦" : $"Retry from turn {cur}", () => Go(false, cur)));
        row.AddChild(Button(Loc.L("同じ並びで再挑戦", "Retry (same order)"), () => Go(false, 1)));
        row.AddChild(Button(Loc.L("シャッフルして再挑戦", "Retry (shuffled)"), () => Go(true, 1)));
        row.AddChild(Button(Loc.L("終了", "Quit"), () => tree.Quit())); w.CloseRequested += () => w.Hide(); w.Size = new Vector2I(Math.Max(640, (int)row.GetCombinedMinimumSize().X + 40), 120); w.PopupCentered();
    }
    internal static void PracticeError(string message)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var dialog = new AcceptDialog { Title = Loc.L("練習を開始できません", "Cannot start practice"), DialogText = message };
        tree.Root.AddChild(dialog); dialog.Confirmed += () => tree.Quit(); dialog.CloseRequested += () => tree.Quit(); dialog.PopupCentered();
    }
}
