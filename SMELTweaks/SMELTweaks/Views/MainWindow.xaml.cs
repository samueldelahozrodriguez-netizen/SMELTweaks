using System.Windows;
using System.Windows.Interop;

namespace SMELTweaks.Views;

public partial class MainWindow : Window
{
    readonly MainViewModel _vm = new();

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        Height = Math.Min(760, SystemParameters.WorkArea.Height - 24);
        Width = Math.Min(1180, SystemParameters.WorkArea.Width - 24);
        StateChanged += (_, _) =>
        {
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            MaxBtn.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        };
        Logger.Entries.CollectionChanged += (_, _) => LogScroll.ScrollToEnd();
        Loaded += async (_, _) =>
        {
            try { await _vm.InitAsync(App.Settings); }
            catch (Exception ex) { Logger.Write(ex.ToString(), LogLevel.Error); _vm.LoadText = ex.Message; }
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        int round = 2; // DWMWCP_ROUND (Windows 11)
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int));
    }

    void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Max_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object s, RoutedEventArgs e) => Close();
}
