using System.Windows;

namespace SMELTweaks;

public partial class App : Application
{
    public static AppSettings Settings = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, a) => { Logger.Write(a.Exception.Message, LogLevel.Error); a.Handled = true; };
        Settings = AppSettings.Load();
        Theme.Apply(Settings.Accent);
        Loc.I.SetLang(Settings.English);
        new Views.MainWindow().Show();
    }
}
