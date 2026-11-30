using System.Windows;

namespace VehicleForge.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            VehicleForge.Formats.Rage.DoctorBridge.Register();
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (_, e) =>
            {
                MessageBox.Show(
                    $"Unexpected error: {e.Exception.Message}", "VehicleForge",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };

            // Optional startup argument: open a model straight away.
            string? initialPath = null;
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] is "--open" or "-o" && i + 1 < args.Length)
                {
                    initialPath = args[i + 1];
                }
                else if (args[i].StartsWith("--open=", StringComparison.Ordinal))
                {
                    initialPath = args[i]["--open=".Length..];
                }
            }

            var window = new MainWindow(initialPath);
            app.Run(window);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"VehicleForge failed to start: {ex.Message}\n\nIs the WebView2 runtime installed?",
                "VehicleForge", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
