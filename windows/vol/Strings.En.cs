/// <summary>英語 (en) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsEn
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "Drop recording files here\nBalance L/R, level the volume in LUFS",
            ["dropHintMastering"] = "Drop recording files here\nMastering. Long files take far too long — short songs only",
            ["pickFile"] = "Choose file",
            ["makeMp4Also"] = "Also make a video version (same format as the source, video copied)",
            ["targetLabel"] = "Target level",
            ["modeLevel"] = "Volume leveling",
            ["modeMastering"] = "Mastering",
            ["masteringBusy"] = "Mastering…",
            ["elapsedLine"] = "Elapsed {0}",
            ["afterLine"] = "After: {0} LUFS / true peak {1} dBTP",
            ["engineMissing"] = "The mastering engine was not found (the phaselimiter folder must sit next to the exe)",
            ["dialogTitle"] = "Choose a recording file",
            ["filterMedia"] = "Video & audio",
            ["filterAll"] = "All files",
            ["bannerBusy"] = "Working…",
            ["busyMany"] = "Processing {0} file(s)…",
            ["bannerDone"] = "✓ Done",
            ["bannerPartial"] = "✕ Some failed",
            ["bannerFailed"] = "✕ Failed",
            ["outputTo"] = "Output:\n{0}",
            ["failedPrefix"] = "Failed: {0}",
            ["measuring"] = "Measuring…",
            ["measureFailed"] = "Could not measure the audio {0}",
            ["lengthLine"] = "Length {0:0.0} min (part with sound {1:0.0} min)",
            ["beforeLine"] = "Before: {0} LUFS / true peak {1} dBTP",
            ["gainLine"] = "Gain L {0:+0.00;-0.00} R {1:+0.00;-0.00} dB → target {2:0.0} LUFS",
            ["limiterNote"] = "The peak exceeds -1 dB, so a limiter is applied just there",
            ["peakCapNote"] = "The true peak would exceed -1 dBTP, so the gain was reduced",
            ["wavDone"] = "WAV done ({0:0} s): {1}",
            ["mp4Done"] = "Video version done (video copied, {0:0} s total): {1}",
            ["mp4Failed"] = "Could not make the video version (the WAV exists): {0}",
            ["cautionLevel"] = "Volume is measured in LUFS and leveled to -14. This is the current standard method YouTube and Spotify use to level volume",
            ["engineCredit"] = "Mastering is done by the 音圧爆上げ君 engine (phase_limiter).",
            ["balanceMastering"] = "Balance L/R, then master",
            ["runningMastering"] = "Mastering…",
            ["runningLevel"] = "Leveling volume…",
        };
}
