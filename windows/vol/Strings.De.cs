/// <summary>ドイツ語 (de) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsDe
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "Aufnahmedateien hier ablegen\nL/R angeglichen, Pegel in LUFS",
            ["dropHintMastering"] = "Aufnahmedateien hier ablegen\nMastering. Lange Dateien dauern viel zu lange — nur für kurze Songs",
            ["pickFile"] = "Datei wählen",
            ["makeMp4Also"] = "Auch eine Videoversion erstellen (gleiches Format wie das Original, Video kopiert)",
            ["targetLabel"] = "Zielpegel",
            ["modeLevel"] = "Lautstärke anpassen",
            ["modeMastering"] = "Mastering",
            ["masteringBusy"] = "Mastering läuft…",
            ["elapsedLine"] = "Verstrichene Zeit: {0}",
            ["afterLine"] = "Nachher: {0} LUFS / True Peak {1} dBTP",
            ["engineMissing"] = "Die Mastering-Engine wurde nicht gefunden (der Ordner phaselimiter muss neben der exe liegen)",
            ["dialogTitle"] = "Aufnahmedatei wählen",
            ["filterMedia"] = "Video & Audio",
            ["filterAll"] = "Alle",
            ["bannerBusy"] = "Wird verarbeitet…",
            ["busyMany"] = "{0} Datei(en) werden verarbeitet…",
            ["bannerDone"] = "✓ Fertig",
            ["bannerPartial"] = "✕ Teilweise fehlgeschlagen",
            ["bannerFailed"] = "✕ Fehlgeschlagen",
            ["outputTo"] = "Ausgabe:\n{0}",
            ["failedPrefix"] = "Fehlgeschlagen: {0}",
            ["measuring"] = "Wird gemessen…",
            ["measureFailed"] = "Audio konnte nicht gemessen werden {0}",
            ["lengthLine"] = "Länge {0:0.0} Min (Teil mit Ton {1:0.0} Min)",
            ["beforeLine"] = "Vorher: {0} LUFS / True Peak {1} dBTP",
            ["gainLine"] = "Gain L {0:+0.00;-0.00} R {1:+0.00;-0.00} dB → Ziel {2:0.0} LUFS",
            ["limiterNote"] = "Die Spitze übersteigt -1 dB, daher wird dort ein Limiter eingesetzt",
            ["peakCapNote"] = "Der True Peak würde -1 dBTP überschreiten, daher wurde der Gain reduziert",
            ["wavDone"] = "WAV fertig ({0:0} s): {1}",
            ["mp4Done"] = "Videoversion fertig (Video kopiert, {0:0} s gesamt): {1}",
            ["mp4Failed"] = "Die Videoversion konnte nicht erstellt werden (die WAV existiert): {0}",
            ["cautionLevel"] = "Die Lautstärke wird in LUFS gemessen und auf -14 angeglichen. Das ist die aktuelle Standardmessung, die auch YouTube und Spotify zum Angleichen der Lautstärke verwenden",
            ["engineCredit"] = "Das Mastering übernimmt die Engine der 音圧爆上げ君-Reihe (phase_limiter).",
            ["balanceMastering"] = "Links und rechts vor dem Mastering ausgleichen",
            ["runningMastering"] = "Mastering läuft…",
            ["runningLevel"] = "Lautstärke wird angepasst…",
        };
}
