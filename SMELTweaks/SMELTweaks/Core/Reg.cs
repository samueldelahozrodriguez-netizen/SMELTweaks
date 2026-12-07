namespace SMELTweaks.Core;

public static class Reg
{
    static RegistryKey Root(string p, out string sub)
    {
        int i = p.IndexOf('\\');
        sub = p[(i + 1)..];
        var hive = p[..i] switch
        {
            "HKLM" => RegistryHive.LocalMachine,
            "HKCU" => RegistryHive.CurrentUser,
            _ => throw new ArgumentException("Hive no soportado: " + p)
        };
        return RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
    }

    public static bool KeyExists(string p) { using var r = Root(p, out var s); using var k = r.OpenSubKey(s); return k != null; }
    public static string[] ValueNames(string p) { using var r = Root(p, out var s); using var k = r.OpenSubKey(s); return k?.GetValueNames() ?? Array.Empty<string>(); }

    public static object? Get(string p, string n, out RegistryValueKind kind)
    {
        kind = RegistryValueKind.None;
        using var r = Root(p, out var s);
        using var k = r.OpenSubKey(s);
        if (k == null) return null;
        var v = k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (v == null) return null;
        kind = k.GetValueKind(n);
        return v;
    }

    public static void Set(string p, string n, object v, RegistryValueKind kind)
    {
        using var r = Root(p, out var s);
        using var k = r.CreateSubKey(s, true);
        k.SetValue(n, v, kind);
    }

    public static void Delete(string p, string n)
    {
        using var r = Root(p, out var s);
        using var k = r.OpenSubKey(s, true);
        k?.DeleteValue(n, false);
    }

    public static bool Equal(object? cur, object want, RegistryValueKind kind)
    {
        if (cur == null) return false;
        try
        {
            return kind switch
            {
                RegistryValueKind.DWord => Convert.ToInt32(cur) == Convert.ToInt32(want),
                RegistryValueKind.Binary => ((byte[])cur).SequenceEqual((byte[])want),
                RegistryValueKind.MultiString => ((string[])cur).SequenceEqual((string[])want),
                _ => string.Equals(cur.ToString(), want.ToString(), StringComparison.OrdinalIgnoreCase)
            };
        }
        catch { return false; }
    }

    static string Ser(object v, RegistryValueKind k) => k switch
    {
        RegistryValueKind.Binary => Convert.ToBase64String((byte[])v),
        RegistryValueKind.MultiString => string.Join("\n", (string[])v),
        RegistryValueKind.DWord => Convert.ToInt32(v).ToString(),
        _ => v.ToString() ?? ""
    };

    static object De(string d, RegistryValueKind k) => k switch
    {
        RegistryValueKind.Binary => Convert.FromBase64String(d),
        RegistryValueKind.MultiString => d.Split('\n'),
        RegistryValueKind.DWord => int.Parse(d),
        _ => d
    };

    public static OrigValue Capture(string p, string n)
    {
        var v = Get(p, n, out var k);
        if (v == null) return new OrigValue();
        return new OrigValue { Existed = true, Kind = k.ToString(), Data = Ser(v, k) };
    }

    public static void Restore(string p, string n, OrigValue o)
    {
        if (!o.Existed) { Delete(p, n); return; }
        var k = Enum.Parse<RegistryValueKind>(o.Kind);
        Set(p, n, De(o.Data, k), k);
    }
}

public static class Sh
{
    public static (int code, string output) Run(string file, string args, int timeoutMs = 120000)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(true); } catch { }
                        throw new System.TimeoutException($"Timeout: {file} {args}");
        }
        return (p.ExitCode, (o.Result + e.Result).Trim());
    }

    public static string Ok(string file, string args)
    {
        var (c, o) = Run(file, args);
        if (c != 0) throw new InvalidOperationException($"{file} {args} -> código {c}: {o}");
        return o;
    }

    public static string Ps(string script)
    {
        var enc = Convert.ToBase64String(Encoding.Unicode.GetBytes("$ErrorActionPreference='Stop';" + script));
        var (c, o) = Run("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {enc}");
        if (c != 0) throw new InvalidOperationException("PowerShell: " + o);
        return o;
    }
}

public static class Pwr
{
    public static (int ac, int dc) Get(string sub, string set)
    {
        var o = Sh.Ok("powercfg", $"/q SCHEME_CURRENT {sub} {set}");
        var m = Regex.Matches(o, @"0x[0-9a-fA-F]{8}");
        if (m.Count < 2) throw new InvalidOperationException("powercfg: no se pudo leer " + set);
        return ((int)Convert.ToUInt32(m[^2].Value, 16), (int)Convert.ToUInt32(m[^1].Value, 16));
    }

    public static void Set(string sub, string set, int ac, int dc)
    {
        Sh.Ok("powercfg", $"/setacvalueindex SCHEME_CURRENT {sub} {set} {ac}");
        Sh.Ok("powercfg", $"/setdcvalueindex SCHEME_CURRENT {sub} {set} {dc}");
        Sh.Ok("powercfg", "/setactive SCHEME_CURRENT");
    }
}
