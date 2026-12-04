using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;

namespace ScriptureCompare.App;

public sealed record UiLanguageOption(string Id, string NativeName);

/// <summary>
/// Translates explicitly marked interface strings only. Scripture, lyrics,
/// filenames, saved names and projection snapshots must never be passed here.
/// Marked XAML labels update through bindings when the selected language changes.
/// Callers refresh their generated UI labels without rebuilding live content.
/// </summary>
public static class UiText
{
    private static readonly IReadOnlyList<UiLanguageOption> Languages = Array.AsReadOnly(new[]
    {
        new UiLanguageOption("ar", "العربية"),
        new UiLanguageOption("zh", "中文"),
        new UiLanguageOption("en", "English"),
        new UiLanguageOption("fr", "Français"),
        new UiLanguageOption("ru", "Русский"),
        new UiLanguageOption("es", "Español"),
        new UiLanguageOption("ja", "日本語"),
        new UiLanguageOption("ko", "한국어")
    });
    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Catalogs = new(LoadCatalogs);

    // Tests and detached windows remain deterministic. The application startup
    // explicitly calls Initialize before creating its first localized window.
    public static string CurrentLanguage { get; private set; } = "zh";
    public static IReadOnlyList<UiLanguageOption> SupportedLanguages => Languages;
    public static bool IsRightToLeft => CurrentLanguage == "ar";

    public static string ResolveLanguage(string? savedLanguage, string? systemLanguage = null)
    {
        return SupportedId(savedLanguage)
            ?? SupportedId(systemLanguage ?? CultureInfo.CurrentUICulture.Name)
            ?? "en";
    }

    public static void Initialize(string? savedLanguage, string? systemLanguage = null) =>
        SetLanguage(ResolveLanguage(savedLanguage, systemLanguage));

    public static void SetLanguage(string language)
    {
        var selected = SupportedId(language)
            ?? throw new ArgumentException("Unsupported interface language.", nameof(language));
        if (CurrentLanguage == selected) return;
        CurrentLanguage = selected;
        UiLanguageBindingSource.Instance.NotifyLanguageChanged();
    }

    public static string T(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (CurrentLanguage == "zh") return source;
        return Catalogs.Value[CurrentLanguage].TryGetValue(source, out var translated) && translated.Length > 0
            ? translated : source;
    }

    public static string F(string sourceTemplate, params object?[] arguments) =>
        string.Format(CultureInfo.InvariantCulture, T(sourceTemplate), arguments);

    public static void ApplyDirection(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.FlowDirection = IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        // Call sites must give scripture/lyrics inputs, image previews and live
        // projection roots their own existing content direction. UI direction
        // must not mirror or reinterpret a saved page's content.
    }

    public static IReadOnlyDictionary<string, string> GetCatalog(string language)
    {
        var id = SupportedId(language) ?? throw new ArgumentException("Unsupported interface language.", nameof(language));
        return Catalogs.Value[id];
    }

    private static string? SupportedId(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return null;
        var neutral = language.Trim().Replace('_', '-').Split('-')[0].ToLowerInvariant();
        return Languages.Any(option => option.Id == neutral) ? neutral : null;
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> LoadCatalogs()
    {
        var assembly = typeof(UiText).Assembly;
        var catalogs = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var language in Languages)
        {
            var baseName = $"ScriptureCompare.App.Localization.{language.Id}.json";
            var resources = assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith("ScriptureCompare.App.Localization.", StringComparison.Ordinal) &&
                               name.EndsWith($".{language.Id}.json", StringComparison.Ordinal))
                .OrderBy(name => name == baseName ? 1 : 0)
                .ThenBy(name => name, StringComparer.Ordinal).ToArray();
            if (!resources.Contains(baseName, StringComparer.Ordinal))
                throw new InvalidDataException($"Missing interface resource: {language.Id}.");
            var strings = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in resources)
            {
                using var stream = assembly.GetManifestResourceStream(name)
                    ?? throw new InvalidDataException($"Missing interface resource: {name}.");
                var module = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
                    ?? throw new InvalidDataException($"Invalid interface resource: {name}.");
                foreach (var pair in module) strings[pair.Key] = pair.Value;
            }
            catalogs.Add(language.Id, new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(strings));
        }
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>(catalogs);
    }
}

// WPF's binding engine uses weak property-change subscriptions. The shared
// source contains only the language value and does not retain application windows.
internal sealed class UiLanguageBindingSource : INotifyPropertyChanged
{
    internal static UiLanguageBindingSource Instance { get; } = new();

    private UiLanguageBindingSource() { }

    public string Language => UiText.CurrentLanguage;

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void NotifyLanguageChanged() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
}

internal sealed class UiTranslationConverter : IValueConverter
{
    internal static UiTranslationConverter Instance { get; } = new();

    private UiTranslationConverter() { }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        UiText.T((string)parameter);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

[MarkupExtensionReturnType(typeof(object))]
public sealed class LocExtension : MarkupExtension
{
    public LocExtension() { }
    public LocExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        // Keep the arbitrary translation key out of a Binding.Path. Keys may
        // contain punctuation interpreted specially by WPF's property-path parser.
        var binding = new Binding(nameof(UiLanguageBindingSource.Language))
        {
            Source = UiLanguageBindingSource.Instance,
            Mode = BindingMode.OneWay,
            Converter = UiTranslationConverter.Instance,
            ConverterParameter = Key
        };
        return binding.ProvideValue(serviceProvider);
    }
}
