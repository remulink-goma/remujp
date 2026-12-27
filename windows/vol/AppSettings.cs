using System.Globalization;

/// <summary>
/// 覚えておく設定は目標レベルと処理モード (音量調整/マスタリング)。
/// ファイラー REMUJP と同じ流儀で、exe の隣の REMUJP_VOL_config/settings.txt に
/// 「key = value」のテキストで書く。読めない・書けない・値が壊れている場合は
/// 黙って既定値で動く (設定のために処理を止めない)。
/// 保存は読み直してから片方のキーだけ書き換える (もう片方を消さない)。
/// </summary>
public static class AppSettings
{
    public static string ConfigPath(string baseDir) =>
        Path.Combine(baseDir, "REMUJP_VOL_config", "settings.txt");

    static Dictionary<string, string> ReadAll(string baseDir)
    {
        var kv = new Dictionary<string, string>();
        try
        {
            foreach (var raw in File.ReadAllLines(ConfigPath(baseDir)))
            {
                var line = raw.Trim();
                if (line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                kv[line[..eq].Trim()] = line[(eq + 1)..].Trim();
            }
        }
        catch { /* 無ければ空 */ }
        return kv;
    }

    static void WriteAll(string baseDir, Dictionary<string, string> kv)
    {
        try
        {
            var path = ConfigPath(baseDir);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var lines = new List<string> { "# REMUJP_VOL settings" };
            if (kv.TryGetValue("target_lufs", out var t)) lines.Add("target_lufs = " + t);
            if (kv.TryGetValue("mode", out var m)) lines.Add("mode = " + m);
            if (kv.TryGetValue("balance_mastering", out var b)) lines.Add("balance_mastering = " + b);
            File.WriteAllText(path, string.Join("\n", lines) + "\n");
        }
        catch { /* 書けなくても処理は続ける */ }
    }

    public static double LoadTargetLufs(string baseDir)
    {
        var kv = ReadAll(baseDir);
        if (kv.TryGetValue("target_lufs", out var s) &&
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            return Level.SanitizeTarget(v);
        return Level.DefaultTargetLufs;
    }

    public static void SaveTargetLufs(string baseDir, double targetLufs)
    {
        var kv = ReadAll(baseDir);
        kv["target_lufs"] = targetLufs.ToString("0.0", CultureInfo.InvariantCulture);
        WriteAll(baseDir, kv);
    }

    /// <summary>処理モード。true = マスタリング、false = 音量調整 (既定)。</summary>
    public static bool LoadMastering(string baseDir) =>
        ReadAll(baseDir).TryGetValue("mode", out var m) && m == "mastering";

    public static void SaveMastering(string baseDir, bool mastering)
    {
        var kv = ReadAll(baseDir);
        kv["mode"] = mastering ? "mastering" : "level";
        WriteAll(baseDir, kv);
    }

    /// <summary>
    /// マスタリング前に左右バランスを合わせるか。既定は ON (合わせる)。
    /// 明示的に "off" と書いてある時だけ OFF になる。
    /// </summary>
    public static bool LoadBalanceMastering(string baseDir) =>
        !(ReadAll(baseDir).TryGetValue("balance_mastering", out var b) && b == "off");

    public static void SaveBalanceMastering(string baseDir, bool balance)
    {
        var kv = ReadAll(baseDir);
        kv["balance_mastering"] = balance ? "on" : "off";
        WriteAll(baseDir, kv);
    }
}
