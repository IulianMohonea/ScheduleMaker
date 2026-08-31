using System.Globalization;
using ScheduleMaker.Web.Services;

namespace ScheduleMaker.Web.Data
{
    /// <summary>
    /// A profile file that cannot be read, described by a <see cref="UiStrings"/> key plus its
    /// arguments so the import page can show the reason in whichever language the viewer picked.
    /// </summary>
    /// <remarks>
    /// <see cref="Exception.Message"/> is the English rendering of the same key, so a caller that
    /// only catches <see cref="Exception"/> and shows the message still says something useful.
    /// </remarks>
    public sealed class ProfileBundleException : Exception
    {
        public ProfileBundleException(string textKey, params object?[] args)
            : base(Format(textKey, args))
        {
            TextKey = textKey;
            Args = args;
        }

        public string TextKey { get; }

        public object?[] Args { get; }

        private static string Format(string textKey, object?[] args)
        {
            string text = UiStrings.Get(textKey, UiLanguage.English);
            return args.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, args);
        }
    }
}
