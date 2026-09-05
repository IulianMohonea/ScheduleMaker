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
    /// How tall the edit board's hour rows may grow — the viewer's third choice, beside language and
    /// theme.
    /// </summary>
    /// <remarks>
    /// The board always shows the whole week (Monday–Friday) and the whole school day (07:30–18:30,
    /// <c>PeriodsPerDay</c> rows); this only decides whether those rows stop at the height they have
    /// always had or take everything the window offers. On a 2560×1440 screen that is ~56px against
    /// ~66px a row, i.e. whether the twelve hours fill the window or end two thirds of the way down
    /// it. The 30px floor in <c>site.css</c> is untouched either way, so a short window still fits
    /// the whole day.
    /// </remarks>
    public enum UiBoardRows
    {
        /// <summary>Rows stop at 56px, whatever the window has left over.</summary>
        Standard,

        /// <summary>Rows share the window's height between them, up to 96px. The default.</summary>
        Fit,
    }

    /// <summary>
    /// The viewer's own UI choices — interface language, light/dark theme, and how tall the edit
    /// board's hour rows may grow.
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
        /// <summary>Name of the cookie holding all three choices, as <c>ro|light|fit</c>.</summary>
        public const string CookieName = "schedulemaker.prefs";

        private readonly IJSRuntime _js;

        public UiPreferences(IJSRuntime js) => _js = js;

        /// <summary>Raised the instant a choice changes, before anything is written to the browser.</summary>
        public event Action? Changed;

        /// <summary>Romanian by default — the app is used by a Romanian high school.</summary>
        public UiLanguage Language { get; private set; } = UiLanguage.Romanian;

        public UiTheme Theme { get; private set; } = UiTheme.Light;

        /// <summary>
        /// Fit by default: this is a desktop app, and stopping the rows at 56px leaves the bottom of
        /// a large window empty instead of giving the twelve hours the room it has.
        /// </summary>
        public UiBoardRows BoardRows { get; private set; } = UiBoardRows.Fit;

        /// <summary>Culture matching <see cref="Language"/>, for dates and numbers shown in the UI.</summary>
        public CultureInfo Culture => UiStrings.CultureFor(Language);

        public string ThemeTag => Theme == UiTheme.Dark ? "dark" : "light";

        public string LanguageTag => UiStrings.TagFor(Language);

        public string BoardRowsTag => BoardRows == UiBoardRows.Fit ? "fit" : "standard";

        /// <summary>
        /// The class <c>MainLayout</c> puts on <c>&lt;main class="page"&gt;</c> for this choice — how
        /// the stylesheet sees it (<c>.page.board-fit</c> raises <c>--row-max</c>). Standard adds
        /// nothing: it is what the board does with no class at all.
        /// </summary>
        public string? BoardRowsClass => BoardRows == UiBoardRows.Fit ? "board-fit" : null;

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
        public void Adopt(string? languageTag, string? themeTag, string? boardRowsTag = null)
        {
            Language = UiStrings.ParseLanguage(languageTag);
            Theme = string.Equals(themeTag, "dark", StringComparison.OrdinalIgnoreCase)
                ? UiTheme.Dark
                : UiTheme.Light;
            // Anything that is not an explicit "standard" — including a cookie written before this
            // choice existed — is the Fit default.
            BoardRows = string.Equals(boardRowsTag, "standard", StringComparison.OrdinalIgnoreCase)
                ? UiBoardRows.Standard
                : UiBoardRows.Fit;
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

        public void SetBoardRows(UiBoardRows rows)
        {
            if (rows == BoardRows)
            {
                return;
            }

            BoardRows = rows;
            Apply();
        }

        public void ToggleLanguage() =>
            SetLanguage(Language == UiLanguage.English ? UiLanguage.Romanian : UiLanguage.English);

        public void ToggleTheme() =>
            SetTheme(Theme == UiTheme.Dark ? UiTheme.Light : UiTheme.Dark);

        public void ToggleBoardRows() =>
            SetBoardRows(BoardRows == UiBoardRows.Fit ? UiBoardRows.Standard : UiBoardRows.Fit);

        /// <summary>
        /// Split a cookie value (<c>ro|light|fit</c>) into its three tags; missing parts default,
        /// which is also what a cookie written before the third choice existed gets.
        /// </summary>
        public static (string LanguageTag, string ThemeTag, string BoardRowsTag) ParseCookie(string? value)
        {
            var parts = (value ?? string.Empty).Split('|');
            string language = parts.Length > 0 && parts[0].Length > 0 ? parts[0] : "ro";
            string theme = parts.Length > 1 && parts[1] == "dark" ? "dark" : "light";
            string boardRows = parts.Length > 2 && parts[2] == "standard" ? "standard" : "fit";
            return (language == "en" ? "en" : "ro", theme, boardRows);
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
                    $"{LanguageTag}|{ThemeTag}|{BoardRowsTag}",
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
