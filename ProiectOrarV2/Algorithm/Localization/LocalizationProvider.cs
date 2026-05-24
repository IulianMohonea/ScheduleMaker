using System;

namespace ProiectOrarV2.Algorithm.Localization
{
    public static class LocalizationProvider
    {
        public static Translations Load(string? language)
        {
            if (!string.IsNullOrEmpty(language) && language.StartsWith("ro", StringComparison.OrdinalIgnoreCase))
            {
                return RoTranslations.Instance;
            }

            // Fallback to English
            return EnTranslations.Instance;
        }
    }
}
