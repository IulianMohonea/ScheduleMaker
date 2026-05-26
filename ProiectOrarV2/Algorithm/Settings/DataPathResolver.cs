namespace ProiectOrarV2.Algorithm.Settings
{
    public static class DataPathResolver
    {
        public static string? Resolve(string? configuredPath)
        {
            if (string.IsNullOrWhiteSpace(configuredPath))
            {
                return null;
            }

            if (Path.IsPathRooted(configuredPath))
            {
                return configuredPath;
            }

            foreach (var basePath in GetSearchBasePaths())
            {
                string? resolvedPath = TryFindInOrAbove(basePath, configuredPath);
                if (resolvedPath != null)
                {
                    return resolvedPath;
                }
            }

            return Path.GetFullPath(configuredPath);
        }

        private static IEnumerable<string> GetSearchBasePaths()
        {
            yield return Directory.GetCurrentDirectory();
            yield return AppContext.BaseDirectory;
        }

        private static string? TryFindInOrAbove(string startPath, string relativePath)
        {
            var directory = new DirectoryInfo(Path.GetFullPath(startPath));

            while (directory != null)
            {
                string candidate = Path.Combine(directory.FullName, relativePath);
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }

            return null;
        }
    }
}
