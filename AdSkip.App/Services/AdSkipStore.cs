using Android.Content;
using Android.App;

namespace AdSkip.App.Services;

public sealed record AdLogEntry(string Time, string Package, string Action, string Detail);

/// <summary>本地配置、统计与最近日志（SharedPreferences，不联网）。</summary>
public static class AdSkipStore
{
    private const string PrefsName = "adskip_prefs";
    private const string KeySplash = "splash_skip_enabled";
    private const string KeyShake = "shake_guard_enabled";
    private const string KeySkipCount = "skip_count";
    private const string KeyBlockedCount = "blocked_count";
    private const string KeyLogs = "recent_logs";
    private const int MaxLogs = 30;
    private const char FieldSeparator = '\u001f';

    private static readonly object Gate = new();
    private static List<AdLogEntry>? _logs;

    private static ISharedPreferences Prefs
        => Application.Context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;

    public static bool SplashSkipEnabled
    {
        get => Prefs.GetBoolean(KeySplash, true);
        set => SetBool(KeySplash, value);
    }

    public static bool ShakeGuardEnabled
    {
        get => Prefs.GetBoolean(KeyShake, true);
        set => SetBool(KeyShake, value);
    }

    public static int SkipCount
    {
        get => Prefs.GetInt(KeySkipCount, 0);
        set => SetInt(KeySkipCount, Math.Max(0, value));
    }

    public static int BlockedCount
    {
        get => Prefs.GetInt(KeyBlockedCount, 0);
        set => SetInt(KeyBlockedCount, Math.Max(0, value));
    }

    public static void IncrementSkipCount()
    {
        lock (Gate)
        {
            SkipCount = SkipCount + 1;
        }
    }

    public static void IncrementBlockedCount()
    {
        lock (Gate)
        {
            BlockedCount = BlockedCount + 1;
        }
    }

    public static IReadOnlyList<AdLogEntry> GetLogs()
    {
        lock (Gate)
        {
            EnsureLogsLoaded();
            return _logs!.ToArray();
        }
    }

    public static void AddLog(string package, string action, string detail)
    {
        lock (Gate)
        {
            EnsureLogsLoaded();
            var safePackage = Sanitize(package);
            var safeAction = Sanitize(action);
            var safeDetail = Sanitize(detail);
            _logs!.Insert(0, new AdLogEntry(DateTime.Now.ToString("HH:mm:ss"), safePackage, safeAction, safeDetail));
            if (_logs.Count > MaxLogs) _logs.RemoveRange(MaxLogs, _logs.Count - MaxLogs);
            SaveLogs();
        }
    }

    public static void ResetStats()
    {
        lock (Gate)
        {
            SkipCount = 0;
            BlockedCount = 0;
            _logs = new List<AdLogEntry>();
            SaveLogs();
        }
    }

    private static void EnsureLogsLoaded()
    {
        if (_logs is not null) return;
        _logs = new List<AdLogEntry>();
        var raw = Prefs.GetString(KeyLogs, null);
        if (string.IsNullOrEmpty(raw)) return;

        foreach (var line in raw!.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(FieldSeparator);
            if (parts.Length >= 4)
            {
                _logs.Add(new AdLogEntry(parts[0], parts[1], parts[2], parts[3]));
            }
        }
    }

    private static void SaveLogs()
    {
        if (_logs is null) return;
        var text = string.Join("\n", _logs.Select(l =>
            string.Join(FieldSeparator, l.Time, l.Package, l.Action, l.Detail)));
        Prefs.Edit()!.PutString(KeyLogs, text)!.Apply();
    }

    private static void SetBool(string key, bool value)
        => Prefs.Edit()!.PutBoolean(key, value)!.Apply();

    private static void SetInt(string key, int value)
        => Prefs.Edit()!.PutInt(key, value)!.Apply();

    private static string Sanitize(string? value)
        => (value ?? string.Empty).Replace('\n', ' ').Replace('\r', ' ').Replace(FieldSeparator, ' ');
}
