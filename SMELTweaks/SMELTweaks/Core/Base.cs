namespace SMELTweaks.Core;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class RelayCommand : ICommand
{
    readonly Action<object?> _run;
    readonly Func<object?, bool>? _can;
    public RelayCommand(Action<object?> run, Func<object?, bool>? can = null) { _run = run; _can = can; }
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
    public bool CanExecute(object? p) => _can?.Invoke(p) ?? true;
    public void Execute(object? p) => _run(p);
}

public sealed class AsyncCommand : ICommand
{
    readonly Func<object?, Task> _run;
    readonly Func<object?, bool>? _can;
    bool _running;
    public AsyncCommand(Func<object?, Task> run, Func<object?, bool>? can = null) { _run = run; _can = can; }
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
    public bool CanExecute(object? p) => !_running && (_can?.Invoke(p) ?? true);
    public async void Execute(object? p)
    {
        if (_running) return;
        _running = true;
        CommandManager.InvalidateRequerySuggested();
        try { await _run(p); }
        catch (Exception ex) { Logger.Write(ex.Message, LogLevel.Error); }
        finally { _running = false; CommandManager.InvalidateRequerySuggested(); }
    }
}

public enum LogLevel { Info, Ok, Warn, Error }
public sealed record LogEntry(string Time, LogLevel Level, string Message);

public static class Logger
{
    public static ObservableCollection<LogEntry> Entries { get; } = new();
    public static void Write(string msg, LogLevel lvl = LogLevel.Info)
    {
        var e = new LogEntry(DateTime.Now.ToString("HH:mm:ss"), lvl, msg);
        var d = System.Windows.Application.Current?.Dispatcher;
        void Add() { Entries.Add(e); while (Entries.Count > 500) Entries.RemoveAt(0); }
        if (d == null || d.CheckAccess()) Add(); else d.BeginInvoke((Action)Add);
    }
}

public static class Native
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public class MEMORYSTATUSEX
    {
        public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX s);
    [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    public static MEMORYSTATUSEX Mem() { var m = new MEMORYSTATUSEX(); GlobalMemoryStatusEx(m); return m; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);
    public static long RecycleSize()
    {
        var i = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref i) == 0 ? i.i64Size : 0;
    }
    public static void EmptyRecycle() => SHEmptyRecycleBin(IntPtr.Zero, null, 7);
}

public sealed class AppSettings
{
    public int Accent { get; set; }
    public bool English { get; set; }
    static string F => Path.Combine(StateStore.Dir, "smel_settings.json");
    public static AppSettings Load() { try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(F)) ?? new(); } catch { return new(); } }
    public void Save() { try { File.WriteAllText(F, JsonSerializer.Serialize(this)); } catch { } }
}
