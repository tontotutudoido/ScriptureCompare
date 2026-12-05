using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Xml.Linq;

// Load the production WPF resources, but never run its queued application
// startup when an offscreen test drains the dispatcher. Real startup can read
// the regular profile, acquire its instance identity, and open review dialogs.
internal sealed class TestApplication : Application
{
    private bool _resourcesLoaded;

    public TestApplication()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // This is an independent test application. Never create the production
        // App or execute its startup, profile, singleton or dialog workflow.
    }

    public void InitializeComponent()
    {
        if (_resourcesLoaded) return;
        var source = Path.Combine(FindRoot(), "src", "ScriptureCompare.App", "App.xaml");
        try
        {
            var document = XDocument.Load(source);
            var application = document.Root ?? throw new InvalidDataException("App.xaml has no root element.");
            var presentation = application.Name.Namespace;
            var resources = application.Element(presentation + "Application.Resources")
                ?? throw new InvalidDataException("App.xaml has no Application.Resources element.");
            // Preserve the actual styles, brush definitions and namespace
            // declarations without loading the production Application BAML root.
            var dictionary = new XElement(presentation + "ResourceDictionary",
                application.Attributes().Where(attribute => attribute.IsNamespaceDeclaration)
                    .Select(attribute => new XAttribute(attribute)),
                // App resources may be inline or an explicit merged dictionary.
                (resources.Element(presentation + "ResourceDictionary") ?? resources)
                    .Elements().Select(element => new XElement(element)));
            var context = new ParserContext { BaseUri = new Uri(source, UriKind.Absolute) };
            Resources = XamlReader.Parse(dictionary.ToString(SaveOptions.DisableFormatting), context) as ResourceDictionary
                ?? throw new InvalidDataException("App.xaml resources did not produce a ResourceDictionary.");
            _resourcesLoaded = true;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("The resources-only test application could not load " + source +
                ". Product startup was not executed.", exception);
        }
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Could not locate the test workspace above the test executable.");
    }

    internal static void DrainBindings()
    {
        // Process pending binding notifications rather than running an open
        // DispatcherFrame through arbitrary background application work.
        Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.DataBind,
            CancellationToken.None, TimeSpan.FromSeconds(2));
    }
}
