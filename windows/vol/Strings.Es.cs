/// <summary>スペイン語 (es) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsEs
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "Suelte aquí los archivos de grabación\nL/R equilibrados, nivel en LUFS",
            ["dropHintMastering"] = "Suelta aquí los archivos de grabación\nMasterización. Los archivos largos tardan demasiado: solo canciones cortas",
            ["pickFile"] = "Elegir archivo",
            ["makeMp4Also"] = "Crear también una versión con vídeo (mismo formato que el original, vídeo copiado)",
            ["targetLabel"] = "Nivel objetivo",
            ["modeLevel"] = "Ajuste de volumen",
            ["modeMastering"] = "Masterización",
            ["masteringBusy"] = "Masterizando…",
            ["elapsedLine"] = "Tiempo transcurrido: {0}",
            ["afterLine"] = "Después: {0} LUFS / pico verdadero {1} dBTP",
            ["engineMissing"] = "No se encontró el motor de masterización (la carpeta phaselimiter debe estar junto al exe)",
            ["dialogTitle"] = "Elegir archivo de grabación",
            ["filterMedia"] = "Vídeo y audio",
            ["filterAll"] = "Todos",
            ["bannerBusy"] = "Procesando…",
            ["busyMany"] = "Procesando {0} archivo(s)…",
            ["bannerDone"] = "✓ Listo",
            ["bannerPartial"] = "✕ Algunos fallaron",
            ["bannerFailed"] = "✕ Error",
            ["outputTo"] = "Salida:\n{0}",
            ["failedPrefix"] = "Error: {0}",
            ["measuring"] = "Midiendo…",
            ["measureFailed"] = "No se pudo medir el audio {0}",
            ["lengthLine"] = "Duración {0:0.0} min (parte con sonido {1:0.0} min)",
            ["beforeLine"] = "Antes: {0} LUFS / pico verdadero {1} dBTP",
            ["gainLine"] = "Ganancia I {0:+0.00;-0.00} D {1:+0.00;-0.00} dB → objetivo {2:0.0} LUFS",
            ["limiterNote"] = "El pico supera -1 dB, así que se aplica un limitador solo ahí",
            ["peakCapNote"] = "El pico verdadero superaría -1 dBTP, así que se redujo la ganancia",
            ["wavDone"] = "WAV listo ({0:0} s): {1}",
            ["mp4Done"] = "Versión con vídeo lista (vídeo copiado, {0:0} s en total): {1}",
            ["mp4Failed"] = "No se pudo crear la versión con vídeo (el WAV sí existe): {0}",
            ["cautionLevel"] = "El volumen se mide en LUFS y se nivela a -14. Es el método de medición estándar actual que usan YouTube y Spotify para nivelar el volumen",
            ["engineCredit"] = "La masterización la realiza el motor de la serie 音圧爆上げ君 (phase_limiter).",
            ["balanceMastering"] = "Equilibrar L/R y luego masterizar",
            ["runningMastering"] = "Masterizando…",
            ["runningLevel"] = "Ajustando el volumen…",
        };
}
