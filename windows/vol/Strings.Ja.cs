/// <summary>日本語 (ja) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsJa
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "ここに録画ファイルを落とす\n左右を合わせて 音量をLUFSでそろえる",
            ["dropHintMastering"] = "ここに録画ファイルを落とす\nマスタリングします。長いファイルは時間がかかり過ぎます。短い曲だけに",
            ["pickFile"] = "ファイルを選ぶ",
            ["makeMp4Also"] = "映像付きも作る（元の形式のまま・映像コピー）",
            ["targetLabel"] = "目標レベル",
            ["modeLevel"] = "音量調整",
            ["modeMastering"] = "マスタリング",
            ["masteringBusy"] = "マスタリングしています…",
            ["elapsedLine"] = "経過 {0}",
            ["afterLine"] = "処理後 {0} LUFS / トゥルーピーク {1} dBTP",
            ["engineMissing"] = "マスタリングエンジンが見つかりません（exeの隣の phaselimiter フォルダが必要です）",
            ["dialogTitle"] = "録画ファイルを選ぶ",
            ["filterMedia"] = "動画・音声",
            ["filterAll"] = "すべて",
            ["bannerBusy"] = "処理中…",
            ["busyMany"] = "{0}本を処理しています",
            ["bannerDone"] = "✓ できました",
            ["bannerPartial"] = "✕ 一部失敗しました",
            ["bannerFailed"] = "✕ 失敗しました",
            ["outputTo"] = "出力先:\n{0}",
            ["failedPrefix"] = "失敗: {0}",
            ["measuring"] = "測っています…",
            ["measureFailed"] = "音声を測れませんでした {0}",
            ["lengthLine"] = "長さ {0:0.0}分（音のある部分 {1:0.0}分）",
            ["beforeLine"] = "処理前 {0} LUFS / トゥルーピーク {1} dBTP",
            ["gainLine"] = "ゲイン 左{0:+0.00;-0.00} 右{1:+0.00;-0.00} dB → 目標 {2:0.0} LUFS",
            ["limiterNote"] = "ピークが-1dBを超えるので、そこだけリミッターで抑えます",
            ["peakCapNote"] = "トゥルーピークが-1dBTPを超えるため、ゲインを抑えました",
            ["wavDone"] = "WAV できました（{0:0}秒）: {1}",
            ["mp4Done"] = "映像付き できました（映像コピー、合計{0:0}秒）: {1}",
            ["mp4Failed"] = "映像付きは作れませんでした（WAVはあります）: {0}",
            ["cautionLevel"] = "音量はLUFSで測って -14 にそろえます。YouTubeやSpotifyが音量をそろえる時に使う、今の標準の測り方です",
            ["engineCredit"] = "マスタリングは「音圧爆上げ君」系のエンジン（phase_limiter）が行います。",
            ["balanceMastering"] = "左右を合わせてからマスタリング",
            ["runningMastering"] = "マスタリング中…",
            ["runningLevel"] = "音量調整中…",
        };
}
