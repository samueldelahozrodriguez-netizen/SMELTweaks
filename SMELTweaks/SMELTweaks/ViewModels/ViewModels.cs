using System.Windows;
using System.Windows.Threading;

namespace SMELTweaks.ViewModels;

public sealed class TweakVM : ObservableObject
{
    public ITweak T { get; }
    bool _applied, _expanded;

    public TweakVM(ITweak t)
    {
        T = t;
        Compatible = t.IsCompatible(Ctx.Hw);
        ToggleCommand = new AsyncCommand(Toggle, _ => Compatible);
        Loc.I.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
    }

    public bool Compatible { get; }
    public string Name => Loc.Pick(T.Name);
    public string Description => Loc.Pick(T.Description);
    public string Expected => Loc.Pick(T.Expected);
    public string RiskKey => T.Risk.ToString();
    public string RiskText => T.Risk switch { Risk.Safe => Loc.Pick("Seguro|Safe"), Risk.Medium => Loc.Pick("Medio|Medium"), _ => Loc.Pick("Avanzado|Advanced") };
    public bool IsOneShot => T.OneShot;
    public bool NeedsReboot => T.NeedsReboot;
    public string StateText => !Compatible ? Loc.Pick("No compatible con tu hardware|Not compatible with your hardware")
        : T.OneShot ? Loc.Pick("Acción puntual|One-time action")
        : IsApplied ? Loc.Pick("Aplicado|Applied") : Loc.Pick("No aplicado|Not applied");
    public double CardOpacity => Compatible ? 1.0 : 0.45;

    public bool IsApplied { get => _applied; set { if (Set(ref _applied, value)) OnPropertyChanged(nameof(StateText)); } }
    public bool IsExpanded { get => _expanded; set => Set(ref _expanded, value); }
    public ICommand ToggleCommand { get; }

    public async Task RefreshAsync()
    {
        if (!Compatible || T.OneShot) return;
        IsApplied = await Task.Run(() =>
        {
            try { return T.Detect(); }
            catch (Exception ex) { Logger.Write($"{T.Id}: {ex.Message}", LogLevel.Warn); return false; }
        });
    }

    async Task Toggle(object? _)
    {
        var n = Name;
        await Task.Run(() => Ctx.Safety.EnsurePrepared(Ctx.Tweaks));
        if (T.OneShot)
        {
            await Task.Run(() => T.Apply(Ctx.State));
            Logger.Write($"{n}: OK", LogLevel.Ok);
            return;
        }
        bool target = !IsApplied;
        try { await Task.Run(() => { if (target) T.Apply(Ctx.State); else T.Revert(Ctx.State); }); }
        catch (Exception ex) { Logger.Write($"{n}: {ex.Message}", LogLevel.Error); await RefreshAsync(); return; }
        bool now = await Task.Run(T.Detect);
        IsApplied = now;
        if (now == target) Logger.Write($"{n}: " + (target ? Loc.Pick("aplicado y verificado|applied and verified") : Loc.Pick("revertido|reverted")), LogLevel.Ok);
        else Logger.Write($"{n}: " + Loc.Pick("verificación fallida: el valor no cambió|verification failed: value did not change"), LogLevel.Error);
    }
}

public sealed class StartupItemVM : ObservableObject
{
    readonly string _approved;
    bool _on;
    public StartupItemVM(string name, string cmd, string approvedPath, bool enabled)
    {
        Name = name; Command = cmd; _approved = approvedPath; _on = enabled;
        ToggleCommand = new RelayCommand(_ =>
        {
            try { StartupService.SetEnabled(_approved, Name, !_on); IsApplied = !_on; Logger.Write($"{Name}: " + (_on ? "ON" : "OFF"), LogLevel.Ok); }
            catch (Exception ex) { Logger.Write($"{Name}: {ex.Message}", LogLevel.Error); }
        });
    }
    public string Name { get; }
    public string Command { get; }
    public bool IsApplied { get => _on; set => Set(ref _on, value); }
    public ICommand ToggleCommand { get; }
}

public sealed class TweakPageVM : ObservableObject
{
    readonly string _key;
    public TweakPageVM(string key, params Category[] cats)
    {
        _key = key;
        Items = Ctx.TweakVMs.Where(v => cats.Contains(v.T.Category)).ToList();
        if (cats.Contains(Category.Services)) Startup = new ObservableCollection<StartupItemVM>(StartupService.Load());
        Loc.I.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
    }
    public string Title => Loc.I[_key];
    public string Subtitle => Loc.I[_key + "_sub"];
    public string StartupTitle => Loc.I["startup"];
    public List<TweakVM> Items { get; }
    public ObservableCollection<StartupItemVM>? Startup { get; }
    public bool HasStartup => Startup != null;
}

public sealed class DashboardVM : ObservableObject
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    long _pi, _pk, _pu;
    double _cpu, _ram, _disk, _progress;
    bool _running;
    string _status = "", _summary = "";
    Profile _profile;

    public DashboardVM()
    {
        var h = Ctx.Hw;
        Cards = new List<HwCard>
        {
            new("\uE950", "CPU", $"{h.Cpu}\n{h.Cores}C / {h.Threads}T"),
            new("\uE7F4", "GPU", h.Gpu),
            new("\uE964", "RAM", $"{h.RamMb / 1024.0:F0} GB"),
            new("\uEDA2", Loc.Pick("Disco|Disk"), $"{h.SystemDrive}  {h.DiskType}"),
            new("\uE839", Loc.Pick("Red|Network"), h.Nics.Count > 0 ? string.Join("\n", h.Nics.Select(n => n.Name)) : "—"),
            new("\uE770", "Windows", $"{h.Os}\nBuild {h.Build}{(h.IsLaptop ? " · Laptop" : "")}")
        };
        Recommended = HardwareService.Recommend(h);
        _profile = Recommended;
        OptimizeCommand = new AsyncCommand(Optimize, _ => !_running && Ctx.Tweaks.Count > 0);
        _timer.Tick += (_, _) => Tick();
        _timer.Start(); Tick();
        Loc.I.PropertyChanged += (_, _) => { OnPropertyChanged(nameof(Title)); OnPropertyChanged(nameof(Subtitle)); OnPropertyChanged(nameof(RecommendedText)); };
    }

    public List<HwCard> Cards { get; }
    public Profile Recommended { get; }
    public string Title => Loc.I["home"];
    public string Subtitle => Loc.I["home_sub"];
    public string RecommendedText => Loc.I["recommended"] + " " + Loc.I[Recommended switch { Profile.Safe => "p_safe", Profile.Competitive => "p_comp", _ => "p_ext" }];
    public double CpuPct { get => _cpu; set => Set(ref _cpu, value); }
    public double RamPct { get => _ram; set => Set(ref _ram, value); }
    public double DiskPct { get => _disk; set => Set(ref _disk, value); }
    public double Progress { get => _progress; set => Set(ref _progress, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public string Summary { get => _summary; set => Set(ref _summary, value); }
    public bool Running { get => _running; set { if (Set(ref _running, value)) OnPropertyChanged(nameof(CanChoose)); } }
    public bool CanChoose => !_running;
    public bool IsSafe { get => _profile == Profile.Safe; set { if (value) SetProfile(Profile.Safe); } }
    public bool IsComp { get => _profile == Profile.Competitive; set { if (value) SetProfile(Profile.Competitive); } }
    public bool IsExt { get => _profile == Profile.Extreme; set { if (value) SetProfile(Profile.Extreme); } }
    public ICommand OptimizeCommand { get; }

    void SetProfile(Profile p) { _profile = p; OnPropertyChanged(nameof(IsSafe)); OnPropertyChanged(nameof(IsComp)); OnPropertyChanged(nameof(IsExt)); }

    void Tick()
    {
        if (Native.GetSystemTimes(out var i, out var k, out var u))
        {
            long idle = i - _pi, total = (k - _pk) + (u - _pu);
            if (_pk != 0 && total > 0) CpuPct = Math.Clamp(100.0 * (total - idle) / total, 0, 100);
            _pi = i; _pk = k; _pu = u;
        }
        RamPct = Native.Mem().dwMemoryLoad;
        try { var d = new DriveInfo(Ctx.Hw.SystemDrive); DiskPct = 100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize; } catch { }
    }

    async Task Optimize(object? _)
    {
        Running = true; Summary = ""; Progress = 0;
        try
        {
            var prog = new Progress<(double, string)>(p => { Progress = p.Item1; Status = p.Item2; });
            var r = await new OptimizeEngine().RunAsync(_profile, prog);
            await Ctx.RefreshAllAsync();
            Summary = Format(r);
            Status = Loc.Pick("Completado|Completed");
        }
        catch (Exception ex)
        {
            Status = Loc.Pick("Detenido: |Stopped: ") + ex.Message;
            Logger.Write(ex.Message, LogLevel.Error);
        }
        finally { Running = false; }
    }

    static string Format(OptSummary r)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Loc.Pick($"Aplicados: {r.Applied}   Ya aplicados: {r.Skipped}   Fallidos: {r.Failed}|Applied: {r.Applied}   Already applied: {r.Skipped}   Failed: {r.Failed}"));
        sb.AppendLine(Loc.Pick($"Espacio liberado: {r.FreedBytes / 1048576.0:F1} MB|Space freed: {r.FreedBytes / 1048576.0:F1} MB"));
        if (r.Before != null && r.After != null)
        {
            sb.AppendLine(Loc.Pick(
                $"Latencia Sleep(1) de esta app: {r.Before.TimerMs:F2} → {r.After.TimerMs:F2} ms|Sleep(1) latency of this app: {r.Before.TimerMs:F2} → {r.After.TimerMs:F2} ms"));
            sb.AppendLine(Loc.Pick(
                $"RAM en uso: {r.Before.RamUsedMb:F0} → {r.After.RamUsedMb:F0} MB   Procesos: {r.Before.Procs} → {r.After.Procs}|RAM used: {r.Before.RamUsedMb:F0} → {r.After.RamUsedMb:F0} MB   Processes: {r.Before.Procs} → {r.After.Procs}"));
        }
        sb.AppendLine(r.Reboot ? Loc.Pick("Se recomienda reiniciar.|A reboot is recommended.") : Loc.Pick("No hace falta reiniciar.|No reboot needed."));
        foreach (var e in r.Errors) sb.AppendLine("✗ " + e);
        return sb.ToString().TrimEnd();
    }
}

public sealed class CleanItemVM : ObservableObject
{
    bool _sel = true;
    long _size;
    public CleanItemVM(CleanTarget t) { T = t; ToggleCommand = new RelayCommand(_ => IsApplied = !IsApplied); }
    public CleanTarget T { get; }
    public string Name => Loc.Pick(T.Name);
    public bool IsApplied { get => _sel; set => Set(ref _sel, value); }
    public long Size { get => _size; set { if (Set(ref _size, value)) OnPropertyChanged(nameof(SizeText)); } }
    public string SizeText => $"{_size / 1048576.0:F1} MB";
    public ICommand ToggleCommand { get; }
}

public sealed class CleanupVM : ObservableObject
{
    string _result = "";
    public CleanupVM()
    {
        Items = Ctx.CleanTargets.Select(t => new CleanItemVM(t)).ToList();
        AnalyzeCommand = new AsyncCommand(Analyze);
        CleanCommand = new AsyncCommand(Clean);
        Loc.I.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
        _ = Analyze(null);
    }
    public List<CleanItemVM> Items { get; }
    public string Title => Loc.I["cleanup"];
    public string Subtitle => Loc.I["cleanup_sub"];
    public string Result { get => _result; set => Set(ref _result, value); }
    public ICommand AnalyzeCommand { get; }
    public ICommand CleanCommand { get; }

    async Task Analyze(object? _)
    {
        foreach (var i in Items) i.Size = await Task.Run(i.T.Measure);
        Result = Loc.Pick("Recuperable: |Reclaimable: ") + $"{Items.Where(i => i.IsApplied).Sum(i => i.Size) / 1048576.0:F1} MB";
    }

    async Task Clean(object? _)
    {
        long total = 0;
        foreach (var i in Items.Where(i => i.IsApplied))
        {
            try { long f = await Task.Run(i.T.Clean); total += f; Logger.Write($"{i.Name}: {f / 1048576.0:F1} MB", LogLevel.Ok); }
            catch (Exception ex) { Logger.Write($"{i.Name}: {ex.Message}", LogLevel.Error); }
            i.Size = await Task.Run(i.T.Measure);
        }
        Result = Loc.Pick("Liberado: |Freed: ") + $"{total / 1048576.0:F1} MB";
    }
}

public sealed class RestoreVM : ObservableObject
{
    public RestoreVM()
    {
        RestoreAllCommand = new AsyncCommand(async _ => { await Ctx.RestoreAllAsync(); Refresh(); });
        RevertOneCommand = new AsyncCommand(async p =>
        {
            if (p is not TweakVM v) return;
            try
            {
                await Task.Run(() => v.T.Revert(Ctx.State));
                Logger.Write($"{v.Name}: " + Loc.Pick("revertido|reverted"), LogLevel.Ok);
            }
            catch (Exception ex) { Logger.Write($"{v.Name}: {ex.Message}", LogLevel.Error); }
            await v.RefreshAsync();
            Refresh();
        });
        OpenBackupsCommand = new RelayCommand(_ => { Directory.CreateDirectory(SafetyService.BackupRoot); Process.Start("explorer.exe", SafetyService.BackupRoot); });
        OpenSysRestoreCommand = new RelayCommand(_ => Process.Start(new ProcessStartInfo("rstrui.exe") { UseShellExecute = true }));
        CleanTempCommand = new AsyncCommand(async _ =>
        {
            var t = Ctx.CleanTargets.FirstOrDefault(x => x.Id == "tmp")
                ?? new CleanTarget("tmp", "Temp", Profile.Safe, () => new[] { Path.GetTempPath(), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp") });
            long f = await Task.Run(t.Clean);
            TempResult = Loc.Pick("Temporales eliminados: |Temp files deleted: ") + $"{f / 1048576.0:F1} MB";
            Logger.Write(TempResult, LogLevel.Ok);
        });
        RemoveTracesCommand = new AsyncCommand(async _ =>
        {
            var q = Loc.Pick("Esto revierte todos los cambios, borra el estado, los respaldos y los ajustes de SMEL Tweaks, y cierra la app. El .exe no se borra. ¿Continuar?|This reverts all changes, deletes SMEL Tweaks state, backups and settings, and closes the app. The .exe is not deleted. Continue?");
            if (MessageBox.Show(q, "SMEL Tweaks", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            await Ctx.RestoreAllAsync();
            if (Ctx.Tweaks.Any(t => !t.OneShot && Ctx.State.Has(t.Id)))
            {
                Logger.Write(Loc.Pick("Quedan cambios sin revertir; no se borró nada.|Some changes could not be reverted; nothing was deleted."), LogLevel.Error);
                Refresh();
                return;
            }
            await Task.Run(() =>
            {
                var dir = StateStore.Dir;
                foreach (var f in new[] { "smel_state.json", "smel_settings.json" })
                    try { File.Delete(Path.Combine(dir, f)); } catch { }
                try { Directory.Delete(SafetyService.BackupRoot, true); } catch { }
                try { Directory.Delete(Path.Combine(Path.GetTempPath(), ".net", "SMELTweaks"), true); } catch { }
            });
            Application.Current.Shutdown();
        });
        Loc.I.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
        Refresh();
    }

    public ObservableCollection<TweakVM> Changes { get; } = new();
    public string Title => Loc.I["restore"];
    public string Subtitle => Loc.I["restore_sub"];
    public string SavedCount => (Loc.I.IsEn ? "Changes made by SMEL Tweaks: " : "Cambios hechos por SMEL Tweaks: ") + Changes.Count;
    public string EmptyText => Loc.Pick("No hay cambios para revertir.|No changes to revert.");
    public bool HasChanges => Changes.Count > 0;
    public bool IsEmpty => Changes.Count == 0;
    public ICommand RestoreAllCommand { get; }
    public ICommand RevertOneCommand { get; }
    public ICommand OpenBackupsCommand { get; }
    public ICommand OpenSysRestoreCommand { get; }
    public ICommand CleanTempCommand { get; }
    public ICommand RemoveTracesCommand { get; }
    string _tempResult = "";
    public string TempResult { get => _tempResult; set => Set(ref _tempResult, value); }
    public string TempBtn => Loc.Pick("Eliminar todos los temporales|Delete all temp files");
    public string TracesBtn => Loc.Pick("Eliminar todo lo de SMEL Tweaks|Remove everything SMEL Tweaks created");

    public void Refresh()
    {
        Changes.Clear();
        foreach (var v in Ctx.TweakVMs.Where(v => !v.T.OneShot && Ctx.State.Has(v.T.Id))) Changes.Add(v);
        OnPropertyChanged(nameof(SavedCount)); OnPropertyChanged(nameof(HasChanges)); OnPropertyChanged(nameof(IsEmpty));
    }
}

public sealed record AccentOption(int Index, string Name, System.Windows.Media.Brush Brush);

public sealed class SettingsVM : ObservableObject
{
    readonly AppSettings _s;
    public SettingsVM(AppSettings s)
    {
        _s = s;
        Accents = Theme.Presets.Select((p, i) => new AccentOption(i, p.Name,
            new System.Windows.Media.LinearGradientBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(p.C1),
                (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(p.C2), 45))).ToList();
        SetAccentCommand = new RelayCommand(p => { if (p is int i) { Theme.Apply(i); _s.Accent = i; _s.Save(); } });
        CreateRpCommand = new AsyncCommand(async _ => await Task.Run(Ctx.Safety.CreateRestorePoint));
        Loc.I.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
    }
    public string Title => Loc.I["settings"];
    public string Subtitle => Loc.I["settings_sub"];
    public List<AccentOption> Accents { get; }
    public bool IsEs { get => !Loc.I.IsEn; set { if (value) SetLang(false); } }
    public bool IsEn { get => Loc.I.IsEn; set { if (value) SetLang(true); } }
    void SetLang(bool en) { Loc.I.SetLang(en); _s.English = en; _s.Save(); }
    public ICommand SetAccentCommand { get; }
    public ICommand CreateRpCommand { get; }
}

public sealed class MainViewModel : ObservableObject
{
    object? _current;
    bool _loading = true, _logOpen;
    string _loadText = "";
    readonly Dictionary<string, object> _pages = new();

    public MainViewModel()
    {
        NavCommand = new RelayCommand(k => { if (k is string s && _pages.TryGetValue(s, out var p)) { if (p is RestoreVM r) r.Refresh(); Current = p; } });
        RestoreAllCommand = new AsyncCommand(async _ =>
        {
            if (!Ctx.Tweaks.Any()) return;
            var q = Loc.Pick("¿Restaurar todos los tweaks a sus valores originales?|Restore all tweaks to their original values?");
            if (MessageBox.Show(q, "SMEL Tweaks", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                await Ctx.RestoreAllAsync();
        });
        LoadText = Loc.I["loading"];
    }

    public ICommand NavCommand { get; }
    public ICommand RestoreAllCommand { get; }
    public ObservableCollection<LogEntry> Log => Logger.Entries;
    public object? Current { get => _current; set => Set(ref _current, value); }
    public bool Loading { get => _loading; set => Set(ref _loading, value); }
    public bool LogOpen { get => _logOpen; set => Set(ref _logOpen, value); }
    public string LoadText { get => _loadText; set => Set(ref _loadText, value); }

    public async Task InitAsync(AppSettings settings)
    {
        Ctx.State = StateStore.Load();
        Ctx.Safety = new SafetyService();
        Ctx.Hw = await Task.Run(HardwareService.Detect);
        Ctx.Tweaks = await Task.Run(() => TweakCatalog.Build(Ctx.Hw));
        Ctx.CleanTargets = await Task.Run(CleanService.Build);
        Ctx.TweakVMs = Ctx.Tweaks.Select(t => new TweakVM(t)).ToList();
        await Ctx.RefreshAllAsync();

        _pages["home"] = new DashboardVM();
        _pages["input"] = new TweakPageVM("input", Category.Input);
        _pages["power"] = new TweakPageVM("power", Category.Power, Category.Storage);
        _pages["network"] = new TweakPageVM("network", Category.Network);
        _pages["services"] = new TweakPageVM("services", Category.Services);
        _pages["cleanup"] = new CleanupVM();
        _pages["visuals"] = new TweakPageVM("visuals", Category.Visuals);
        _pages["restore"] = new RestoreVM();
        _pages["settings"] = new SettingsVM(settings);
        Current = _pages["home"];
        Loading = false;
        Logger.Write($"{Ctx.Hw.Cpu} | {Ctx.Hw.Gpu} | {Ctx.Hw.RamMb / 1024} GB | {Ctx.Hw.DiskType}");
    }
}
