/// <summary>韓国語 (ko) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsKo
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "여기에 녹화 파일을 놓으세요\n좌우를 맞추고 음량을 LUFS로 조정",
            ["dropHintMastering"] = "여기에 녹화 파일을 놓으세요\n마스터링합니다. 긴 파일은 시간이 너무 오래 걸립니다. 짧은 곡만",
            ["pickFile"] = "파일 선택",
            ["makeMp4Also"] = "영상 버전도 만들기 (원본과 같은 형식, 영상 복사)",
            ["targetLabel"] = "목표 레벨",
            ["modeLevel"] = "볼륨 조정",
            ["modeMastering"] = "마스터링",
            ["masteringBusy"] = "마스터링 중…",
            ["elapsedLine"] = "경과 시간 {0}",
            ["afterLine"] = "처리 후 {0} LUFS / 트루 피크 {1} dBTP",
            ["engineMissing"] = "마스터링 엔진을 찾을 수 없습니다 (exe 옆에 phaselimiter 폴더가 필요합니다)",
            ["dialogTitle"] = "녹화 파일 선택",
            ["filterMedia"] = "동영상·오디오",
            ["filterAll"] = "모든 파일",
            ["bannerBusy"] = "처리 중…",
            ["busyMany"] = "{0}개를 처리하고 있습니다",
            ["bannerDone"] = "✓ 완료",
            ["bannerPartial"] = "✕ 일부 실패했습니다",
            ["bannerFailed"] = "✕ 실패했습니다",
            ["outputTo"] = "출력 위치:\n{0}",
            ["failedPrefix"] = "실패: {0}",
            ["measuring"] = "측정 중…",
            ["measureFailed"] = "음성을 측정할 수 없었습니다 {0}",
            ["lengthLine"] = "길이 {0:0.0}분 (소리 있는 부분 {1:0.0}분)",
            ["beforeLine"] = "처리 전 {0} LUFS / 트루 피크 {1} dBTP",
            ["gainLine"] = "게인 왼쪽 {0:+0.00;-0.00} 오른쪽 {1:+0.00;-0.00} dB → 목표 {2:0.0} LUFS",
            ["limiterNote"] = "피크가 -1dB를 넘어서 그 부분만 리미터로 억제합니다",
            ["peakCapNote"] = "트루 피크가 -1dBTP를 넘어서 게인을 줄였습니다",
            ["wavDone"] = "WAV 완료 ({0:0}초): {1}",
            ["mp4Done"] = "영상 버전 완료 (영상 복사, 합계 {0:0}초): {1}",
            ["mp4Failed"] = "영상 버전을 만들 수 없었습니다 (WAV는 있습니다): {0}",
            ["cautionLevel"] = "볼륨은 LUFS로 측정해 -14에 맞춥니다. YouTube와 Spotify가 볼륨을 맞출 때 사용하는 현재 표준 측정 방식입니다",
            ["engineCredit"] = "마스터링은 音圧爆上げ君 계열 엔진(phase_limiter)이 수행합니다.",
            ["balanceMastering"] = "좌우를 맞춘 뒤 마스터링",
            ["runningMastering"] = "마스터링 중…",
            ["runningLevel"] = "볼륨 조정 중…",
        };
}
