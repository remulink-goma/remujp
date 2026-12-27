/// <summary>中国語（簡体字） (zh) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsZh
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "把录像文件拖到这里\n左右对齐，音量按 LUFS 调整",
            ["dropHintMastering"] = "将录制文件拖到这里\n进行母带处理。长文件耗时太久，只适合短曲目",
            ["pickFile"] = "选择文件",
            ["makeMp4Also"] = "同时生成视频版（与原文件相同格式，视频复制）",
            ["targetLabel"] = "目标电平",
            ["modeLevel"] = "音量调整",
            ["modeMastering"] = "母带处理",
            ["masteringBusy"] = "正在进行母带处理…",
            ["elapsedLine"] = "已用时间: {0}",
            ["afterLine"] = "处理后 {0} LUFS / 真峰值 {1} dBTP",
            ["engineMissing"] = "找不到母带处理引擎（exe 旁需要有 phaselimiter 文件夹）",
            ["dialogTitle"] = "选择录像文件",
            ["filterMedia"] = "视频・音频",
            ["filterAll"] = "所有文件",
            ["bannerBusy"] = "处理中…",
            ["busyMany"] = "正在处理 {0} 个文件",
            ["bannerDone"] = "✓ 完成",
            ["bannerPartial"] = "✕ 部分失败",
            ["bannerFailed"] = "✕ 失败",
            ["outputTo"] = "输出到：\n{0}",
            ["failedPrefix"] = "失败：{0}",
            ["measuring"] = "正在测量…",
            ["measureFailed"] = "无法测量音频 {0}",
            ["lengthLine"] = "时长 {0:0.0} 分钟（有声音部分 {1:0.0} 分钟）",
            ["beforeLine"] = "处理前 {0} LUFS / 真峰值 {1} dBTP",
            ["gainLine"] = "增益 左{0:+0.00;-0.00} 右{1:+0.00;-0.00} dB → 目标 {2:0.0} LUFS",
            ["limiterNote"] = "峰值超过 -1dB，仅在该处用限制器压制",
            ["peakCapNote"] = "真峰值会超过 -1dBTP，因此降低了增益",
            ["wavDone"] = "WAV 完成（{0:0} 秒）：{1}",
            ["mp4Done"] = "视频版完成（视频复制，共 {0:0} 秒）：{1}",
            ["mp4Failed"] = "无法生成视频版（WAV 已生成）：{0}",
            ["cautionLevel"] = "音量按 LUFS 测量并调整到 -14。这是 YouTube 和 Spotify 调整音量时使用的现行标准测量方法",
            ["engineCredit"] = "母带处理由 音圧爆上げ君 系列引擎（phase_limiter）完成。",
            ["balanceMastering"] = "左右对齐后再进行母带处理",
            ["runningMastering"] = "正在进行母带处理…",
            ["runningLevel"] = "正在调整音量…",
        };
}
