using System.Diagnostics;
using System.Globalization;

// 音圧爆上げ君のエンジン (ai-mastering/phaselimiter、MIT) を外部プログラム
// として呼ぶ部分。画面に依存しない (テストからそのまま呼べる)。
//
// エンジンは exe の隣の phaselimiter フォルダに同梱する (公式GUI配布と
// 同じエンジン・同じ並び):
//   phaselimiter/bin/phase_limiter.exe (+ libomp.dll / tbb12.dll / tbbmalloc.dll)
//   phaselimiter/resource/sound_quality2_cache
//   phaselimiter/resource/mastering_reference.json
//   phaselimiter/LICENSE, phaselimiter/licenses/…
//
// 起動引数は、本人が普段使う Easy GUI (phaselimiter-gui) の既定そのまま。
// mastering_mode=mastering5、reference=-9 (loudness)、
// mastering5_mastering_level=1、解法 de_prmm、評価 40000 回、seed 1。
// エンジン単体の既定 (classic / -6 / 0.5) とは違うので、全部を明示する。

/// <summary>エンジンの場所 (exe と音質キャッシュ)。</summary>
public record MasteringEngine(string Exe, string Cache);

public static class Mastering
{
    public static string EngineExe(string baseDir) =>
        Path.Combine(baseDir, "phaselimiter", "bin", "phase_limiter.exe");
    public static string CacheFile(string baseDir) =>
        Path.Combine(baseDir, "phaselimiter", "resource", "sound_quality2_cache");
    public static string ReferenceFile(string baseDir) =>
        Path.Combine(baseDir, "phaselimiter", "resource", "mastering_reference.json");

    /// <summary>エンジン一式が exe の隣にあれば、その場所を返す。無ければ null。</summary>
    public static MasteringEngine? Locate(string baseDir) =>
        File.Exists(EngineExe(baseDir)) && File.Exists(CacheFile(baseDir))
            ? new MasteringEngine(EngineExe(baseDir), CacheFile(baseDir))
            : null;

    /// <summary>Easy GUI の既定そのままの引数列。</summary>
    public static string[] BuildArgs(string ffmpeg, string cache, string input, string output) => new[]
    {
        "--input", input,
        "--output", output,
        "--ffmpeg", ffmpeg,
        "--sound_quality2_cache", cache,
        "--mastering", "true",
        "--low_cut_freq", "20",
        "--high_cut_freq", "20000",
        "--lowpass_true_peak_cut_freq", "15000",
        "--limiter_external_oversample", "1",
        "--limiter_internal_oversample", "1",
        "--max_iter1", "100",
        "--max_iter2", "400",
        "--noise_update_mode", "linear",
        "--mastering_mode", "mastering5",
        "--limiting_mode", "phase",
        "--reference", "-9",
        "--reference_mode", "loudness",
        "--mastering_matching_level", "1",
        "--mastering_ms_matching_level", "1",
        "--mastering5_mastering_level", "1",
        "--erb_eval_func_weighting", "true",
        "--pre_compression", "true",
        "--ceiling_mode", "true_peak",
        "--ceiling", "0",
        "--output_format", "wav",
        "--sample_rate", "44100",
        "--bit_depth", "16",
        "--worker_count", "0",
        "--mastering5_optimization_algorithm", "de_prmm",
        "--mastering5_optimization_max_eval_count", "40000",
        "--mastering5_optimization_seed", "1",
    };

    /// <summary>エンジンの進捗行 "progression: 0.42" から 0..1 を取る。違えば null。</summary>
    public static double? ParseProgression(string line)
    {
        int k = line.IndexOf("progression:", StringComparison.Ordinal);
        if (k < 0) return null;
        var rest = line[(k + "progression:".Length)..].Trim().Split(' ', '\t')[0];
        if (double.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) &&
            double.IsFinite(v))
            return Math.Clamp(v, 0, 1);
        return null;
    }

    /// <summary>
    /// 経過時間の表示 "0:07" / "1:05" / "1:02:03"。負は 0 として扱い、
    /// 小数以下は切り捨てる。マスタリングは長くかかるので、進捗率ではなく
    /// 「止まっていない」ことが分かるよう、処理中バナーの経過時間を
    /// 定期的に更新するのに使う (画面側のタイマーから呼ばれる)。
    /// </summary>
    public static string FormatElapsed(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        long s = (long)t.TotalSeconds;
        return s >= 3600
            ? $"{s / 3600}:{(s / 60) % 60:00}:{s % 60:00}"
            : $"{s / 60}:{s % 60:00}";
    }

    /// <summary>
    /// エンジンを1回走らせる。失敗したら例外 (メッセージはエンジン出力の末尾)。
    /// 進捗は progression 行で progress へ流す。
    /// </summary>
    public static void Run(MasteringEngine engine, string ffmpeg, string input, string output,
        Action<string> say, Action<double> progress)
    {
        var psi = new ProcessStartInfo(engine.Exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(engine.Exe)!,
        };
        foreach (var a in BuildArgs(ffmpeg, engine.Cache, input, output))
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var tail = new Queue<string>();
        void Keep(string? line)
        {
            if (line == null) return;
            lock (tail) { tail.Enqueue(line); while (tail.Count > 20) tail.Dequeue(); }
        }
        var tOut = Task.Run(() =>
        {
            string? line;
            while ((line = p.StandardOutput.ReadLine()) != null)
            {
                Keep(line);
                if (ParseProgression(line) is double f) progress(f);
            }
        });
        var tErr = Task.Run(() =>
        {
            string? line;
            while ((line = p.StandardError.ReadLine()) != null) Keep(line);
        });
        p.WaitForExit();
        Task.WaitAll(new[] { tOut, tErr }, 5000);
        if (p.ExitCode != 0 || !File.Exists(output))
        {
            string msg;
            lock (tail) msg = string.Join("\n", tail).Trim();
            throw new Exception(msg.Length > 600 ? msg[^600..] : msg);
        }
    }
}
