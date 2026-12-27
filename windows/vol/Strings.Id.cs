/// <summary>インドネシア語 (id) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsId
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "Jatuhkan file rekaman di sini\nSamakan L/R, level dalam LUFS",
            ["dropHintMastering"] = "Jatuhkan file rekaman di sini\nMastering. File panjang memakan waktu terlalu lama — khusus lagu pendek",
            ["pickFile"] = "Pilih file",
            ["makeMp4Also"] = "Buat juga versi video (format sama dengan aslinya, video disalin)",
            ["targetLabel"] = "Level target",
            ["modeLevel"] = "Penyesuaian volume",
            ["modeMastering"] = "Mastering",
            ["masteringBusy"] = "Sedang mastering…",
            ["elapsedLine"] = "Waktu berlalu: {0}",
            ["afterLine"] = "Sesudah: {0} LUFS / puncak sejati {1} dBTP",
            ["engineMissing"] = "Mesin mastering tidak ditemukan (folder phaselimiter harus berada di samping exe)",
            ["dialogTitle"] = "Pilih file rekaman",
            ["filterMedia"] = "Video & audio",
            ["filterAll"] = "Semua",
            ["bannerBusy"] = "Memproses…",
            ["busyMany"] = "Memproses {0} file…",
            ["bannerDone"] = "✓ Selesai",
            ["bannerPartial"] = "✕ Sebagian gagal",
            ["bannerFailed"] = "✕ Gagal",
            ["outputTo"] = "Keluaran:\n{0}",
            ["failedPrefix"] = "Gagal: {0}",
            ["measuring"] = "Mengukur…",
            ["measureFailed"] = "Tidak dapat mengukur audio {0}",
            ["lengthLine"] = "Durasi {0:0.0} mnt (bagian bersuara {1:0.0} mnt)",
            ["beforeLine"] = "Sebelum: {0} LUFS / puncak sejati {1} dBTP",
            ["gainLine"] = "Gain Kiri {0:+0.00;-0.00} Kanan {1:+0.00;-0.00} dB → target {2:0.0} LUFS",
            ["limiterNote"] = "Puncak melebihi -1dB, jadi limiter diterapkan hanya di sana",
            ["peakCapNote"] = "Puncak sejati akan melebihi -1 dBTP, jadi gain dikurangi",
            ["wavDone"] = "WAV selesai ({0:0} dtk): {1}",
            ["mp4Done"] = "Versi video selesai (video disalin, total {0:0} dtk): {1}",
            ["mp4Failed"] = "Tidak dapat membuat versi video (WAV tersedia): {0}",
            ["cautionLevel"] = "Volume diukur dengan LUFS dan disetel ke -14. Ini adalah cara pengukuran standar saat ini yang digunakan YouTube dan Spotify untuk menyamakan volume",
            ["engineCredit"] = "Mastering dilakukan oleh mesin seri 音圧爆上げ君 (phase_limiter).",
            ["balanceMastering"] = "Seimbangkan kiri dan kanan sebelum mastering",
            ["runningMastering"] = "Sedang mastering…",
            ["runningLevel"] = "Sedang menyesuaikan volume…",
        };
}
