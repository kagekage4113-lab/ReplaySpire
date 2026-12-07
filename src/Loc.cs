using System;
using System.Reflection;
using Godot;

// 12/4: 表示言語の切り替え。ゲームの言語設定(日本語なら日本語、それ以外は英語)に合わせる。
// Display language: Japanese when the game language is Japanese, otherwise English.
static class Loc
{
    static object mgr; static PropertyInfo prop; static bool tried;

    public static bool Ja
    {
        get
        {
            try
            {
                if (!tried)
                {
                    tried = true;
                    Type t = null;
                    foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) { try { foreach (var x in a.GetTypes()) if (x.Name == "LocManager") { t = x; break; } } catch { } if (t != null) break; }
                    var inst = t?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                    mgr = inst;
                    prop = t?.GetProperty("Language", BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic);
                }
                var v = prop?.GetValue(mgr) as string;
                if (!string.IsNullOrEmpty(v)) return v.StartsWith("jpn", StringComparison.OrdinalIgnoreCase) || v.StartsWith("ja", StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            try { return TranslationServer.GetLocale().StartsWith("ja", StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }
    }

    public static string L(string ja, string en) => Ja ? ja : en;
}
