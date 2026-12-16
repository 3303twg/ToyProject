using System;
using System.Collections.Generic;
using System.IO;

namespace RoslynLab
{
    public static class RoslynWorkspace
    {
        const string SeedDirectory = "RoslynSources";
        const string ActiveSourceFile = ".active-script";

        public static string[] ListSources(string directory)
        {
            if (!Directory.Exists(directory))
                return Array.Empty<string>();

            var files = Directory.GetFiles(directory, "*.cs");
            files = Array.FindAll(files, file =>
                string.Equals(Path.GetExtension(file), ".cs", StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileName(file).StartsWith("_", StringComparison.Ordinal));
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            return files;
        }

        public static string StartupSource(string workspace, IReadOnlyList<string> sources)
        {
            var selection = Path.Combine(workspace, ActiveSourceFile);
            if (File.Exists(selection))
            {
                var name = File.ReadAllText(selection).Trim();
                foreach (var source in sources)
                    if (string.Equals(name, Path.GetFileName(source), StringComparison.OrdinalIgnoreCase))
                        return source;
            }

            string latest = null;
            var latestTime = DateTime.MinValue;
            foreach (var source in sources)
            {
                var time = File.GetLastWriteTimeUtc(source);
                if (latest == null || time > latestTime)
                {
                    latest = source;
                    latestTime = time;
                }
            }

            return latest;
        }

        public static void RememberSource(string workspace, string path)
        {
            File.WriteAllText(Path.Combine(workspace, ActiveSourceFile), Path.GetFileName(path));
        }

        public static int WritePlayerSeed(string editorWorkspace, string playerData)
        {
            var sources = ListSources(editorWorkspace);
            var destination = Path.Combine(playerData, SeedDirectory);
            var staging = destination + "-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(staging);
            try
            {
                foreach (var source in sources)
                    File.Copy(source, Path.Combine(staging, Path.GetFileName(source)));
                if (Directory.Exists(destination))
                    Directory.Delete(destination, true);
                Directory.Move(staging, destination);
            }
            finally
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }

            return sources.Length;
        }

        public static string OpenPlayerWorkspace(string playerData, string persistentData)
        {
            var root = Path.Combine(persistentData, "RoslynGenerated");
            // A rebuild can change the bundled snapshot without changing the player's saved session.
            var destination = Path.Combine(root, "Session");
            if (Directory.Exists(destination))
                return destination;

            var previous = FindPreviousSession(root);
            var sourceDirectory = previous ?? Path.Combine(playerData, SeedDirectory);
            var staging = destination + "-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(staging);
            try
            {
                foreach (var source in ListSources(sourceDirectory))
                    File.Copy(source, Path.Combine(staging, Path.GetFileName(source)));
                if (previous != null)
                {
                    var selection = Path.Combine(previous, ActiveSourceFile);
                    if (File.Exists(selection))
                        File.Copy(selection, Path.Combine(staging, ActiveSourceFile));
                }
                try
                {
                    Directory.Move(staging, destination);
                }
                catch (IOException) when (Directory.Exists(destination))
                {
                    // Another instance has already initialized the same workspace.
                }
            }
            finally
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }

            return destination;
        }

        static string FindPreviousSession(string root)
        {
            if (!Directory.Exists(root))
                return null;

            string latest = null;
            var latestTime = DateTime.MinValue;
            var directories = new List<string>(Directory.GetDirectories(root)) { root };
            foreach (var directory in directories)
            {
                var name = Path.GetFileName(directory);
                if (directory != root && (name.Length != 64 || Array.Exists(name.ToCharArray(), c => !Uri.IsHexDigit(c))))
                    continue;

                foreach (var file in ListSources(directory))
                {
                    var time = File.GetLastWriteTimeUtc(file);
                    if (time > latestTime)
                    {
                        latest = directory;
                        latestTime = time;
                    }
                }
            }
            return latest;
        }
    }
}
