// The app's only JavaScript. Language and theme are deliberately kept out of the profile database
// (see UiPreferences), so they live in a cookie on this browser — which the server reads on the way
// in. All this has to do is write a change back out and flip <html data-theme>, since that element
// sits outside the Blazor render tree.
window.scheduleMakerPrefs = {
    save: function (cookieName, cookieValue, theme, lang) {
        var root = document.documentElement;
        root.setAttribute('data-theme', theme === 'dark' ? 'dark' : 'light');
        root.setAttribute('lang', lang === 'en' ? 'en' : 'ro');

        try {
            // A year, so the choice survives closing the browser; Lax keeps it on normal navigation.
            document.cookie = cookieName + '=' + cookieValue +
                ';path=/;max-age=31536000;samesite=lax';
        } catch (e) {
            // Cookies blocked: the choice still applies to this session, it just isn't remembered.
        }
    }
};
