/// <summary>イタリア語 (it) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsIt
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "Trascina qui i file di registrazione\nL/R allineati, livello in LUFS",
            ["dropHintMastering"] = "Trascina qui i file di registrazione\nMastering. I file lunghi richiedono troppo tempo: solo brani corti",
            ["pickFile"] = "Scegli file",
            ["makeMp4Also"] = "Crea anche una versione video (stesso formato dell'originale, video copiato)",
            ["targetLabel"] = "Livello obiettivo",
            ["modeLevel"] = "Regolazione del volume",
            ["modeMastering"] = "Mastering",
            ["masteringBusy"] = "Mastering in corso…",
            ["elapsedLine"] = "Tempo trascorso: {0}",
            ["afterLine"] = "Dopo: {0} LUFS / picco vero {1} dBTP",
            ["engineMissing"] = "Motore di mastering non trovato (la cartella phaselimiter deve stare accanto all'exe)",
            ["dialogTitle"] = "Scegli un file di registrazione",
            ["filterMedia"] = "Video e audio",
            ["filterAll"] = "Tutti",
            ["bannerBusy"] = "Elaborazione…",
            ["busyMany"] = "Elaborazione di {0} file…",
            ["bannerDone"] = "✓ Fatto",
            ["bannerPartial"] = "✕ Alcuni non riusciti",
            ["bannerFailed"] = "✕ Non riuscito",
            ["outputTo"] = "Output:\n{0}",
            ["failedPrefix"] = "Errore: {0}",
            ["measuring"] = "Misurazione…",
            ["measureFailed"] = "Impossibile misurare l'audio {0}",
            ["lengthLine"] = "Durata {0:0.0} min (parte con audio {1:0.0} min)",
            ["beforeLine"] = "Prima: {0} LUFS / picco vero {1} dBTP",
            ["gainLine"] = "Guadagno S {0:+0.00;-0.00} D {1:+0.00;-0.00} dB → obiettivo {2:0.0} LUFS",
            ["limiterNote"] = "Il picco supera -1 dB, quindi viene applicato un limiter solo lì",
            ["peakCapNote"] = "Il picco vero supererebbe -1 dBTP, quindi il guadagno è stato ridotto",
            ["wavDone"] = "WAV fatto ({0:0} s): {1}",
            ["mp4Done"] = "Versione video fatta (video copiato, {0:0} s in totale): {1}",
            ["mp4Failed"] = "Impossibile creare la versione video (il WAV esiste): {0}",
            ["cautionLevel"] = "Il volume viene misurato in LUFS e portato a -14. È il metodo di misurazione standard attuale, quello usato da YouTube e Spotify per uniformare il volume",
            ["engineCredit"] = "Il mastering è eseguito dal motore della serie 音圧爆上げ君 (phase_limiter).",
            ["balanceMastering"] = "Bilancia sinistra e destra prima del mastering",
            ["runningMastering"] = "Mastering in corso…",
            ["runningLevel"] = "Regolazione del volume in corso…",
        };
}
