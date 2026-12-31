using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpirePractice;

/// 記録ファイル1つの要約(一覧用)
internal sealed class Rec
{
    public string Path, Char, Hp; public DateTime Time; public long RunStart, Size, Stamp; public int Act, Floor, Asc;
    public string FloorText => Loc.Ja ? $"{Act}層{Floor}階" : $"Act {Act} F{Floor}";
}

/// 2026-12-31: 一覧のための目次。前は、ビューアを開いた時に全部の記録を画面の流れの中で読んでいて、記録が何千もあるとゲームが1分ほど固まった。
/// 読むのは裏でやり、要約を index.json に残す。次からは、目次に無い記録だけを読む。index.json は消しても、また作り直されるだけ
internal static class Catalog
{
    static readonly ConcurrentDictionary<string, Rec> cache = new();   // ファイル名 → 要約
    static readonly object gate = new();
    static Task job; static int read, total; static string opened;
    public static bool Busy { get { lock (gate) return job != null && !job.IsCompleted; } }
    public static (int read, int total) Progress => (Volatile.Read(ref read), Volatile.Read(ref total));

    static Rec Fresh(FileInfo f) => cache.TryGetValue(f.Name, out var r) && r.Size == f.Length && r.Stamp == f.LastWriteTimeUtc.Ticks ? r : null;

    /// 今分かっている分だけを返す(待たない)。足りない分があれば、裏で読み始める
    public static List<Rec> List(string folder, string index)
    {
        lock (gate) if (opened != index) { opened = index; cache.Clear(); Load(index, folder); }
        var files = new DirectoryInfo(folder).EnumerateFiles("*" + Library.Extension).ToList();
        var known = new List<Rec>(); var missing = new List<FileInfo>();
        foreach (var f in files) { var r = Fresh(f); if (r != null) known.Add(r); else missing.Add(f); }
        if (missing.Count > 0 && missing.Count <= 3 && !Busy) {            // 取り込んだばかりの1つなど。すぐ終わるので、その場で読む
            foreach (var f in missing) known.Add(cache[f.Name] = Summary(f));
            missing.Clear(); lock (gate) job = Task.Run(() => Save(index, files.Select(f => f.Name).ToHashSet()));
        }
        if (missing.Count > 0) lock (gate) if (job == null || job.IsCompleted) {
            read = 0; total = missing.Count;
            job = Task.Run(() => {
                // 新しい記録から。画面やゲームの邪魔をしないよう、同時に読むのは3つまで
                Parallel.ForEach(missing.OrderByDescending(f => f.Name, StringComparer.Ordinal), new ParallelOptions { MaxDegreeOfParallelism = 3 }, f => { cache[f.Name] = Summary(f); Interlocked.Increment(ref read); });
                Save(index, files.Select(f => f.Name).ToHashSet());
            });
        }
        return known;
    }
    public static void Remove(string path) => cache.TryRemove(Path.GetFileName(path), out _);

    static Rec Summary(FileInfo f)
    {
        var rec = new Rec { Path = f.FullName, Time = f.LastWriteTime, Size = f.Length, Stamp = f.LastWriteTimeUtc.Ticks, Char = "?", Hp = "" };
        try {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(f.FullName));
            var st = doc.RootElement.GetProperty("start"); var pl = st.GetProperty("players")[0];
            string ch = pl.GetProperty("character_id").GetString(); rec.Char = ch.Contains('.') ? ch.Substring(ch.IndexOf('.') + 1) : ch;
            rec.Act = st.GetProperty("current_act_index").GetInt32() + 1;
            rec.Floor = st.TryGetProperty("visited_map_coords", out var vc) && vc.ValueKind == JsonValueKind.Array ? vc.GetArrayLength() : 0;
            rec.Asc = st.TryGetProperty("ascension", out var a) ? a.GetInt32() : 0;
            rec.RunStart = st.TryGetProperty("start_time", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt64() : 0;
            if (pl.TryGetProperty("current_hp", out var h) && pl.TryGetProperty("max_hp", out var m)) rec.Hp = $"HP{h.GetInt32()}/{m.GetInt32()}";
        } catch { }
        return rec;
    }

    static void Load(string index, string folder)
    {
        try {
            if (!File.Exists(index)) return;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(index));
            if (doc.RootElement.GetProperty("v").GetInt32() != 1) return;
            foreach (var p in doc.RootElement.GetProperty("files").EnumerateObject()) {
                var a = p.Value; long stamp = a[1].GetInt64();
                cache[p.Name] = new Rec { Path = Path.Combine(folder, p.Name), Size = a[0].GetInt64(), Stamp = stamp, Time = new DateTime(stamp, DateTimeKind.Utc).ToLocalTime(), Char = a[2].GetString(), Act = a[3].GetInt32(), Floor = a[4].GetInt32(), Asc = a[5].GetInt32(), RunStart = a[6].GetInt64(), Hp = a[7].GetString() };
            }
        } catch { cache.Clear(); }      // 目次が壊れていたら、作り直す
    }
    static void Save(string index, HashSet<string> alive)
    {
        try {
            string tmp = index + ".tmp";
            using (var file = File.Create(tmp))      // 先に閉じないと、Windows では下の Move ができない
            using (var w = new Utf8JsonWriter(file)) {
                w.WriteStartObject(); w.WriteNumber("v", 1); w.WriteStartObject("files");
                foreach (var (name, r) in cache) {
                    if (!alive.Contains(name)) continue;
                    w.WriteStartArray(name); w.WriteNumberValue(r.Size); w.WriteNumberValue(r.Stamp); w.WriteStringValue(r.Char); w.WriteNumberValue(r.Act); w.WriteNumberValue(r.Floor); w.WriteNumberValue(r.Asc); w.WriteNumberValue(r.RunStart); w.WriteStringValue(r.Hp); w.WriteEndArray();
                }
                w.WriteEndObject(); w.WriteEndObject();
            }
            File.Move(tmp, index, true);
        } catch { }                      // 書けなくても、次にまた読むだけ
    }
}
