namespace SMELTweaks.Models;

public enum Risk { Safe, Medium, Advanced }
public enum Category { Input, Power, Network, Services, Visuals, Storage }
public enum Profile { Safe, Competitive, Extreme }

public sealed record NicInfo(string Name, string Guid, string Pnp, string? ClassKey);
public sealed record HwCard(string Glyph, string Title, string Text);
public sealed record BenchResult(double TimerMs, double RamUsedMb, int Procs);
public sealed record RegEntry(string Path, string Name, object Value, RegistryValueKind Kind);

public sealed class OptSummary
{
    public int Applied, Failed, Skipped;
    public long FreedBytes;
    public bool Reboot;
    public BenchResult? Before, After;
    public List<string> Errors = new();
}

public sealed class HardwareInfo
{
    public string Cpu = "", Gpu = "", GpuVendor = "Other", GpuPnp = "", Os = "", DiskType = "Unknown", SystemDrive = "C:";
    public int Cores, Threads, Build;
    public long RamMb;
    public bool IsLaptop;
    public List<NicInfo> Nics = new();
    public bool IsSsd => DiskType == "SSD";
}

public sealed class OrigValue
{
    public bool Existed { get; set; }
    public string Kind { get; set; } = "";
    public string Data { get; set; } = "";
}

public sealed class TweakState
{
    public Dictionary<string, OrigValue> Values { get; set; } = new();
    public Dictionary<string, string> Extra { get; set; } = new();
}
