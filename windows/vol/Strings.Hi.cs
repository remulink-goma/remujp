/// <summary>ヒンディー語 (hi) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsHi
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "रिकॉर्डिंग फ़ाइलें यहाँ डालें\nबाएँ/दाएँ मिलाकर LUFS में स्तर",
            ["dropHintMastering"] = "रिकॉर्डिंग फ़ाइलें यहाँ डालें\nमास्टरिंग। लंबी फ़ाइलों में बहुत ज़्यादा समय लगता है — सिर्फ़ छोटे गानों के लिए",
            ["pickFile"] = "फ़ाइल चुनें",
            ["makeMp4Also"] = "वीडियो संस्करण भी बनाएँ (मूल जैसा ही प्रारूप, वीडियो कॉपी)",
            ["targetLabel"] = "लक्ष्य स्तर",
            ["modeLevel"] = "वॉल्यूम समायोजन",
            ["modeMastering"] = "मास्टरिंग",
            ["masteringBusy"] = "मास्टरिंग हो रही है…",
            ["elapsedLine"] = "बीता समय: {0}",
            ["afterLine"] = "बाद में: {0} LUFS / ट्रू पीक {1} dBTP",
            ["engineMissing"] = "मास्टरिंग इंजन नहीं मिला (exe के बगल में phaselimiter फ़ोल्डर होना चाहिए)",
            ["dialogTitle"] = "रिकॉर्डिंग फ़ाइल चुनें",
            ["filterMedia"] = "वीडियो और ऑडियो",
            ["filterAll"] = "सभी",
            ["bannerBusy"] = "प्रोसेस हो रहा है…",
            ["busyMany"] = "{0} फ़ाइलें प्रोसेस हो रही हैं…",
            ["bannerDone"] = "✓ हो गया",
            ["bannerPartial"] = "✕ कुछ विफल रहे",
            ["bannerFailed"] = "✕ विफल",
            ["outputTo"] = "आउटपुट:\n{0}",
            ["failedPrefix"] = "विफल: {0}",
            ["measuring"] = "माप रहे हैं…",
            ["measureFailed"] = "ऑडियो मापा नहीं जा सका {0}",
            ["lengthLine"] = "लंबाई {0:0.0} मिनट (आवाज़ वाला भाग {1:0.0} मिनट)",
            ["beforeLine"] = "पहले: {0} LUFS / ट्रू पीक {1} dBTP",
            ["gainLine"] = "गेन बायाँ {0:+0.00;-0.00} दायाँ {1:+0.00;-0.00} dB → लक्ष्य {2:0.0} LUFS",
            ["limiterNote"] = "पीक -1dB से अधिक है, इसलिए केवल वहीं लिमिटर लगाया जाता है",
            ["peakCapNote"] = "ट्रू पीक -1dBTP से ऊपर जाता, इसलिए गेन घटाया गया",
            ["wavDone"] = "WAV हो गया ({0:0} सेकंड): {1}",
            ["mp4Done"] = "वीडियो संस्करण हो गया (वीडियो कॉपी, कुल {0:0} सेकंड): {1}",
            ["mp4Failed"] = "वीडियो संस्करण बनाया नहीं जा सका (WAV मौजूद है): {0}",
            ["cautionLevel"] = "वॉल्यूम LUFS में मापा जाता है और -14 पर सेट किया जाता है। यह वर्तमान मानक माप है जिसका उपयोग YouTube और Spotify वॉल्यूम बराबर करने के लिए करते हैं",
            ["engineCredit"] = "मास्टरिंग 音圧爆上げ君 श्रृंखला के इंजन (phase_limiter) द्वारा की जाती है।",
            ["balanceMastering"] = "मास्टरिंग से पहले बाएँ और दाएँ को मिलाएँ",
            ["runningMastering"] = "मास्टरिंग हो रही है…",
            ["runningLevel"] = "वॉल्यूम समायोजित हो रहा है…",
        };
}
