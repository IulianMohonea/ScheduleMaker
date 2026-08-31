namespace ScheduleMaker.Web.Services
{
    /// <summary>
    /// Where the active catalog came from, as a translation key plus the values that fill it in.
    /// </summary>
    /// <remarks>
    /// <see cref="SchoolDataService"/> is a singleton shared by every browser tab while the UI
    /// language belongs to one viewer, so the service must not bake a sentence in either language.
    /// It records what happened; the page resolves the key through <c>UiPreferences.T</c>.
    /// </remarks>
    public sealed class DataSourceInfo
    {
        public DataSourceInfo(string textKey, params object?[] args)
        {
            TextKey = textKey;
            Args = args;
        }

        public string TextKey { get; }

        public object?[] Args { get; }
    }
}
