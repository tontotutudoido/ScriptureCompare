using System;
using System.IO;
using System.Linq;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

/// <summary>Locates optional first-use sources, never the user's managed library.</summary>
internal static class BibleSourceDiscovery
{
    internal static string[] FindCandidates(string applicationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationDirectory);
        var app = Path.TrimEndingDirectorySeparator(Path.GetFullPath(applicationDirectory));
        var development = DevelopmentSourceRoot(app);
        var package = Path.GetFileName(app).Equals("app", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(app) ?? app : app;

        // Prefer the dedicated bundle. Do not add legacy copies to an already
        // populated bundle, or a retained old root ZIP could duplicate it.
        var resourceRoots = new[] { development, package, app }.OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var root in resourceRoots)
        {
            var bundled = CandidatesIn(Path.Combine(root, "resources", "bibles"));
            if (bundled.Length > 0) return bundled;
        }

        // Keep dotnet-run's original source-root behaviour. Installed/portable
        // layouts also accept ZIPs left beside the old executable or at the
        // package root, without searching dependencies or tool directories.
        var legacyRoots = development is not null ? new[] { development! } : new[] { app, package };
        return legacyRoots.Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(CandidatesIn).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static string[] CandidatesIn(string directory) => !Directory.Exists(directory) ? [] :
        Directory.GetFiles(directory)
            .Where(BibleImportService.IsCandidate)
            .Where(path => !Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileNameWithoutExtension(path).EndsWith("_vpl", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private static string? DevelopmentSourceRoot(string applicationDirectory)
    {
        for (var directory = new DirectoryInfo(applicationDirectory); directory is not null; directory = directory.Parent)
        {
            if (directory.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) && directory.Parent is { } project &&
                File.Exists(Path.Combine(project.FullName, "ScriptureCompare.App.csproj")) && project.Parent?.Parent is { } root)
                return root.FullName;
        }
        return null;
    }
}
