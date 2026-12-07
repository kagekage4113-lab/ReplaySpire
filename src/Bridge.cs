using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Godot;

namespace SpirePractice;

// 12/4: ブラウザのビューアから「この階のこのターンから練習」を頼まれるための受け口。
// 自分のPC(127.0.0.1)だけで待ち受け、ファイル(file://)から開いたビューア以外の頼みは断る。記録フォルダ内の記録ファイルしか開けない。
internal static class Bridge
{
    public const int Port = 47213;
    static TcpListener listener;
    static string folder;
    static long lastLaunchTicks;

    public static void Start()
    {
        if (listener != null) return;
        try {
            folder = Library.Folder;
            listener = new TcpListener(IPAddress.Loopback, Port);
            listener.Start();
            new Thread(Loop) { IsBackground = true, Name = "SpirePracticeBridge" }.Start();
        } catch (Exception e) { listener = null; GD.PushWarning("ビューア連携を開始できません: " + e.Message); }
    }

    static void Loop()
    {
        while (true) {
            TcpClient client;
            try { client = listener.AcceptTcpClient(); } catch { break; }
            ThreadPool.QueueUserWorkItem(_ => Handle(client));
        }
    }

    static void Handle(TcpClient client)
    {
        using (client) {
            try {
                client.ReceiveTimeout = 3000; client.SendTimeout = 3000;
                var stream = client.GetStream();
                var buf = new byte[8192]; int n = 0;
                while (n < buf.Length) {
                    int r = stream.Read(buf, n, buf.Length - n); if (r <= 0) break; n += r;
                    if (Encoding.ASCII.GetString(buf, 0, n).Contains("\r\n\r\n")) break;
                }
                var lines = Encoding.ASCII.GetString(buf, 0, n).Split("\r\n");
                var first = lines[0].Split(' ');
                string method = first.Length > 0 ? first[0] : "", target = first.Length > 1 ? first[1] : "/";
                string origin = null, host = null;
                foreach (var line in lines) {
                    if (line.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase)) origin = line.Substring(7).Trim();
                    if (line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)) host = line.Substring(5).Trim();
                }
                bool hostOk = host == "127.0.0.1:" + Port || host == "localhost:" + Port;
                bool originOk = origin == null || origin == "null" || origin.StartsWith("file://", StringComparison.OrdinalIgnoreCase);
                if (!hostOk || !originOk) { Send(stream, 403, "{\"ok\":false,\"error\":\"forbidden\"}"); return; }
                if (method == "OPTIONS") { Send(stream, 204, ""); return; }
                string path = target, query = "";
                int q = target.IndexOf('?'); if (q >= 0) { path = target.Substring(0, q); query = target.Substring(q + 1); }
                if (path == "/ping") { Send(stream, 200, "{\"ok\":true,\"mod\":\"SpirePractice\"}"); return; }
                if (path == "/start") { Send(stream, 200, Start(query)); return; }
                Send(stream, 404, "{\"ok\":false,\"error\":\"not found\"}");
            } catch { }
        }
    }

    static string Start(string query)
    {
        string file = null; int turn = 1; bool shuffle = false;
        foreach (var kv in query.Split('&', StringSplitOptions.RemoveEmptyEntries)) {
            int i = kv.IndexOf('='); if (i < 0) continue;
            string k = kv.Substring(0, i), v = Uri.UnescapeDataString(kv.Substring(i + 1));
            if (k == "file") file = v;
            else if (k == "turn") int.TryParse(v, out turn);
            else if (k == "shuffle") shuffle = v == "1";
        }
        if (file == null || file != Path.GetFileName(file) || !file.EndsWith(Library.Extension, StringComparison.Ordinal) || !File.Exists(Path.Combine(folder, file)))
            return "{\"ok\":false,\"error\":\"" + Loc.L("その記録がゲームのライブラリにありません(ビューアを作った後に消した/別PCの記録)。", "That record is not in the game library (deleted after the viewer was built, or from another PC).") + "\"}";
        if (turn < 1 || turn > 99) turn = 1;
        long now = DateTime.UtcNow.Ticks;
        if (now - Interlocked.Exchange(ref lastLaunchTicks, now) < TimeSpan.TicksPerSecond * 4)
            return "{\"ok\":false,\"error\":\"" + Loc.L("起動中です。少し待ってからもう一度押してください。", "Already launching. Wait a moment and try again.") + "\"}";
        Callable.From(() => { try { Practice.Launch(file, shuffle, turn); } catch (Exception e) { GD.PushError(e.ToString()); } }).CallDeferred();
        return "{\"ok\":true}";
    }

    static void Send(NetworkStream stream, int code, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        string status = code == 200 ? "OK" : code == 204 ? "No Content" : code == 403 ? "Forbidden" : "Not Found";
        var head = $"HTTP/1.1 {code} {status}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bytes.Length}\r\n" +
            "Access-Control-Allow-Origin: *\r\nAccess-Control-Allow-Private-Network: true\r\nAccess-Control-Allow-Methods: GET, OPTIONS\r\nAccess-Control-Allow-Headers: *\r\nConnection: close\r\n\r\n";
        var h = Encoding.ASCII.GetBytes(head);
        stream.Write(h, 0, h.Length); if (bytes.Length > 0) stream.Write(bytes, 0, bytes.Length);
    }
}
