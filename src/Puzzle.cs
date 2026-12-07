using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Multiplayer.Replay;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Saves;

namespace SpirePractice;

internal static class Library
{
    public const string Extension = ".stspuzzle";
    const int MaxBytes = 16 * 1024 * 1024;
    public static string Folder => ProjectSettings.GlobalizePath("user://spire_practice/library");
    public static CombatReplay Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length < 16 || stream.Length > MaxBytes) throw new InvalidDataException(Loc.L("ファイルの大きさが範囲外です。", "File size is out of range."));
        using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 72 });
        var d = doc.RootElement;
        if (d.GetProperty("format").GetInt32() != 1) throw new InvalidDataException(Loc.L("未対応の共有形式です。", "Unsupported share format."));
        string version = d.GetProperty("version").GetString();
        uint hash = d.GetProperty("modelHash").GetUInt32();
        if (version != ReleaseInfoManager.Instance.ReleaseInfo.Version || hash != ModelIdSerializationCache.Hash)
            throw new InvalidDataException(Loc.L("作成時のゲーム版またはカード・敵の構成が異なります。", "The game version or card/enemy data differs from when this was recorded."));
        var run = d.GetProperty("start").Deserialize<SerializableRun>(JsonSerializationUtility.Options);
        if (run?.Players?.Count != 1 || run.VisitedMapCoords?.Count < 1 ||
            run.Players[0].Deck.Count > 1000 || run.Players[0].Relics.Count > 512 ||
            run.Players[0].Potions.Count > 32 || run.SerializableRng == null)
            throw new InvalidDataException(Loc.L("ソロ戦闘の開始状態を復元できません。", "Cannot restore the starting state of this solo combat."));
        var replay = new CombatReplay {
            version = version, gitCommit = d.GetProperty("commit").GetString(), modelIdHash = hash,
            serializableRun = run, nextActionId = d.GetProperty("action").GetUInt32(),
            nextHookId = d.GetProperty("hook").GetUInt32(), nextChecksumId = d.GetProperty("checksum").GetUInt32(),
            choiceIds = d.GetProperty("choices").Deserialize<System.Collections.Generic.List<uint>>(),
            rewardIds = d.GetProperty("rewards").Deserialize<System.Collections.Generic.List<int>>()
        };
        // 12/3: 記録直後のファイルは choices が空 [] のことがある(11/30のスモークで確認)。
        // ソロなので「選択まだ0回」の1人分を補う。※本物のランでも空になるかは未確認(仮説)
        if (replay.choiceIds != null && replay.choiceIds.Count == 0) replay.choiceIds.Add(0);
        if (replay.choiceIds?.Count != 1 || replay.rewardIds?.Count != 1)
            throw new InvalidDataException(Loc.L("プレイヤー情報が不正です。", "Invalid player data."));
        // Full native recording is opaque during practice; imported actions are never executed.
        byte[] movie = d.GetProperty("mcr").GetBytesFromBase64();
        if (movie.Length == 0 || Convert.ToHexString(SHA256.HashData(movie)) != d.GetProperty("mcrHash").GetString())
            throw new InvalidDataException(Loc.L("リプレイの内容が破損しています。", "The replay data is corrupted."));
        return replay;
    }

    // 12/4: 途中のターンから始めるために、記録の操作列(mcr)をそのまま読む。Read() で検証済みのファイルにだけ使う
    public static CombatReplay ReadMovie(string path)
    {
        using var stream = File.OpenRead(path);
        using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 72 });
        byte[] movie = doc.RootElement.GetProperty("mcr").GetBytesFromBase64();
        var reader = new PacketReader();
        reader.Reset(movie);
        return reader.Read<CombatReplay>();
    }

    static JsonElement? Parse(string json) => string.IsNullOrEmpty(json) ? null : JsonDocument.Parse(json).RootElement.Clone();
    public static void Save(CombatReplay source, string path, string observedEncounter = null, string logJson = null, string mapJson = null)
    {
        var replay = source.Anonymized();
        var writer = new PacketWriter();
        writer.Write(replay);
        var bytes = writer.Buffer.AsSpan(0, writer.BytePosition).ToArray();
        var start = JsonSerializer.SerializeToElement(replay.serializableRun, JsonSerializationUtility.Options);
        var envelope = new { format = 1, version = replay.version, commit = replay.gitCommit, modelHash = replay.modelIdHash,
            encounter = observedEncounter ?? (MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState()?.CurrentRoom as MegaCrit.Sts2.Core.Rooms.CombatRoom)?.Encounter.Id.Entry, start, action = replay.nextActionId, hook = replay.nextHookId, checksum = replay.nextChecksumId,
            choices = replay.choiceIds, rewards = replay.rewardIds, mcrHash = Convert.ToHexString(SHA256.HashData(bytes)), mcr = bytes,
            log = Parse(logJson), map = Parse(mapJson) };  // 12/3追加: 戦闘ログとマップ全体(ビューア用。練習の再生には使わない)
        var packed = JsonSerializer.SerializeToUtf8Bytes(envelope);
        if (packed.Length > MaxBytes) throw new InvalidDataException(Loc.L("記録が大きすぎます。", "Record is too large."));
        Directory.CreateDirectory(Folder);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(tmp, packed); File.Move(tmp, path, true); }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    public static string Import(string source)
    {
        Directory.CreateDirectory(Folder);
        string tmp = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
        try {
            using (var input = File.OpenRead(source)) {
                if (input.Length > MaxBytes) throw new InvalidDataException(Loc.L("共有ファイルが大きすぎます。", "Shared file is too large."));
                using var output = File.Create(tmp);
                input.CopyTo(output);
            }
            Read(tmp);
            string id;
            using (var input = File.OpenRead(tmp)) id = Convert.ToHexString(SHA256.HashData(input));
            string dest = Path.Combine(Folder, id + Extension);
            if (!File.Exists(dest)) File.Move(tmp, dest);
            return dest;
        } finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
