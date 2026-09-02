using System;
using System.Globalization;

namespace ProiectOrarV2.Algorithm.Localization
{
    public static class LocalizationProvider
    {
        /// <summary>
        /// The export labels for a language tag. <b>Romanian is the default</b>, including for an
        /// unset or unrecognised tag: these sheets are printed for a Romanian school, so English is
        /// what has to be asked for (an explicit <c>en-*</c> tag) rather than what is fallen back to.
        /// </summary>
        public static Translations Load(string? language)
        {
            if (!string.IsNullOrEmpty(language) && language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                return EnTranslations.Instance;
            }

            return RoTranslations.Instance;
        }

        /// <summary>
        /// The culture the exporters read day names out of, for the same tag — Romanian unless
        /// English was asked for, so a settings blob with no language cannot print "Monday".
        /// </summary>
        public static CultureInfo CultureFor(string? language)
        {
            return CultureInfo.GetCultureInfo(string.IsNullOrWhiteSpace(language) ? "ro-RO" : language);
        }

        /// <summary>
        /// A day name for a sheet, as a heading rather than as prose: Romanian culture gives
        /// <c>"luni"</c>, which reads as a typo in a header, so the first letter is capitalised.
        /// (The Unirea format upper-cases the whole thing for its own day title.)
        /// </summary>
        public static string DayName(CultureInfo culture, DayOfWeek day)
        {
            string name = culture.DateTimeFormat.GetDayName(day);
            return name.Length == 0 ? name : char.ToUpper(name[0], culture) + name[1..];
        }
    }
}
