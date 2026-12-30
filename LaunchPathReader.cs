using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace directory_copy;

internal static class LaunchPathReader
{
    public static IEnumerable<string> GetLaunchPaths(string? activationArguments, bool hasMode)
    {
        var paths = new List<string>();
        AddExistingPaths(paths, Environment.GetCommandLineArgs().Skip(hasMode ? 2 : 1));

        if (!hasMode && paths.Count == 0 && !string.IsNullOrWhiteSpace(activationArguments))
        {
            AddExistingPaths(paths, SplitCommandLine(activationArguments));
        }

        return paths.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static void AddExistingPaths(List<string> paths, IEnumerable<string> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                paths.Add(candidate);
            }
        }
    }

    private static IEnumerable<string> SplitCommandLine(string commandLine)
    {
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < commandLine.Length; i++)
        {
            var ch = commandLine[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }

                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }
}
