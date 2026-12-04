using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Windows;
using ScriptureCompare.App;
using ScriptureCompare.Core;

// These checks never create a coordinator/mutex or run App.OnStartup. Every
// fixture and any filesystem link stays beneath this project's obj directory.
internal static class StartupProfileTests
{
    private static readonly Type OptionsType = typeof(App).Assembly.GetType("ScriptureCompare.App.StartupOptions", throwOnError: true)!;
    private static readonly Type CoordinatorType = typeof(App).Assembly.GetType("ScriptureCompare.App.SingleInstanceCoordinator", throwOnError: true)!;

    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Normal startup keeps default data paths and positional document arguments", KeepsNormalStartupDefaults);
        yield return ("Explicit profiles normalize local paths without creating or reading profile files", ParsesProfileWithoutFileMutation);
        yield return ("Invalid profile arguments cannot fall back to the regular user data", RejectsInvalidProfiles);
        yield return ("Profile paths reject files and filesystem links before following them", RejectsFilesAndReparsePoints);
        yield return ("Profile instances have independent identities while the normal identity remains compatible", KeepsDefaultIdentityAndIsolatesProfiles);
        yield return ("Main window uses the injected profile settings and hymn library independently", InjectedLibrariesStayInsideProfile);
    }

    private static void KeepsNormalStartupDefaults()
    {
        foreach (var arguments in new[] { Array.Empty<string>(), new[] { @"D:\nonexistent-positional.scsermon" } })
        {
            var options = Parse(arguments);
            Check(Property<string?>(options, "ProfileDirectory") is null && Property<string?>(options, "HymnLibraryDirectory") is null,
                "No profile option must retain the normal default paths.");
        }
        // These constructors only calculate paths; neither loads nor creates data.
        Check(new LocalDataStore().RootDirectory == RegularDataDirectory(), "Normal settings path changed.");
        Check(new HymnLibraryService().RootDirectory == RegularHymnDirectory(), "Normal hymn path changed.");
        var constructor = CoordinatorType.GetConstructors().Single();
        Check(constructor.GetParameters().Single().IsOptional && constructor.GetParameters()[0].DefaultValue is null,
            "The normal coordinator must retain its no-argument/default scope.");
    }

    private static void ParsesProfileWithoutFileMutation()
    {
        var fixture = NewFixtureDirectory();
        var profile = Path.Combine(fixture, "new-profile");
        Check(!Directory.Exists(profile), "The profile fixture must initially be absent.");
        var options = Parse(["--profile-directory", Path.Combine(profile, "..", "new-profile") + Path.DirectorySeparatorChar]);
        Check(Property<string>(options, "ProfileDirectory") == profile &&
              Property<string>(options, "HymnLibraryDirectory") == Path.Combine(profile, "hymns"), "Profile paths were not normalized together.");
        Check(!Directory.Exists(profile), "Parsing an independent profile created its data directory.");
        Directory.CreateDirectory(profile);
        var marker = Path.Combine(profile, "settings.json");
        const string markerContent = "This sentinel is not JSON and must not be loaded by the argument parser.";
        File.WriteAllText(marker, markerContent);
        var before = Directory.GetFileSystemEntries(profile).Order(StringComparer.Ordinal).ToArray();
        _ = Parse(["--profile-directory", profile]);
        Check(File.ReadAllText(marker) == markerContent && before.SequenceEqual(Directory.GetFileSystemEntries(profile).Order(StringComparer.Ordinal)),
            "Parsing loaded or rewrote an existing profile.");
    }

    private static void RejectsInvalidProfiles()
    {
        var fixture = NewFixtureDirectory();
        var candidate = Path.Combine(fixture, "not-created");
        var regularData = RegularDataDirectory();
        var regularHymns = RegularHymnDirectory();
        foreach (var arguments in new[]
        {
            new[] { "--profile-directory" },
            new[] { "--profile-directory", "" },
            new[] { "--profile-directory", "relative-profile" },
            new[] { "--profile-directory", @"D:relative-profile" },
            new[] { "--profile-directory", Path.GetPathRoot(fixture)! },
            new[] { "--profile-directory", @"\\server\share\profile" },
            new[] { "--profile-directory", @"\\?\D:\profile" },
            new[] { "--profile-directory", candidate, "--profile-directory", candidate },
            new[] { "--unknown-startup-option" },
            new[] { "--profile-directory", regularData },
            new[] { "--profile-directory", Path.Combine(regularData, "child") },
            new[] { "--profile-directory", Path.GetDirectoryName(regularData)! },
            new[] { "--profile-directory", regularHymns },
            new[] { "--profile-directory", Path.Combine(regularHymns, "child") },
            new[] { "--profile-directory", Path.GetDirectoryName(regularHymns)! }
        })
            Throws<ArgumentException>(() => Parse(arguments));
        Check(!Directory.Exists(candidate), "Rejected arguments created a profile or fell back to a data-writing operation.");
    }

    private static void RejectsFilesAndReparsePoints()
    {
        var fixture = NewFixtureDirectory();
        var file = Path.Combine(fixture, "profile-is-file");
        File.WriteAllText(file, "Retain this file.");
        Throws<ArgumentException>(() => Parse(["--profile-directory", file]));
        Check(File.ReadAllText(file) == "Retain this file.", "Invalid profile parsing rewrote a file.");

        var target = Path.Combine(fixture, "link-target");
        var profile = Path.Combine(fixture, "profile");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(profile);
        var sentinel = Path.Combine(target, "settings.json");
        File.WriteAllText(sentinel, "Do not follow the filesystem link.");
        var nestedLink = Path.Combine(profile, "nested-link");
        CreateJunction(nestedLink, target, fixture);
        Check((File.GetAttributes(nestedLink) & FileAttributes.ReparsePoint) != 0, "The test requires a real reparse point.");
        Throws<ArgumentException>(() => Parse(["--profile-directory", profile]));
        Throws<ArgumentException>(() => Parse(["--profile-directory", Path.Combine(nestedLink, "descendant")]));
        Check(File.ReadAllText(sentinel) == "Do not follow the filesystem link.", "Reparse-point rejection changed the linked target.");
    }

    private static void KeepsDefaultIdentityAndIsolatesProfiles()
    {
        string userIdentity;
        try { userIdentity = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName; }
        catch { userIdentity = Environment.UserName; }
        var previousIdentity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{userIdentity}|{Process.GetCurrentProcess().SessionId}")))[..24];
        Check(BuildIdentity(null) == previousIdentity, "The ordinary user's existing single-instance identity changed.");
        var fixture = NewFixtureDirectory();
        var first = Path.Combine(fixture, "profile-a");
        var second = Path.Combine(fixture, "profile-b");
        var firstIdentity = BuildIdentity(first);
        Check(firstIdentity != previousIdentity && firstIdentity != BuildIdentity(second), "Independent profiles share an instance identity.");
        Check(firstIdentity == BuildIdentity(first.ToUpperInvariant() + Path.DirectorySeparatorChar), "Equivalent Windows profile paths created distinct identities.");
        Check(!Directory.Exists(first) && !Directory.Exists(second), "Calculating identities wrote profile data.");
    }

    private static void InjectedLibrariesStayInsideProfile()
    {
        EnsureApplication();
        var fixture = NewFixtureDirectory();
        var firstRoot = Path.Combine(fixture, "profile-a");
        var secondRoot = Path.Combine(fixture, "profile-b");
        var firstOptions = Parse(["--profile-directory", firstRoot]);
        var secondOptions = Parse(["--profile-directory", secondRoot]);
        var firstStore = new LocalDataStore(Property<string>(firstOptions, "ProfileDirectory"));
        var secondStore = new LocalDataStore(Property<string>(secondOptions, "ProfileDirectory"));
        firstStore.SaveSettings(new DisplaySettings { UiLanguage = "fr" });
        secondStore.SaveSettings(new DisplaySettings { UiLanguage = "ko", TextColor = "#123456" });
        var secondSettings = Path.Combine(secondRoot, "settings.json");
        var beforeSecond = File.ReadAllBytes(secondSettings);
        var firstHymns = new HymnLibraryService(Property<string>(firstOptions, "HymnLibraryDirectory"));
        var secondHymns = new HymnLibraryService(Property<string>(secondOptions, "HymnLibraryDirectory"));
        var hymn = firstHymns.AddOrUpdate(new ProjectionPage
        {
            ContentType = PageContentType.HymnImage, Title = "原样保留的歌篇标题",
            ImageMimeType = "image/png", ImageFileName = "fixture.png",
            ImageData = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRmcAAAAASUVORK5CYII=")
        });
        var window = new MainWindow(EmptyBible.Instance, firstStore, firstStore.LoadSettings(), firstHymns);
        try
        {
            Check(ReferenceEquals(Field<LocalDataStore>(window, "_store"), firstStore) && ReferenceEquals(Field<HymnLibraryService>(window, "_hymnLibrary"), firstHymns),
                "The main entry ignored its explicitly injected store or hymn library.");
            Check(firstStore.LoadSettings().UiLanguage == "fr" && File.Exists(Path.Combine(firstRoot, "settings.json")), "Main did not retain independent profile settings.");
            Check(firstHymns.LoadEntries().Single().Id == hymn.Id && secondHymns.LoadEntries().Count == 0,
                "A hymn from one profile appeared in another profile.");
            Check(File.ReadAllBytes(secondSettings).SequenceEqual(beforeSecond), "Starting one profile modified another profile's settings.");
            Check(new BibleLibrary(firstRoot).RootDirectory == Path.Combine(firstRoot, "bible-library") &&
                  new BibleLibrary(secondRoot).RootDirectory == Path.Combine(secondRoot, "bible-library"), "The managed Bible library escaped its independent profile.");
        }
        finally
        {
            typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
            window.Close();
        }
    }

    private static object Parse(string[] arguments) => InvokeUnwrapped(OptionsType.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static)!, null, [arguments])!;
    private static string BuildIdentity(string? profile) => (string)InvokeUnwrapped(CoordinatorType.GetMethod("BuildIdentity", BindingFlags.NonPublic | BindingFlags.Static)!, null, [profile])!;
    private static T Property<T>(object value, string name) => (T)value.GetType().GetProperty(name)!.GetValue(value)!;
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(value)!;
    private static object? InvokeUnwrapped(MethodInfo method, object? target, object?[] arguments)
    {
        try { return method.Invoke(target, arguments); }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private static void CreateJunction(string link, string target, string fixture)
    {
        var ownedRoot = Path.GetFullPath(fixture) + Path.DirectorySeparatorChar;
        Check(Path.GetFullPath(link).StartsWith(ownedRoot, StringComparison.OrdinalIgnoreCase) &&
              Path.GetFullPath(target).StartsWith(ownedRoot, StringComparison.OrdinalIgnoreCase), "The junction must remain inside its test fixture.");
        Check(link.IndexOfAny(['"', '%', '!']) < 0 && target.IndexOfAny(['"', '%', '!']) < 0, "Unsafe characters in the junction fixture path.");
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"),
            Arguments = $"/d /c mklink /J \"{link}\" \"{target}\"",
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        }) ?? throw new InvalidOperationException("Could not create the junction fixture.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        Check(process.WaitForExit(10000) && process.ExitCode == 0, "Could not create the reparse-point test fixture: " + output + error);
        // Keep fixtures under obj; do not recursively delete or traverse a link.
    }

    private static string NewFixtureDirectory()
    {
        var directory = Path.Combine(FindRoot(), "tests", "ScriptureCompare.App.Tests", "obj", "startup-profiles", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
    private static string RegularDataDirectory() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScriptureCompare");
    private static string RegularHymnDirectory() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "圣经投影", "歌篇库");
    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }
    private static void EnsureApplication()
    {
        if (Application.Current is not null) return;
        var app = new TestApplication();
        app.InitializeComponent();
    }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
