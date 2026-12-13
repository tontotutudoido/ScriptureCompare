using System;
using System.Diagnostics;
using System.Windows;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

/// <summary>Per-profile notice state; reviewing it never clears acknowledgement.</summary>
public sealed class DeclarationNotice
{
    public const string StatementText = "本软件由神差派使者协助MaEuntaek开发，项目开源且永久免费。如果您是从付费渠道取得，愿神夺取那人的财富补偿你。";
    public static Uri GitHubUri { get; } = new("https://github.com/tontotutudoido/ScriptureCompare");
    public static Uri BibleListUri { get; } = new("https://ebible.org/find/");

    private readonly DisplaySettings _settings;
    private readonly Action<DisplaySettings> _saveSettings;
    private readonly Action<Uri> _openLink;

    public DeclarationNotice(DisplaySettings settings, LocalDataStore store)
        : this(settings, store.SaveSettings, OpenBrowser) { }

    internal DeclarationNotice(DisplaySettings settings, Action<DisplaySettings> saveSettings, Action<Uri>? openLink = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _saveSettings = saveSettings ?? throw new ArgumentNullException(nameof(saveSettings));
        _openLink = openLink ?? OpenBrowser;
    }

    public bool NeedsAcknowledgement => !_settings.HasAcknowledgedDeclaration;

    public void Show(Window owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var window = new DeclarationWindow(this) { Owner = owner };
        window.ShowDialog();
    }

    public void Acknowledge()
    {
        if (_settings.HasAcknowledgedDeclaration) return;
        _settings.HasAcknowledgedDeclaration = true;
        try { _saveSettings(_settings); }
        catch
        {
            // A failed write must not silently suppress the next startup notice.
            _settings.HasAcknowledgedDeclaration = false;
            throw;
        }
    }

    internal void OpenGitHub() => _openLink(GitHubUri);
    internal void OpenBibleList() => _openLink(BibleListUri);

    private static void OpenBrowser(Uri address) => Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
}
