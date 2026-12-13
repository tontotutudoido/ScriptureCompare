using System.Windows;

namespace ScriptureCompare.App;

public partial class MainWindow
{
    private DeclarationNotice? _declarationNotice;
    private DeclarationNotice Declaration => _declarationNotice ??= new DeclarationNotice(_settings, _store);

    // Called by real application startup only. Constructing a window for layout
    // or projection checks must not unexpectedly enter a modal first-run flow.
    public void ShowInitialDeclarationIfNeeded()
    {
        if (Declaration.NeedsAcknowledgement) Declaration.Show(this);
    }

    private void DeclarationIcon_Click(object sender, RoutedEventArgs e) => Declaration.Show(this);
}
