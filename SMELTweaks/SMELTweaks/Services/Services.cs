using System.Management;

namespace SMELTweaks.Services;

public sealed class StateStore
{
    static readonly object Lock = new();
    public static string Dir => Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
    static string FilePath => Path.Combine(Dir, "smel_state.json");
    public Dictionary<string, TweakState> States { get; private set; } = new();

    public static StateStore Load()
    {
        var s = new StateStore();
        try { s.States = JsonSerializer.Deserialize<Dictionary<string, TweakState>>(File.ReadAllText(FilePath)) ?? new(); } catch { }
        return s;
    }
    public TweakState Get(string id) { lock (Lock) { if (!States.TryGetValue(id, out var s)) States[id] = s = new TweakState(); return s; } }
    public bool Has(string id) { lock (Lock) return States.ContainsKey(id); }
    public void Remove(string id) { lock (Lock) States.Remove(id); Save(); }
    public void Save()
    {
        lock (Lock)
            File.WriteAllText(FilePath, JsonSerializer.Serialize(States, new JsonSerializerOptions { WriteIndented = true }));
    }
}

public static class Ctx
{
    public static HardwareInfo Hw = new();
    public static StateStore State = new();
    public static SafetyService Safety = new();
    public static List<ITweak> Tweaks = new();
    public static List<TweakVM> TweakVMs = new();
    public static List<CleanTarget> CleanTargets = new();

    public static async Task RefreshAllAsync() => await Task.WhenAll(TweakVMs.Select(v => v.RefreshAsync()));

    public static async Task RestoreAllAsync()
    {
        int ok = 0, fail = 0;
        foreach (var t in Tweaks.Where(t => State.Has(t.Id)).ToList())
        {
            try { await Task.Run(() => t.Revert(State)); ok++; Logger.Write($"{Loc.Pick(t.Name)}: " + Loc.Pick("restaurado|restored"), LogLevel.Ok); }
            catch (Exception ex) { fail++; Logger.Write($"{Loc.Pick(t.Name)}: {ex.Message}", LogLevel.Error); }
        }
        await RefreshAllAsync();
        Logger.Write(Loc.I.IsEn ? $"Restore finished: {ok} restored, {fail} failed." : $"Restauración terminada: {ok} restaurados, {fail} con error.", fail == 0 ? LogLevel.Ok : LogLevel.Warn);
    }
}

public static class HardwareService
{
    static string Q(string cls, string prop)
    {
        using var s = new ManagementObjectSearcher($"SELECT {prop} FROM {cls}");
        foreach (ManagementObject o in s.Get()) return o[prop]?.ToString() ?? "";
        return "";
    }

    public static HardwareInfo Detect()
    {
        var hw = new HardwareInfo();
        hw.Os = Q("Win32_OperatingSystem", "Caption");
        int.TryParse(Q("Win32_OperatingSystem", "BuildNumber"), out var b); hw.Build = b;
        using (var s = new ManagementObjectSearcher("SELECT Name,NumberOfCores,NumberOfLogicalProcessors FROM Win32_Processor"))
            foreach (ManagementObject o in s.Get())
            {
                hw.Cpu = (o["Name"]?.ToString() ?? "").Trim();
                hw.Cores += Convert.ToInt32(o["NumberOfCores"]);
                hw.Threads += Convert.ToInt32(o["NumberOfLogicalProcessors"]);
            }
        ulong.TryParse(Q("Win32_ComputerSystem", "TotalPhysicalMemory"), out var ram); hw.RamMb = (long)(ram / 1048576);

        using (var s = new ManagementObjectSearcher("SELECT Name,PNPDeviceID FROM Win32_VideoController"))
        {
            int best = -1;
            foreach (ManagementObject o in s.Get())
            {
                var n = o["Name"]?.ToString() ?? "";
                int sc = Regex.IsMatch(n, "NVIDIA|AMD|Radeon", RegexOptions.IgnoreCase) ? 2 : Regex.IsMatch(n, "Intel", RegexOptions.IgnoreCase) ? 1 : 0;
                if (sc > best) { best = sc; hw.Gpu = n; hw.GpuPnp = o["PNPDeviceID"]?.ToString() ?? ""; }
            }
        }
        hw.GpuVendor = Regex.IsMatch(hw.Gpu, "NVIDIA", RegexOptions.IgnoreCase) ? "NVIDIA"
            : Regex.IsMatch(hw.Gpu, "AMD|Radeon", RegexOptions.IgnoreCase) ? "AMD"
            : Regex.IsMatch(hw.Gpu, "Intel", RegexOptions.IgnoreCase) ? "Intel" : "Other";

        using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_Battery")) hw.IsLaptop = s.Get().Count > 0;
        hw.SystemDrive = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";

        try
        {
            var t = Sh.Ps($"(Get-Partition -DriveLetter '{hw.SystemDrive[0]}' | Get-Disk | Get-PhysicalDisk | Select-Object -First 1).MediaType").Trim();
            hw.DiskType = t.Equals("SSD", StringComparison.OrdinalIgnoreCase) ? "SSD" : t.Equals("HDD", StringComparison.OrdinalIgnoreCase) ? "HDD" : "Unknown";
        }
        catch { hw.DiskType = "Unknown"; }

        using (var s = new ManagementObjectSearcher("SELECT SettingID,Index FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled=TRUE"))
            foreach (ManagementObject c in s.Get())
            {
                var guid = c["SettingID"]?.ToString() ?? "";
                var idx = Convert.ToUInt32(c["Index"]);
                using var a = new ManagementObjectSearcher($"SELECT PNPDeviceID,Name FROM Win32_NetworkAdapter WHERE Index={idx}");
                foreach (ManagementObject n in a.Get())
                {
                    var pnp = n["PNPDeviceID"]?.ToString() ?? "";
                    if (!(pnp.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) || pnp.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase))) continue;
                    hw.Nics.Add(new NicInfo(n["Name"]?.ToString() ?? "", guid, pnp, FindClassKey(guid)));
                }
            }
        return hw;
    }

    static string? FindClassKey(string guid)
    {
        const string cls = @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        using var k = Registry.LocalMachine.OpenSubKey(cls.Substring(5));
        if (k == null) return null;
        foreach (var sub in k.GetSubKeyNames().Where(x => x.Length == 4 && x.All(char.IsDigit)))
        {
            using var sk = k.OpenSubKey(sub);
            if (string.Equals(sk?.GetValue("NetCfgInstanceId")?.ToString(), guid, StringComparison.OrdinalIgnoreCase))
                return cls + "\\" + sub;
        }
        return null;
    }

    public static Profile Recommend(HardwareInfo h)
    {
        if (h.IsLaptop || h.RamMb < 8000 || !h.IsSsd) return Profile.Safe;
        return h.RamMb >= 16000 && h.Threads >= 12 ? Profile.Extreme : Profile.Competitive;
    }
}

public sealed class SafetyService
{
    bool _ready;

    public void EnsurePrepared(IEnumerable<ITweak> tweaks)
    {
        if (_ready) return;
        CreateRestorePoint();
        ExportRegistry(tweaks);
        _ready = true;
    }

    public void CreateRestorePoint()
    {
        const string k = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
        var prev = Reg.Get(k, "SystemRestorePointCreationFrequency", out _);
        try
        {
            Reg.Set(k, "SystemRestorePointCreationFrequency", 0, RegistryValueKind.DWord);
            Sh.Ps(@"Enable-ComputerRestore -Drive ""$env:SystemDrive\""; Checkpoint-Computer -Description 'SMEL Tweaks' -RestorePointType MODIFY_SETTINGS");
            Logger.Write(Loc.I.IsEn ? "Restore point created." : "Punto de restauración creado.", LogLevel.Ok);
        }
        finally
        {
            if (prev == null) Reg.Delete(k, "SystemRestorePointCreationFrequency");
            else Reg.Set(k, "SystemRestorePointCreationFrequency", prev, RegistryValueKind.DWord);
        }
    }

    public static string BackupRoot => Path.Combine(StateStore.Dir, "SMEL_Backup");

    void ExportRegistry(IEnumerable<ITweak> tweaks)
    {
        var dir = Path.Combine(BackupRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        Directory.CreateDirectory(dir);
        int i = 0;
        foreach (var key in tweaks.SelectMany(t => t.RegistryKeys).Distinct().Where(Reg.KeyExists))
        {
            var (code, outp) = Sh.Run("reg", $"export \"{key}\" \"{Path.Combine(dir, $"{++i:000}.reg")}\" /y");
            if (code != 0) Logger.Write($"reg export {key}: {outp}", LogLevel.Warn);
        }
        Logger.Write((Loc.I.IsEn ? "Registry backup: " : "Respaldo de registro: ") + dir, LogLevel.Ok);
    }
}

public sealed class CleanTarget
{
    public string Id { get; }
    public string Name { get; }
    public Profile MinProfile { get; }
    readonly Func<IEnumerable<string>> _dirs;
    readonly bool _recycle, _wu;

    public CleanTarget(string id, string name, Profile min, Func<IEnumerable<string>>? dirs = null, bool recycle = false, bool wu = false)
    { Id = id; Name = name; MinProfile = min; _dirs = dirs ?? (() => Array.Empty<string>()); _recycle = recycle; _wu = wu; }

    public bool Exists() => _recycle || _dirs().Any(Directory.Exists);
    public long Measure() => _recycle ? Native.RecycleSize() : _dirs().Where(Directory.Exists).Sum(CleanService.DirSize);

    public long Clean()
    {
        if (_recycle) { var n = Native.RecycleSize(); Native.EmptyRecycle(); return n; }
        var stopped = new List<string>();
        if (_wu)
            foreach (var s in new[] { "wuauserv", "bits" })
                try
                {
                    using var sc = new ServiceController(s);
                    if (sc.Status == ServiceControllerStatus.Running) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); stopped.Add(s); }
                }
                catch { }
        long freed = 0;
        try { foreach (var d in _dirs().Where(Directory.Exists)) freed += CleanService.CleanDir(d); }
        finally
        {
            foreach (var s in stopped) try { using var sc = new ServiceController(s); sc.Start(); } catch { }
        }
        return freed;
    }
}

public static class CleanService
{
       static readonly System.IO.EnumerationOptions Rec = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    public static long DirSize(string p)
    {
        long t = 0;
        try { foreach (var f in new DirectoryInfo(p).EnumerateFiles("*", Rec)) try { t += f.Length; } catch { } } catch { }
        return t;
    }

    public static long CleanDir(string p)
    {
        long freed = 0;
        var d = new DirectoryInfo(p);
        try
        {
            foreach (var f in d.EnumerateFiles("*", Rec))
                try { long l = f.Length; f.IsReadOnly = false; f.Delete(); freed += l; } catch { }
            foreach (var s in d.GetDirectories()) try { s.Delete(true); } catch { }
        }
        catch { }
        return freed;
    }

    public static List<CleanTarget> Build()
    {
        string E(string n) => Environment.GetEnvironmentVariable(n) ?? "";
        var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var l = new List<CleanTarget>
        {
            new("tmp", "Archivos temporales|Temp files", Profile.Safe, () => new[] { E("TEMP"), Path.Combine(win, "Temp") }),
            new("nv", "Caché de shaders NVIDIA|NVIDIA shader cache", Profile.Safe, () => new[] { Path.Combine(la, "NVIDIA", "DXCache"), Path.Combine(la, "NVIDIA", "GLCache"), Path.Combine(pd, "NVIDIA Corporation", "NV_Cache") }),
            new("amd", "Caché de shaders AMD|AMD shader cache", Profile.Safe, () => new[] { Path.Combine(la, "AMD", "DxCache"), Path.Combine(la, "AMD", "DxcCache"), Path.Combine(la, "AMD", "GLCache") }),
            new("dx", "Caché de shaders DirectX|DirectX shader cache", Profile.Safe, () => new[] { Path.Combine(la, "D3DSCache") }),
            new("wu", "Caché de Windows Update|Windows Update cache", Profile.Competitive, () => new[] { Path.Combine(win, "SoftwareDistribution", "Download") }, wu: true),
            new("pf", "Prefetch (Windows lo regenera)|Prefetch (Windows rebuilds it)", Profile.Extreme, () => new[] { Path.Combine(win, "Prefetch") }),
            new("rb", "Papelera de reciclaje|Recycle Bin", Profile.Extreme, recycle: true)
        };
        return l.Where(t => t.Exists()).ToList();
    }
}

public static class Bench
{
    public static BenchResult Measure()
    {
        double sum = 0; const int n = 100;
        for (int i = 0; i < n; i++)
        {
            long t = Stopwatch.GetTimestamp();
            Thread.Sleep(1);
            sum += (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;
        }
        var m = Native.Mem();
        return new BenchResult(sum / n, (m.ullTotalPhys - m.ullAvailPhys) / 1048576.0, Process.GetProcesses().Length);
    }
}

public sealed class OptimizeEngine
{
    static int Rank(ITweak t) => t.Risk switch { Risk.Safe => 0, Risk.Medium => 1, _ => 2 };

    public async Task<OptSummary> RunAsync(Profile prof, IProgress<(double, string)> prog)
    {
        var sum = new OptSummary();
        var todo = Ctx.Tweaks.Where(t => !t.Optional && t.IsCompatible(Ctx.Hw) && Rank(t) <= (int)prof).ToList();
        var clean = Ctx.CleanTargets.Where(c => (int)c.MinProfile <= (int)prof).ToList();
        int total = todo.Count + clean.Count + 3, done = 0;
        void Step(string m) => prog.Report((100.0 * ++done / total, m));

        prog.Report((0, Loc.Pick("Creando punto de restauración y respaldo…|Creating restore point and backup…")));
        await Task.Run(() => Ctx.Safety.EnsurePrepared(Ctx.Tweaks));
        Step(Loc.Pick("Benchmark inicial|Initial benchmark"));
        sum.Before = await Task.Run(Bench.Measure);

        foreach (var t in todo)
        {
            var name = Loc.Pick(t.Name);
            try
            {
                if (t.OneShot)
                {
                    await Task.Run(() => t.Apply(Ctx.State));
                    sum.Applied++; Logger.Write($"{name}: OK", LogLevel.Ok);
                }
                else if (await Task.Run(t.Detect)) { sum.Skipped++; Logger.Write($"{name}: " + Loc.Pick("ya aplicado|already applied")); }
                else
                {
                    await Task.Run(() => t.Apply(Ctx.State));
                    if (await Task.Run(t.Detect))
                    {
                        sum.Applied++; if (t.NeedsReboot) sum.Reboot = true;
                        Logger.Write($"{name}: " + Loc.Pick("aplicado y verificado|applied and verified"), LogLevel.Ok);
                    }
                    else
                    {
                        sum.Failed++;
                        var msg = $"{name}: " + Loc.Pick("el valor no quedó escrito (verificación fallida)|value was not written (verification failed)");
                        sum.Errors.Add(msg); Logger.Write(msg, LogLevel.Error);
                        try { await Task.Run(() => t.Revert(Ctx.State)); } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                sum.Failed++; sum.Errors.Add($"{name}: {ex.Message}"); Logger.Write($"{name}: {ex.Message}", LogLevel.Error);
                try { await Task.Run(() => t.Revert(Ctx.State)); } catch { }
            }
            Step(name);
        }

        foreach (var c in clean)
        {
            var name = Loc.Pick(c.Name);
            try
            {
                long f = await Task.Run(c.Clean);
                sum.FreedBytes += f; Logger.Write($"{name}: {f / 1048576.0:F1} MB", LogLevel.Ok);
            }
            catch (Exception ex) { Logger.Write($"{name}: {ex.Message}", LogLevel.Error); }
            Step(name);
        }

        Step(Loc.Pick("Benchmark final|Final benchmark"));
        sum.After = await Task.Run(Bench.Measure);
        return sum;
    }
}

public static class StartupService
{
    const string RunSuffix = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppSuffix = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static List<StartupItemVM> Load()
    {
        var list = new List<StartupItemVM>();
        foreach (var hive in new[] { "HKCU", "HKLM" })
        {
            var run = hive + "\\" + (hive == "HKLM" ? @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run" : RunSuffix);
            var app = hive + "\\" + AppSuffix;
            foreach (var n in Reg.ValueNames(run))
            {
                var cmd = Reg.Get(run, n, out _)?.ToString() ?? "";
                var b = Reg.Get(app, n, out _) as byte[];
                bool enabled = b == null || b.Length == 0 || (b[0] & 1) == 0;
                list.Add(new StartupItemVM(n, cmd, app, enabled));
            }
        }
        return list;
    }

    public static void SetEnabled(string approvedPath, string name, bool enabled)
    {
        var b = new byte[12];
        b[0] = enabled ? (byte)2 : (byte)3;
        if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
        Reg.Set(approvedPath, name, b, RegistryValueKind.Binary);
    }
}

public static class Theme
{
    public static readonly (string Name, string C1, string C2)[] Presets =
    {
        ("Cian–Violeta", "#22D3EE", "#8B5CF6"), ("Azul eléctrico", "#3B82F6", "#06B6D4"),
        ("Esmeralda", "#10B981", "#22D3EE"), ("Ámbar", "#F59E0B", "#EF4444"), ("Rosa", "#EC4899", "#8B5CF6")
    };

    public static void Apply(int i)
    {
        var p = Presets[Math.Clamp(i, 0, Presets.Length - 1)];
        var r = System.Windows.Application.Current.Resources;
        r["Accent1C"] = System.Windows.Media.ColorConverter.ConvertFromString(p.C1);
        r["Accent2C"] = System.Windows.Media.ColorConverter.ConvertFromString(p.C2);
    }
}
