using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using ScriptureCompare.App;

internal static class UiLocalizationTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Interface language selection respects saved choice and supported system language", ResolvesLanguage);
        yield return ("All eight interface catalogs retain matching keys and format placeholders", CatalogsHaveCompleteMatchingKeys);
        yield return ("Arabic interface direction leaves explicit content direction and data culture untouched", DirectionDoesNotRewriteContent);
        yield return ("Existing XAML localization bindings update in all eight languages and leave unmarked content untouched", ExistingBindingsUpdate);
    }

    private static void ResolvesLanguage()
    {
        Check(UiText.ResolveLanguage("fr-CA", "ja-JP") == "fr", "Saved language must take priority.");
        Check(UiText.ResolveLanguage(null, "ko-KR") == "ko", "Supported system language was not selected.");
        Check(UiText.ResolveLanguage(null, "de-DE") == "en", "Unsupported system language must use English.");
        Check(UiText.ResolveLanguage("invalid", "ar-SA") == "ar", "An unsupported saved setting must allow a supported system language.");
    }

    private static void CatalogsHaveCompleteMatchingKeys()
    {
        var before = UiText.CurrentLanguage;
        try
        {
            var expected = UiText.GetCatalog("zh");
            Check(expected.Count > 0 && UiText.SupportedLanguages.Count == 8, "All eight catalogs must be embedded.");
            foreach (var language in UiText.SupportedLanguages)
            {
                var catalog = UiText.GetCatalog(language.Id);
                Check(expected.Keys.Order(StringComparer.Ordinal).SequenceEqual(catalog.Keys.Order(StringComparer.Ordinal)),
                    "Missing translated resource keys: " + language.Id);
                foreach (var pair in catalog)
                {
                    Check(!string.IsNullOrWhiteSpace(pair.Value), "Empty interface translation: " + language.Id + ": " + pair.Key);
                    Check(Placeholders(pair.Key).SequenceEqual(Placeholders(pair.Value)),
                        "Format arguments changed in " + language.Id + ": " + pair.Key);
                }
                UiText.SetLanguage(language.Id);
                Check(UiText.F("第 {0} 页", 27).Contains("27", StringComparison.Ordinal), "Formatting lost source value.");
                Check(UiText.T("Unmarked original scripture 约翰福音 3:16") == "Unmarked original scripture 约翰福音 3:16",
                    "Unknown content must not be altered.");
            }
        }
        finally { UiText.SetLanguage(before); }
    }

    private static void DirectionDoesNotRewriteContent()
    {
        var before = UiText.CurrentLanguage;
        var culture = CultureInfo.CurrentCulture.Name;
        var uiCulture = CultureInfo.CurrentUICulture.Name;
        var originalText = "原有经文与歌词 — Existing scripture 3:16";
        var content = new TextBlock { Text = originalText, FlowDirection = FlowDirection.LeftToRight };
        var panel = new StackPanel();
        panel.Children.Add(content);
        try
        {
            UiText.SetLanguage("ar");
            UiText.ApplyDirection(panel);
            Check(panel.FlowDirection == FlowDirection.RightToLeft && content.FlowDirection == FlowDirection.LeftToRight && content.Text == originalText,
                "Arabic interface direction changed explicitly protected content.");
            Check(CultureInfo.CurrentCulture.Name == culture && CultureInfo.CurrentUICulture.Name == uiCulture,
                "Interface choice changed data formatting culture.");
        }
        finally { UiText.SetLanguage(before); }
    }

    private static void ExistingBindingsUpdate()
    {
        var before = UiText.CurrentLanguage;
        try
        {
            UiText.SetLanguage("en");
            var assembly = typeof(UiText).Assembly.GetName().Name;
            var panel = (StackPanel)XamlReader.Parse($$"""
                <StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                            xmlns:local="clr-namespace:ScriptureCompare.App;assembly={{assembly}}">
                  <TextBlock Text="{local:Loc '界面语言 ▾'}" />
                  <TextBlock Text="名称" FlowDirection="LeftToRight" />
                </StackPanel>
                """);
            var marked = (TextBlock)panel.Children[0];
            var source = (TextBlock)panel.Children[1];
            Check(BindingOperations.GetBindingExpression(marked, TextBlock.TextProperty) is not null,
                "A localized XAML property must retain a live binding.");
            foreach (var language in UiText.SupportedLanguages)
            {
                UiText.SetLanguage(language.Id);
                UiText.ApplyDirection(panel);
                TestApplication.DrainBindings();
                Check(marked.Text == UiText.T("界面语言 ▾"), language.Id + ": existing XAML binding did not change.");
                Check(source.Text == "名称" && source.FlowDirection == FlowDirection.LeftToRight,
                    language.Id + ": ordinary content matching a translation key was changed.");
            }
        }
        finally { UiText.SetLanguage(before); }
    }

    private static string[] Placeholders(string text) => Regex.Matches(text, @"(?<!\{)\{([0-9]+)(?:[,:][^}]*)?\}(?!\})")
        .Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal).ToArray();
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
