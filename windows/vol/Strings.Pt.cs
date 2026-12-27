/// <summary>ポルトガル語 (pt) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsPt
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "Solte os arquivos de gravação aqui\nL/R equilibrados, nível em LUFS",
            ["dropHintMastering"] = "Solte os arquivos de gravação aqui\nMasterização. Arquivos longos demoram demais: só músicas curtas",
            ["pickFile"] = "Escolher arquivo",
            ["makeMp4Also"] = "Criar também uma versão em vídeo (mesmo formato do original, vídeo copiado)",
            ["targetLabel"] = "Nível alvo",
            ["modeLevel"] = "Ajuste de volume",
            ["modeMastering"] = "Masterização",
            ["masteringBusy"] = "Masterizando…",
            ["elapsedLine"] = "Tempo decorrido: {0}",
            ["afterLine"] = "Depois: {0} LUFS / pico verdadeiro {1} dBTP",
            ["engineMissing"] = "O motor de masterização não foi encontrado (a pasta phaselimiter deve ficar ao lado do exe)",
            ["dialogTitle"] = "Escolher arquivo de gravação",
            ["filterMedia"] = "Vídeo e áudio",
            ["filterAll"] = "Todos",
            ["bannerBusy"] = "Processando…",
            ["busyMany"] = "Processando {0} arquivo(s)…",
            ["bannerDone"] = "✓ Pronto",
            ["bannerPartial"] = "✕ Alguns falharam",
            ["bannerFailed"] = "✕ Falhou",
            ["outputTo"] = "Saída:\n{0}",
            ["failedPrefix"] = "Falha: {0}",
            ["measuring"] = "Medindo…",
            ["measureFailed"] = "Não foi possível medir o áudio {0}",
            ["lengthLine"] = "Duração {0:0.0} min (parte com som {1:0.0} min)",
            ["beforeLine"] = "Antes: {0} LUFS / pico verdadeiro {1} dBTP",
            ["gainLine"] = "Ganho E {0:+0.00;-0.00} D {1:+0.00;-0.00} dB → alvo {2:0.0} LUFS",
            ["limiterNote"] = "O pico passa de -1 dB, então um limitador é aplicado só ali",
            ["peakCapNote"] = "O pico verdadeiro passaria de -1 dBTP, então o ganho foi reduzido",
            ["wavDone"] = "WAV pronto ({0:0} s): {1}",
            ["mp4Done"] = "Versão em vídeo pronta (vídeo copiado, {0:0} s no total): {1}",
            ["mp4Failed"] = "Não foi possível criar a versão em vídeo (o WAV existe): {0}",
            ["cautionLevel"] = "O volume é medido em LUFS e ajustado para -14. É o método de medição padrão atual, usado pelo YouTube e pelo Spotify ao igualar o volume",
            ["engineCredit"] = "A masterização é feita pelo motor da linha 音圧爆上げ君 (phase_limiter).",
            ["balanceMastering"] = "Equilibre os lados esquerdo e direito antes da masterização",
            ["runningMastering"] = "Masterizando…",
            ["runningLevel"] = "Ajustando o volume…",
        };
}
