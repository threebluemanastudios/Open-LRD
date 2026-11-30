using System;
using System.Configuration;
using System.Data;
using System.Windows;
using OPEN_LRD.PhysicsSim.Headless;

namespace OPEN_LRD
{
    /// <summary>
    /// Interaction logic for App.xaml. Process entry point: <c>--sim &lt;run.json&gt;</c> runs headless
    /// without creating a window; otherwise the main window is shown.
    /// </summary>
    public partial class App : Application
    {
        /// <summary>Process entry point. Headless mode never constructs WPF application or window objects.</summary>
        /// <param name="args">Command-line arguments.</param>
        /// <returns>The process exit code.</returns>
        [STAThread]
        public static int Main(string[] args)
        {
            if (SimEntry.IsSimMode(args))
            {
                return SimEntry.Run(args, AppContext.BaseDirectory, Console.Out, Console.Error);
            }

            App app = new App();
            app.InitializeComponent();
            return app.Run(new MainWindow());
        }
    }

}
