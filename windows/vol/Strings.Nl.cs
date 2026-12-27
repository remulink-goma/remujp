/// <summary>オランダ語 (nl) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsNl
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "Sleep opnamebestanden hierheen\nL/R gelijk, niveau in LUFS",
            ["dropHintMastering"] = "Sleep opnamebestanden hierheen\nMastering. Lange bestanden duren veel te lang — alleen korte nummers",
            ["pickFile"] = "Bestand kiezen",
            ["makeMp4Also"] = "Ook een videoversie maken (zelfde formaat als het origineel, video gekopieerd)",
            ["targetLabel"] = "Doelniveau",
            ["modeLevel"] = "Volume aanpassen",
            ["modeMastering"] = "Mastering",
            ["masteringBusy"] = "Mastering bezig…",
            ["elapsedLine"] = "Verstreken tijd: {0}",
            ["afterLine"] = "Na: {0} LUFS / true peak {1} dBTP",
            ["engineMissing"] = "De mastering-engine is niet gevonden (de map phaselimiter moet naast de exe staan)",
            ["dialogTitle"] = "Opnamebestand kiezen",
            ["filterMedia"] = "Video & audio",
            ["filterAll"] = "Alle",
            ["bannerBusy"] = "Verwerken…",
            ["busyMany"] = "{0} bestand(en) verwerken…",
            ["bannerDone"] = "✓ Klaar",
            ["bannerPartial"] = "✕ Enkele mislukt",
            ["bannerFailed"] = "✕ Mislukt",
            ["outputTo"] = "Uitvoer:\n{0}",
            ["failedPrefix"] = "Mislukt: {0}",
            ["measuring"] = "Meten…",
            ["measureFailed"] = "Kon de audio niet meten {0}",
            ["lengthLine"] = "Lengte {0:0.0} min (deel met geluid {1:0.0} min)",
            ["beforeLine"] = "Voor: {0} LUFS / true peak {1} dBTP",
            ["gainLine"] = "Gain L {0:+0.00;-0.00} R {1:+0.00;-0.00} dB → doel {2:0.0} LUFS",
            ["limiterNote"] = "De piek overschrijdt -1 dB, dus wordt daar een limiter toegepast",
            ["peakCapNote"] = "De true peak zou boven -1 dBTP uitkomen, dus is de gain verlaagd",
            ["wavDone"] = "WAV klaar ({0:0} s): {1}",
            ["mp4Done"] = "Videoversie klaar (video gekopieerd, {0:0} s totaal): {1}",
            ["mp4Failed"] = "Kon de videoversie niet maken (de WAV bestaat wel): {0}",
            ["cautionLevel"] = "Het volume wordt gemeten in LUFS en ingesteld op -14. Dit is de huidige standaardmeting die YouTube en Spotify gebruiken om het volume gelijk te trekken",
            ["engineCredit"] = "Mastering wordt gedaan door een engine uit de 音圧爆上げ君-serie (phase_limiter).",
            ["balanceMastering"] = "Links en rechts gelijk maken voor mastering",
            ["runningMastering"] = "Mastering bezig…",
            ["runningLevel"] = "Volume wordt aangepast…",
        };
}
