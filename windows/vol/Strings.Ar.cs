/// <summary>アラビア語 (ar) の画面文言。この言語の直しはこのファイルだけでよい。</summary>
public static class StringsAr
{
    public static readonly IReadOnlyDictionary<string, string> Table =
        new Dictionary<string, string>
        {
            ["dropHint"] = "أسقط ملفات التسجيل هنا\nموازنة اليسار/اليمين، المستوى بـ LUFS",
            ["dropHintMastering"] = "أسقط ملفات التسجيل هنا\nالماسترينغ. الملفات الطويلة تستغرق وقتًا طويلاً جدًا — للأغاني القصيرة فقط",
            ["pickFile"] = "اختيار ملف",
            ["makeMp4Also"] = "إنشاء نسخة بالفيديو أيضًا (بنفس تنسيق الأصل، نسخ الفيديو)",
            ["targetLabel"] = "المستوى المستهدف",
            ["modeLevel"] = "ضبط مستوى الصوت",
            ["modeMastering"] = "الماسترينغ",
            ["masteringBusy"] = "جارٍ الماسترينغ…",
            ["elapsedLine"] = "الوقت المنقضي: {0}",
            ["afterLine"] = "بعد: {0} LUFS / الذروة الحقيقية {1} dBTP",
            ["engineMissing"] = "لم يتم العثور على محرك الماسترينغ (يجب أن يكون مجلد phaselimiter بجانب ملف exe)",
            ["dialogTitle"] = "اختيار ملف تسجيل",
            ["filterMedia"] = "فيديو وصوت",
            ["filterAll"] = "الكل",
            ["bannerBusy"] = "جارٍ المعالجة…",
            ["busyMany"] = "جارٍ معالجة {0} ملف…",
            ["bannerDone"] = "✓ تم",
            ["bannerPartial"] = "✕ فشل بعضها",
            ["bannerFailed"] = "✕ فشل",
            ["outputTo"] = "الإخراج:\n{0}",
            ["failedPrefix"] = "فشل: {0}",
            ["measuring"] = "جارٍ القياس…",
            ["measureFailed"] = "تعذر قياس الصوت {0}",
            ["lengthLine"] = "الطول {0:0.0} دقيقة (الجزء ذو الصوت {1:0.0} دقيقة)",
            ["beforeLine"] = "قبل: {0} LUFS / الذروة الحقيقية {1} dBTP",
            ["gainLine"] = "الكسب يسار {0:+0.00;-0.00} يمين {1:+0.00;-0.00} dB، والهدف {2:0.0} LUFS",
            ["limiterNote"] = "تتجاوز الذروة -1dB، لذا يُطبق محدد هناك فقط",
            ["peakCapNote"] = "كانت الذروة الحقيقية ستتجاوز -1dBTP، لذا خُفّض الكسب",
            ["wavDone"] = "تم إنشاء WAV ({0:0} ثانية): {1}",
            ["mp4Done"] = "تم إنشاء نسخة الفيديو (نسخ الفيديو، المجموع {0:0} ثانية): {1}",
            ["mp4Failed"] = "تعذر إنشاء نسخة الفيديو (ملف WAV موجود): {0}",
            ["cautionLevel"] = "يُقاس مستوى الصوت بوحدة LUFS ويُضبط على -14. هذه هي طريقة القياس القياسية الحالية التي يستخدمها YouTube وSpotify لتوحيد مستوى الصوت",
            ["engineCredit"] = "تتم الماسترينغ بواسطة محرك من سلسلة 音圧爆上げ君 (phase_limiter).",
            ["balanceMastering"] = "موازنة اليسار واليمين قبل الماسترينغ",
            ["runningMastering"] = "جارٍ الماسترينغ…",
            ["runningLevel"] = "جارٍ ضبط مستوى الصوت…",
        };
}
