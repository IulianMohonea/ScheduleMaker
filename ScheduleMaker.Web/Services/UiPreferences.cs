using System.Globalization;
using Microsoft.JSInterop;

namespace ScheduleMaker.Web.Services
{
    public enum UiTheme
    {
        Light,
        Dark,
    }

    /// <summary>
    /// The viewer's own UI choices — interface language and light/dark theme.
    /// </summary>
    /// <remarks>
    /// Deliberately <b>not</b> part of a profile: these live in one cookie on the viewer's browser,
    /// never in the SQLite store, so they are per person/per machine and are neither carried by an
    /// exported profile bundle nor overwritten by importing one. Registered as <b>scoped</b> — in
    /// Blazor Server that is one instance per circuit — unlike every other service in this app,
    /// which is a singleton shared by all tabs.
    /// <para>
    /// A cookie rather than <c>localStorage</c> so the choice is <i>readable on the server</i>:
    /// <c>_Host.cshtml</c> parses it, stamps <c>lang</c>/<c>data-theme</c> on <c>&lt;html&gt;</c> and
    /// hands it to the root component, so the very first paint is already in the right language and
    /// theme and no JS has to run before anything renders. Interop is needed only to write a change
    /// back (<see cref="SetLanguageAsync"/> / <see cref="SetThemeAsync"/>), where a failure costs at
    /// most the remembering.
    /// </para>
    /// </remarks>
    public sealed class UiPreferences
    {
        /// <summary>Name of the cookie holding both choices, as <c>ro|light</c>.</summary>
        public const string CookieName = "schedulemaker.prefs";

        private readonly IJSRuntime _js;

        public UiPreferences(IJSRuntime js) => _js = js;

        /// <summary>Raised the instant a choice changes, before anything is written to the browser.</summary>
        public event Action? Changed;

        /// <summary>Romanian by default — the app is used by a Romanian high school.</summary>
        public UiLanguage Language { get; private set; } = UiLanguage.Romanian;

        public UiTheme Theme { get; private set; } = UiTheme.Light;

        /// <summary>Culture matching <see cref="Language"/>, for dates and numbers shown in the UI.</summary>
        public CultureInfo Culture => UiStrings.CultureFor(Language);

        public string ThemeTag => Theme == UiTheme.Dark ? "dark" : "light";

        public string LanguageTag => UiStrings.TagFor(Language);

        /// <summary>Translate <paramref name="key"/>, optionally formatting <c>{0}</c>… placeholders.</summary>
        public string T(string key, params object?[] args)
        {
            string text = UiStrings.Get(key, Language);
            return args.Length == 0 ? text : string.Format(Culture, text, args);
        }

        /// <summary>
        /// Translate <paramref name="text"/> when it happens to be a known key, otherwise return it
        /// unchanged. Lets the singleton services hand the UI a key instead of a baked-in sentence
        /// while engine-produced English messages still pass straight through.
        /// <paramref name="args"/> fill the key's <c>{0}</c>… placeholders — a service that refuses
        /// something can name what it was (the room, the class holding it) without picking the
        /// language it says it in.
        /// </summary>
        public string TOrSelf(string? text, params object?[]? args) =>
            text is null ? string.Empty
                : UiStrings.Has(text) ? T(text, args ?? Array.Empty<object?>())
                : text;

        public string Day(DayOfWeek day) => T($"day.{day}");

        /// <summary>
        /// Take on the choices the host page read out of the cookie. Called by the root component
        /// before anything renders, so no component ever sees the wrong language even for one frame.
        /// </summary>
        public void Adopt(string? languageTag, string? themeTag)
        {
            Language = UiStrings.ParseLanguage(languageTag);
            Theme = string.Equals(themeTag, "dark", StringComparison.OrdinalIgnoreCase)
                ? UiTheme.Dark
                : UiTheme.Light;
        }

        public void SetLanguage(UiLanguage language)
        {
            if (language == Language)
            {
                return;
            }

            Language = language;
            Apply();
        }

        public void SetTheme(UiTheme theme)
        {
            if (theme == Theme)
            {
                return;
            }

            Theme = theme;
            Apply();
        }

        public void ToggleLanguage() =>
            SetLanguage(Language == UiLanguage.English ? UiLanguage.Romanian : UiLanguage.English);

        public void ToggleTheme() =>
            SetTheme(Theme == UiTheme.Dark ? UiTheme.Light : UiTheme.Dark);

        /// <summary>Split a cookie value (<c>ro|light</c>) into its two tags; missing parts default.</summary>
        public static (string LanguageTag, string ThemeTag) ParseCookie(string? value)
        {
            var parts = (value ?? string.Empty).Split('|');
            string language = parts.Length > 0 && parts[0].Length > 0 ? parts[0] : "ro";
            string theme = parts.Length > 1 && parts[1] == "dark" ? "dark" : "light";
            return (language == "en" ? "en" : "ro", theme);
        }

        // Tell the UI first, write to the browser second. The setters are synchronous and the interop
        // call is deliberately not awaited by the caller: the re-render must never wait on — or be
        // lost to — a JS round-trip, which is what made an earlier version only repaint on navigation.
        private void Apply()
        {
            Changed?.Invoke();
            _ = PersistAsync();
        }

        // Writes the cookie and flips <html data-theme>, which lives outside the Blazor render tree.
        // Nothing here may throw: it runs detached, and a browser that refuses the cookie should cost
        // the viewer only the remembering, not the change itself.
        private async Task PersistAsync()
        {
            try
            {
                await _js.InvokeVoidAsync(
                    "scheduleMakerPrefs.save", CookieName, $"{LanguageTag}|{ThemeTag}", ThemeTag, LanguageTag);
            }
            catch (Exception)
            {
                // prefs.js missing, cookies blocked, or no live JS runtime (a prerender pass).
            }
        }
    }
}
