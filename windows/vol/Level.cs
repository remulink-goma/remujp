using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>
/// 音量そろえの計算と LUFS 計測。画面に依存しない部分をここへ分けてある
/// （テストからそのまま呼べるように）。
///
/// 計測は ITU-R BS.1770 / EBU R128 の integrated LUFS とトゥルーピークで、
/// ffmpeg の loudnorm フィルタの解析値（input_i / input_tp）を使う。
/// 左右バランスは従来どおり左右 RMS を等しくする補正として残し、
/// 全体ゲインは「目標LUFS − 実測LUFS」で決める。ゲイン適用後に
/// トゥルーピークが -1 dBTP を超える場合は、先にゲインをそこまで抑える
/// （それでも超える分は呼び出し側のリミッターが受ける）。
/// </summary>
public static class Level
{
    public const double DefaultTargetLufs = -14.0;
    public const double MinTargetLufs = -40.0;
    public const double MaxTargetLufs = -6.0;
    public const double TruePeakCeilingDbtp = -1.0;

    public static bool IsValidTarget(double v) =>
        double.IsFinite(v) && v >= MinTargetLufs && v <= MaxTargetLufs;

    /// <summary>範囲外・壊れた値は既定へ戻す。有効な値は小数1桁に丸める。</summary>
    public static double SanitizeTarget(double v) =>
        IsValidTarget(v) ? Math.Round(v, 1) : DefaultTargetLufs;

    /// <summary>左右 RMS が等しくなる補正倍率。片側が無音なら補正しない。</summary>
    public static (double balL, double balR) Balance(double rmsL, double rmsR)
    {
        if (rmsL <= 0 || rmsR <= 0) return (1.0, 1.0);
        double geo = Math.Sqrt(rmsL * rmsR);
        return (geo / rmsL, geo / rmsR);
    }

    /// <summary>
    /// バランス補正込みの最終ゲイン。gainDb は全体ゲイン（バランス分を含まない）、
    /// capped はトゥルーピーク対策でゲインを抑えたかどうか。
    /// </summary>
    public static (double gl, double gr, double gainDb, bool capped) ComputeGains(
        double rmsL, double rmsR, double measuredLufs, double truePeakDbtp, double targetLufs)
    {
        var (balL, balR) = Balance(rmsL, rmsR);
        double gainDb = targetLufs - measuredLufs;
        bool capped = false;
        if (truePeakDbtp + gainDb > TruePeakCeilingDbtp)
        {
            gainDb = TruePeakCeilingDbtp - truePeakDbtp;
            capped = true;
        }
        double g = Math.Pow(10, gainDb / 20);
        return (balL * g, balR * g, gainDb, capped);
    }

    static string G(double x) => x.ToString("0.00000000", CultureInfo.InvariantCulture);

    /// <summary>ffmpeg の pan フィルタ文字列（本編の書き出しと計測で共用）。</summary>
    public static string PanFilter(double gl, double gr) =>
        $"pan=stereo|c0={G(gl)}*c0|c1={G(gr)}*c1";

    /// <summary>
    /// 左右 RMS からバランス補正だけの pan フィルタを作る。マスタリング前に
    /// 左右を合わせる時の中間 WAV 用（全体ゲインは掛けない。エンジン側が
    /// 音量を決めるので、ここで持ち上げない）。
    /// </summary>
    public static string BalancePanFilter(double rmsL, double rmsR)
    {
        var (balL, balR) = Balance(rmsL, rmsR);
        return PanFilter(balL, balR);
    }

    /// <summary>loudnorm の解析出力（標準エラー）から input_i / input_tp を取る。</summary>
    public static (double i, double tp) ParseLoudnorm(string text)
    {
        double Read(string key)
        {
            var m = Regex.Match(text, "\"" + key + "\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) throw new FormatException($"loudnorm output is missing {key}");
            string v = m.Groups[1].Value.Trim();
            if (v is "-inf") return double.NegativeInfinity;
            if (v is "inf") return double.PositiveInfinity;
            return double.Parse(v, CultureInfo.InvariantCulture);
        }
        return (Read("input_i"), Read("input_tp"));
    }

    /// <summary>
    /// バランス補正後の信号を loudnorm で測る（解析のみ、出力は捨てる）。
    /// 失敗したら例外（メッセージは ffmpeg の標準エラーの末尾）。
    /// </summary>
    public static (double lufs, double truePeakDbtp) MeasureLoudness(
        string ffmpeg, string src, double balL, double balR)
    {
        var psi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in new[]
        {
            "-v", "info", "-i", src, "-map", "0:a:0", "-ac", "2", "-ar", "48000",
            "-af", PanFilter(balL, balR) + ",loudnorm=print_format=json",
            "-f", "null", "-",
        }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        p.StandardOutput.ReadToEndAsync(); // 詰まらせない
        p.WaitForExit();
        string stderr = err.Result;
        if (p.ExitCode != 0)
            throw new Exception(stderr.Trim());
        try { return ParseLoudnorm(stderr); }
        catch (FormatException) { throw new Exception(stderr.Trim()); }
    }
}
