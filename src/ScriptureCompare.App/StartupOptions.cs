using System;
using System.Collections.Generic;
using System.IO;

namespace ScriptureCompare.App;

/// <summary>
/// An explicit independent profile for portable/QA runs. An invalid option must
/// fail before reading the regular user profile or contacting its instance.
/// </summary>
internal sealed class StartupOptions
{
    private StartupOptions(string? profileDirectory) => ProfileDirectory = profileDirectory;

    public string? ProfileDirectory { get; }
    public string? HymnLibraryDirectory => ProfileDirectory is null ? null : Path.Combine(ProfileDirectory, "hymns");

    internal static bool IsAcceptanceBuild
    {
        get
        {
#if ACCEPTANCE_BUILD
            return true;
#else
            return false;
#endif
        }
    }

    internal static StartupOptions ForApplication(string[] arguments)
    {
        var options = Parse(arguments);
        if (IsAcceptanceBuild && options.ProfileDirectory is null)
            return Parse(["--profile-directory", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AcceptanceProfileName)]);
        return options;
    }

    internal static string AcceptanceProfileName
    {
        get
        {
#if ACCEPTANCE_LAYOUT_BUILD
            return "ScriptureCompare-Acceptance-Layout";
#else
            return "ScriptureCompare-Acceptance";
#endif
        }
    }

    public static StartupOptions Parse(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        string? profile = null;
        var specified = false;
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if (argument == "--profile-directory")
            {
                if (specified) throw new ArgumentException("Specify --profile-directory only once.");
                specified = true;
                if (++index >= arguments.Length)
                    throw new ArgumentException("--profile-directory requires an absolute local directory.");
                profile = ValidateProfileDirectory(arguments[index]);
            }
            else if (argument.StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException("Unsupported startup option: " + argument);
            }
            // Preserve the existing behaviour for positional document arguments.
            // File activation has not yet been implemented by the primary window.
        }
        return new StartupOptions(profile);
    }

    private static string ValidateProfileDirectory(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value))
            throw new ArgumentException("--profile-directory requires an absolute local directory.");
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        // Deliberately support ordinary local drive paths only, not UNC/device
        // namespaces or a drive root that could contain unrelated user data.
        if (fullPath.Length < 3 || !char.IsAsciiLetter(fullPath[0]) || fullPath[1] != ':' || fullPath[2] != Path.DirectorySeparatorChar)
            throw new ArgumentException("The independent profile must be a local drive directory, not a network or device path.");
        if (fullPath.Equals(Path.GetPathRoot(fullPath), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A drive root cannot be used as an independent profile.");

        var regularData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScriptureCompare");
        var regularHymns = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "圣经投影", "歌篇库");
        foreach (var regular in new[] { regularData, regularHymns })
        {
            if (Within(fullPath, regular) || Within(regular, fullPath))
                throw new ArgumentException("The independent profile must not overlap the regular settings or hymn library directory.");
        }

        // Reject links in every existing ancestor and anywhere in an existing
        // profile. This also protects settings files and nested hymn/library
        // directories, not just the top-level folder. Never follow a reparse point.
        for (var current = fullPath; current is not null; current = Path.GetDirectoryName(current))
            CheckExistingPath(current, requireDirectory: true);
        if (Directory.Exists(fullPath))
        {
            var pending = new Stack<string>();
            pending.Push(fullPath);
            while (pending.Count > 0)
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(pending.Pop()))
                {
                    var attributes = CheckExistingPath(entry, requireDirectory: false);
                    if (attributes is { } actual && (actual & FileAttributes.Directory) != 0) pending.Push(entry);
                }
            }
        }
        return fullPath;
    }

    private static FileAttributes? CheckExistingPath(string path, bool requireDirectory)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new ArgumentException("An independent profile cannot contain or pass through a symbolic link or reparse point: " + path);
        if (requireDirectory && (attributes & FileAttributes.Directory) == 0)
            throw new ArgumentException("The independent profile path must be a directory: " + path);
        return attributes;
    }

    private static bool Within(string candidate, string parent)
    {
        candidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
        parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        return candidate.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
               candidate.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
