/// <summary>フランス語 (fr) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsFr
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "Déposez les fichiers d'enregistrement ici\nG/D équilibrés, niveau en LUFS",
            ["dropHintMastering"] = "Déposez les fichiers d’enregistrement ici\nMastering. Les fichiers longs prennent beaucoup trop de temps — morceaux courts uniquement",
            ["pickFile"] = "Choisir un fichier",
            ["makeMp4Also"] = "Créer aussi une version vidéo (même format que l'original, vidéo copiée)",
            ["targetLabel"] = "Niveau cible",
            ["modeLevel"] = "Réglage du volume",
            ["modeMastering"] = "Mastering",
            ["masteringBusy"] = "Mastering en cours…",
            ["elapsedLine"] = "Temps écoulé : {0}",
            ["afterLine"] = "Après : {0} LUFS / crête vraie {1} dBTP",
            ["engineMissing"] = "Moteur de mastering introuvable (le dossier phaselimiter doit se trouver à côté de l'exe)",
            ["dialogTitle"] = "Choisir un fichier d'enregistrement",
            ["filterMedia"] = "Vidéo et audio",
            ["filterAll"] = "Tous",
            ["bannerBusy"] = "Traitement…",
            ["busyMany"] = "Traitement de {0} fichier(s)…",
            ["bannerDone"] = "✓ Terminé",
            ["bannerPartial"] = "✕ Échecs partiels",
            ["bannerFailed"] = "✕ Échec",
            ["outputTo"] = "Sortie :\n{0}",
            ["failedPrefix"] = "Échec : {0}",
            ["measuring"] = "Mesure…",
            ["measureFailed"] = "Impossible de mesurer l'audio {0}",
            ["lengthLine"] = "Durée {0:0.0} min (partie avec son {1:0.0} min)",
            ["beforeLine"] = "Avant : {0} LUFS / crête vraie {1} dBTP",
            ["gainLine"] = "Gain G {0:+0.00;-0.00} D {1:+0.00;-0.00} dB → cible {2:0.0} LUFS",
            ["limiterNote"] = "La crête dépasse -1 dB, un limiteur est donc appliqué juste là",
            ["peakCapNote"] = "La crête vraie dépasserait -1 dBTP, le gain a donc été réduit",
            ["wavDone"] = "WAV terminé ({0:0} s) : {1}",
            ["mp4Done"] = "Version vidéo terminée (vidéo copiée, {0:0} s au total) : {1}",
            ["mp4Failed"] = "Impossible de créer la version vidéo (le WAV existe) : {0}",
            ["cautionLevel"] = "Le volume est mesuré en LUFS et ramené à -14. C'est la méthode de mesure standard actuelle, celle qu'utilisent YouTube et Spotify pour égaliser le volume",
            ["engineCredit"] = "Le mastering est assuré par le moteur de la gamme 音圧爆上げ君 (phase_limiter).",
            ["balanceMastering"] = "Équilibrez la gauche et la droite avant le mastering",
            ["runningMastering"] = "Mastering en cours…",
            ["runningLevel"] = "Réglage du volume…",
        };
}
