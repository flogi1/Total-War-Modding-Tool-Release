namespace TotalWarModTool.App;

/// <summary>The entry point: the app, or the update mode that replaces the program files.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Nothing else before this decision: the update mode must not touch the settings of the user.
        if (UpdateMode.IsRequested(args))
        {
            return UpdateMode.Run(args);
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
