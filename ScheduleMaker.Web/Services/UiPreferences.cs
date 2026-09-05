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
    /// How much room the interface gives itself — the viewer's third choice, beside language and
    /// theme. Purely visual: it changes no data and hides nothing.
    /// </summary>
    /// <remarks>
    /// Both presets show the same board — all five days, and every hour of the 07:30–18:30 day
    /// (<c>PeriodsPerDay</c> rows). They differ in the space it is drawn in, and the whole of that
    /// difference lives in <c>site.css</c> under <c>.page.preset-focsani</c>: nothing in C# reads
    /// this beyond handing the class to the layout.
    /// </remarks>
    public enum UiViewPreset
    {
        /// <summary>The sizes the app has always had: 96×68 palette post-its, rows up to 56px.</summary>
        Standard,

        /// <summary>
        /// Tuned for the 2560×1440 screen the school works on: palette post-its under half the size
        /// (44×30) and hour rows that take the window (up to 96px, ~66px there), so all five days
        /// and all twelve hours are on screen at once with no inner scroll. The default.
        /// </summary>
        Focsani,
    }

    /// <summary>
    /// The viewer's own UI choices — interface language, light/dark theme and the view preset
    /// (Standard / Focșani).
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
        /// <summary>Name of the cookie holding all three choices, as <c>ro|light|focsani</c>.</summary>
        public const string CookieName = "schedulemaker.prefs";

        private readonly IJSRuntime _js;

        public UiPreferences(IJSRuntime js) => _js = js;

        /// <summary>Raised the instant a choice changes, before anything is written to the browser.</summary>
        public event Action? Changed;

        /// <summary>Romanian by default — the app is used by a Romanian high school.</summary>
        public UiLanguage Language { get; private set; } = UiLanguage.Romanian;

        public UiTheme Theme { get; private set; } = UiTheme.Light;

        /// <summary>
        /// Focșani by default — it is the screen this app is actually used on, and Standard leaves
        /// the bottom of that window empty instead of giving the twelve hours the room it has.
        /// </summary>
        public UiViewPreset ViewPreset { get; private set; } = UiViewPreset.Focsani;

        /// <summary>Culture matching <see cref="Language"/>, for dates and numbers shown in the UI.</summary>
        public CultureInfo Culture => UiStrings.CultureFor(Language);

        public string ThemeTag => Theme == UiTheme.Dark ? "dark" : "light";

        public string LanguageTag => UiStrings.TagFor(Language);

        public string ViewPresetTag => ViewPreset == UiViewPreset.Focsani ? "focsani" : "standard";

        /// <summary>
        /// The class <c>MainLayout</c> puts on <c>&lt;main class="page"&gt;</c> for this choice — the
        /// only way the stylesheet ever sees it. Standard adds nothing: it is what every rule in
        /// <c>site.css</c> does with no preset class at all.
        /// </summary>
        public string? ViewPresetClass => ViewPreset == UiViewPreset.Focsani ? "preset-focsani" : null;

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
        public void Adopt(string? languageTag, string? themeTag, string? viewPresetTag = null)
        {
            Language = UiStrings.ParseLanguage(languageTag);
            Theme = string.Equals(themeTag, "dark", StringComparison.OrdinalIgnoreCase)
                ? UiTheme.Dark
                : UiTheme.Light;
            // Anything that is not an explicit "standard" — including a cookie written before this
            // choice existed — is the Focșani default.
            ViewPreset = string.Equals(viewPresetTag, "standard", StringComparison.OrdinalIgnoreCase)
                ? UiViewPreset.Standard
                : UiViewPreset.Focsani;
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

        public void SetViewPreset(UiViewPreset preset)
        {
            if (preset == ViewPreset)
            {
                return;
            }

            ViewPreset = preset;
            Apply();
        }

        /// <summary>
        /// Raise <see cref="Changed"/> without changing a preference, so every component that renders
        /// through <c>LocalizedComponentBase</c> repaints. <c>MainLayout</c> calls it when the page
        /// zoom moves: that changes how much of a timetable fits, and Blazor would otherwise repaint
        /// the layout alone (a routed page has no parameters, so it is skipped as unchanged).
        /// </summary>
        public void NotifyLayoutChanged() => Changed?.Invoke();

        public void ToggleLanguage() =>
            SetLanguage(Language == UiLanguage.English ? UiLanguage.Romanian : UiLanguage.English);

        public void ToggleTheme() =>
            SetTheme(Theme == UiTheme.Dark ? UiTheme.Light : UiTheme.Dark);

        public void ToggleViewPreset() =>
            SetViewPreset(ViewPreset == UiViewPreset.Focsani ? UiViewPreset.Standard : UiViewPreset.Focsani);

        /// <summary>
        /// Split a cookie value (<c>ro|light|focsani</c>) into its three tags; missing parts default,
        /// which is also what a cookie written before the third choice existed gets.
        /// </summary>
        public static (string LanguageTag, string ThemeTag, string ViewPresetTag) ParseCookie(string? value)
        {
            var parts = (value ?? string.Empty).Split('|');
            string language = parts.Length > 0 && parts[0].Length > 0 ? parts[0] : "ro";
            string theme = parts.Length > 1 && parts[1] == "dark" ? "dark" : "light";
            string preset = parts.Length > 2 && parts[2] == "standard" ? "standard" : "focsani";
            return (language == "en" ? "en" : "ro", theme, preset);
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
                    "scheduleMakerPrefs.save",
                    CookieName,
                    $"{LanguageTag}|{ThemeTag}|{ViewPresetTag}",
                    ThemeTag,
                    LanguageTag);
            }
            catch (Exception)
            {
                // prefs.js missing, cookies blocked, or no live JS runtime (a prerender pass).
            }
        }
    }
}
