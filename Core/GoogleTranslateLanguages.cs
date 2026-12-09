using System.Collections.Generic;

namespace ModernKey.Core
{
    public sealed class TranslateLanguageOption
    {
        public string Name { get; }
        public string Code { get; }
        public bool IsSeparator { get; }
        public bool IsShowAllTrigger { get; }

        public TranslateLanguageOption(string name, string code, bool isSeparator = false, bool isShowAllTrigger = false)
        {
            Name = name;
            Code = code;
            IsSeparator = isSeparator;
            IsShowAllTrigger = isShowAllTrigger;
        }

        public override string ToString()
        {
            return Name;
        }
    }

    public static class GoogleTranslateLanguages
    {
        public static readonly TranslateLanguageOption AutoDetect =
            new TranslateLanguageOption("Auto (Phát hiện)", "auto");

        public static readonly TranslateLanguageOption Separator =
            new TranslateLanguageOption("======", "", isSeparator: true);

        public static readonly TranslateLanguageOption ShowAllTrigger =
            new TranslateLanguageOption("[+] Show all languages...", "__SHOW_ALL__", isShowAllTrigger: true);

        public static IReadOnlyList<TranslateLanguageOption> PriorityLanguages { get; } = new[]
        {
            new TranslateLanguageOption("Vietnamese", "vi"),
            new TranslateLanguageOption("English", "en"),
            new TranslateLanguageOption("Japanese", "ja"),
            new TranslateLanguageOption("Korean", "ko"),
            new TranslateLanguageOption("Simplified Chinese (China)", "zh-CN"),
            new TranslateLanguageOption("Traditional Chinese (Taiwan)", "zh-TW"),
            new TranslateLanguageOption("Spanish", "es"),
            new TranslateLanguageOption("Portuguese", "pt")
        };

        public static IReadOnlyList<TranslateLanguageOption> SecondaryPreviewLanguages { get; } = new[]
        {
            new TranslateLanguageOption("French", "fr"),
            new TranslateLanguageOption("German", "de"),
            new TranslateLanguageOption("Russian", "ru"),
            new TranslateLanguageOption("Thai", "th"),
            new TranslateLanguageOption("Indonesian", "id")
        };

        public static IReadOnlyList<TranslateLanguageOption> AllRemainingLanguages { get; } = new[]
        {
            new TranslateLanguageOption("Afrikaans", "af"),
            new TranslateLanguageOption("Albanian", "sq"),
            new TranslateLanguageOption("Amharic", "am"),
            new TranslateLanguageOption("Arabic", "ar"),
            new TranslateLanguageOption("Armenian", "hy"),
            new TranslateLanguageOption("Azerbaijani", "az"),
            new TranslateLanguageOption("Basque", "eu"),
            new TranslateLanguageOption("Belarusian", "be"),
            new TranslateLanguageOption("Bengali", "bn"),
            new TranslateLanguageOption("Bosnian", "bs"),
            new TranslateLanguageOption("Bulgarian", "bg"),
            new TranslateLanguageOption("Catalan", "ca"),
            new TranslateLanguageOption("Cebuano", "ceb"),
            new TranslateLanguageOption("Croatian", "hr"),
            new TranslateLanguageOption("Czech", "cs"),
            new TranslateLanguageOption("Danish", "da"),
            new TranslateLanguageOption("Dutch", "nl"),
            new TranslateLanguageOption("Esperanto", "eo"),
            new TranslateLanguageOption("Estonian", "et"),
            new TranslateLanguageOption("Filipino", "tl"),
            new TranslateLanguageOption("Finnish", "fi"),
            new TranslateLanguageOption("French", "fr"),
            new TranslateLanguageOption("Galician", "gl"),
            new TranslateLanguageOption("Georgian", "ka"),
            new TranslateLanguageOption("German", "de"),
            new TranslateLanguageOption("Greek", "el"),
            new TranslateLanguageOption("Gujarati", "gu"),
            new TranslateLanguageOption("Haitian Creole", "ht"),
            new TranslateLanguageOption("Hausa", "ha"),
            new TranslateLanguageOption("Hebrew", "iw"),
            new TranslateLanguageOption("Hindi", "hi"),
            new TranslateLanguageOption("Hmong", "hmn"),
            new TranslateLanguageOption("Hungarian", "hu"),
            new TranslateLanguageOption("Icelandic", "is"),
            new TranslateLanguageOption("Indonesian", "id"),
            new TranslateLanguageOption("Irish", "ga"),
            new TranslateLanguageOption("Italian", "it"),
            new TranslateLanguageOption("Javanese", "jw"),
            new TranslateLanguageOption("Kannada", "kn"),
            new TranslateLanguageOption("Kazakh", "kk"),
            new TranslateLanguageOption("Khmer", "km"),
            new TranslateLanguageOption("Lao", "lo"),
            new TranslateLanguageOption("Latin", "la"),
            new TranslateLanguageOption("Latvian", "lv"),
            new TranslateLanguageOption("Lithuanian", "lt"),
            new TranslateLanguageOption("Macedonian", "mk"),
            new TranslateLanguageOption("Malay", "ms"),
            new TranslateLanguageOption("Malayalam", "ml"),
            new TranslateLanguageOption("Maltese", "mt"),
            new TranslateLanguageOption("Maori", "mi"),
            new TranslateLanguageOption("Marathi", "mr"),
            new TranslateLanguageOption("Mongolian", "mn"),
            new TranslateLanguageOption("Myanmar (Burmese)", "my"),
            new TranslateLanguageOption("Nepali", "ne"),
            new TranslateLanguageOption("Norwegian", "no"),
            new TranslateLanguageOption("Persian", "fa"),
            new TranslateLanguageOption("Polish", "pl"),
            new TranslateLanguageOption("Punjabi", "pa"),
            new TranslateLanguageOption("Romanian", "ro"),
            new TranslateLanguageOption("Russian", "ru"),
            new TranslateLanguageOption("Serbian", "sr"),
            new TranslateLanguageOption("Sinhala", "si"),
            new TranslateLanguageOption("Slovak", "sk"),
            new TranslateLanguageOption("Slovenian", "sl"),
            new TranslateLanguageOption("Somali", "so"),
            new TranslateLanguageOption("Sundanese", "su"),
            new TranslateLanguageOption("Swahili", "sw"),
            new TranslateLanguageOption("Swedish", "sv"),
            new TranslateLanguageOption("Tamil", "ta"),
            new TranslateLanguageOption("Telugu", "te"),
            new TranslateLanguageOption("Thai", "th"),
            new TranslateLanguageOption("Turkish", "tr"),
            new TranslateLanguageOption("Ukrainian", "uk"),
            new TranslateLanguageOption("Urdu", "ur"),
            new TranslateLanguageOption("Uzbek", "uz"),
            new TranslateLanguageOption("Welsh", "cy"),
            new TranslateLanguageOption("Yiddish", "yi"),
            new TranslateLanguageOption("Zulu", "zu")
        };

        public static List<TranslateLanguageOption> BuildList(bool includeAuto, bool showAll)
        {
            List<TranslateLanguageOption> list = new List<TranslateLanguageOption>();
            if (includeAuto)
                list.Add(AutoDetect);

            list.AddRange(PriorityLanguages);
            list.Add(Separator);

            if (showAll)
            {
                list.AddRange(AllRemainingLanguages);
            }
            else
            {
                list.AddRange(SecondaryPreviewLanguages);
                list.Add(ShowAllTrigger);
            }

            return list;
        }
    }
}
