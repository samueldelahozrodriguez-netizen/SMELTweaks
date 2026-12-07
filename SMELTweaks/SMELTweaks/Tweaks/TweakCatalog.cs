using System.Management;

namespace SMELTweaks.Tweaks;

public static class TweakCatalog
{
    const string SP = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    const string GCS = @"HKCU\System\GameConfigStore";
    const string GB = @"HKCU\Software\Microsoft\GameBar";
    const string SVC = @"HKLM\SYSTEM\CurrentControlSet\Services\";
    const string ADV = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    const string PWRK = @"HKLM\SYSTEM\CurrentControlSet\Control\Power";

    static RegEntry D(string p, string n, int v) => new(p, n, v, RegistryValueKind.DWord);
    static RegEntry S(string p, string n, string v) => new(p, n, v, RegistryValueKind.String);

    static List<RegEntry> SvcStart(params string[] names) =>
        names.Where(n => Reg.KeyExists(SVC + n)).Select(n => D(SVC + n, "Start", 4)).ToList();

    static void StopSvc(IEnumerable<string> names)
    {
        foreach (var n in names)
            try
            {
                using var sc = new ServiceController(n);
                if (sc.Status == ServiceControllerStatus.Running) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8)); }
            }
            catch { }
    }

    static void StartIfAuto(IEnumerable<string> names)
    {
        foreach (var n in names)
            try
            {
                if (Reg.Get(SVC + n, "Start", out _) is int s && s == 2)
                {
                    using var sc = new ServiceController(n);
                    if (sc.Status == ServiceControllerStatus.Stopped) sc.Start();
                }
            }
            catch { }
    }

    static void SetAutoPagefile(bool on)
    {
        using var s = new ManagementObjectSearcher("SELECT * FROM Win32_ComputerSystem");
        foreach (ManagementObject o in s.Get()) { o["AutomaticManagedPagefile"] = on; o.Put(); }
    }

    static bool ModernGpu(HardwareInfo h) =>
        h.Build >= 19041 && (
            (h.GpuVendor == "NVIDIA" && Regex.IsMatch(h.Gpu, @"RTX|GTX\s?(16|10)\d\d", RegexOptions.IgnoreCase)) ||
            (h.GpuVendor == "AMD" && Regex.IsMatch(h.Gpu, @"RX\s?(5[5-9]\d\d|[679]\d{3})", RegexOptions.IgnoreCase)));

    static CommandTweak PowerCfg(string id, string name, string desc, string exp, string sub, string set, int val, Func<HardwareInfo, bool>? compat = null) =>
        new(id, name, desc, exp, Risk.Medium, Category.Power,
            detect: () => { var (ac, dc) = Pwr.Get(sub, set); return ac == val && dc == val; },
            apply: ts => { var (ac, dc) = Pwr.Get(sub, set); ts.Extra["ac"] = ac.ToString(); ts.Extra["dc"] = dc.ToString(); Pwr.Set(sub, set, val, val); },
            revert: ts => Pwr.Set(sub, set, int.Parse(ts.Extra["ac"]), int.Parse(ts.Extra["dc"])))
        { Compat = compat };

    static string ActiveScheme() => Sh.Ok("powercfg", "/getactivescheme");

    public static List<ITweak> Build(HardwareInfo hw)
    {
        var l = new List<ITweak>();
        const string UltGuid = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        var guidRx = new Regex(@"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");

        // ───────── INPUT LAG ─────────
        const string MouseK = @"HKCU\Control Panel\Mouse";
        l.Add(new RegistryTweak("input.mouse_accel", "Aceleración del mouse off|Mouse acceleration off",
            "Desactiva «Mejorar precisión del puntero»: el movimiento del cursor pasa a ser proporcional al movimiento físico.|Disables 'Enhance pointer precision' so cursor movement is proportional to physical movement.",
            "Puntería más consistente. No cambia la latencia.|More consistent aim. Does not change latency.",
            Risk.Safe, Category.Input,
            new[] { S(MouseK, "MouseSpeed", "0"), S(MouseK, "MouseThreshold1", "0"), S(MouseK, "MouseThreshold2", "0") })
        { NeedsReboot = true });

        l.Add(new RegistryTweak("input.mouse_queue", "Cola de datos del mouse (20)|Mouse data queue (20)",
            "Baja MouseDataQueueSize de 100 a 20 en mouclass. Efecto pequeño y difícil de medir; con mouse de 8 kHz podría perder eventos.|Lowers MouseDataQueueSize from 100 to 20 in mouclass. Small, hard-to-measure effect; may drop events with 8 kHz mice.",
            "Cambio mínimo. Prueba con tu mouse.|Minor change. Test with your mouse.",
            Risk.Advanced, Category.Input,
            new[] { D(SVC + @"mouclass\Parameters", "MouseDataQueueSize", 20) })
        { NeedsReboot = true });

        l.Add(new RegistryTweak("input.kbd_queue", "Cola de datos del teclado (20)|Keyboard data queue (20)",
            "Baja KeyboardDataQueueSize de 100 a 20 en kbdclass. Efecto pequeño y difícil de medir.|Lowers KeyboardDataQueueSize from 100 to 20 in kbdclass. Small, hard-to-measure effect.",
            "Cambio mínimo. Prueba con tu teclado.|Minor change. Test with your keyboard.",
            Risk.Advanced, Category.Input,
            new[] { D(SVC + @"kbdclass\Parameters", "KeyboardDataQueueSize", 20) })
        { NeedsReboot = true });

        l.Add(new RegistryTweak("input.timer_res", "Resolución de timer global|Global timer resolution",
            "GlobalTimerResolutionRequests=1: en Windows 10 2004+ y 11 restaura la resolución de timer a nivel sistema cuando un programa la solicita.|GlobalTimerResolutionRequests=1: on Windows 10 2004+/11 restores system-wide timer resolution when a program requests it.",
            "Timer más estable en juegos que piden 1 ms. Puede subir algo el consumo en reposo.|More stable timer in games that request 1 ms. May slightly raise idle power.",
            Risk.Medium, Category.Input,
            new[] { D(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests", 1) })
        { NeedsReboot = true, Compat = h => h.Build >= 19041 });

        l.Add(new RegistryTweak("input.mmcss", "MMCSS para juegos|MMCSS for games",
            "SystemResponsiveness=0 y, para la tarea Games: GPU Priority 8, Priority 6, Scheduling Category High, SFIO Priority High.|SystemResponsiveness=0 and, for the Games task: GPU Priority 8, Priority 6, Scheduling Category High, SFIO Priority High.",
            "Más prioridad de CPU/GPU para juegos con carga en segundo plano. Efecto variable.|More CPU/GPU priority for games under background load. Effect varies.",
            Risk.Medium, Category.Input,
            new[]
            {
                D(SP, "SystemResponsiveness", 0),
                D(SP + @"\Tasks\Games", "GPU Priority", 8), D(SP + @"\Tasks\Games", "Priority", 6),
                S(SP + @"\Tasks\Games", "Scheduling Category", "High"), S(SP + @"\Tasks\Games", "SFIO Priority", "High")
            }));

        l.Add(new RegistryTweak("input.game_mode", "Game Mode activado|Game Mode on",
            "Activa Game Mode: Windows limita tareas de fondo y actualizaciones de drivers mientras juegas.|Enables Game Mode: Windows limits background tasks and driver updates while gaming.",
            "Menos interrupciones de fondo durante el juego.|Fewer background interruptions while gaming.",
            Risk.Safe, Category.Input,
            new[] { D(GB, "AutoGameModeEnabled", 1), D(GB, "AllowAutoGameMode", 1) }));

        l.Add(new RegistryTweak("input.game_dvr", "Game DVR off|Game DVR off",
            "Desactiva la captura en segundo plano de Xbox Game DVR.|Disables Xbox Game DVR background capture.",
            "Menos carga de captura en segundo plano. Sin clips automáticos.|Less background capture load. No automatic clips.",
            Risk.Safe, Category.Input,
            new[]
            {
                D(GCS, "GameDVR_Enabled", 0),
                D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0),
                D(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0)
            }));

        l.Add(new RegistryTweak("input.game_bar", "Game Bar off|Game Bar off",
            "Desactiva el panel de inicio y el acceso por mando de Xbox Game Bar.|Disables the Xbox Game Bar startup panel and controller shortcut.",
            "Evita que el overlay se abra. Sin efecto medible en FPS.|Stops the overlay from opening. No measurable FPS effect.",
            Risk.Safe, Category.Input,
            new[] { D(GB, "UseNexusForGameBarEnabled", 0), D(GB, "ShowStartupPanel", 0) }));

        l.Add(new RegistryTweak("input.fso", "Optimizaciones de pantalla completa off|Fullscreen optimizations off",
            "Fuerza el modo exclusivo clásico en pantalla completa para todos los juegos.|Forces classic exclusive fullscreen for all games.",
            "Menos capas de composición en algunos juegos. Puede no cambiar nada en otros.|Fewer composition layers in some games. May do nothing in others.",
            Risk.Medium, Category.Input,
            new[]
            {
                D(GCS, "GameDVR_FSEBehaviorMode", 2), D(GCS, "GameDVR_HonorUserFSEBehaviorMode", 1),
                D(GCS, "GameDVR_FSEBehavior", 2), D(GCS, "GameDVR_DXGIHonorFSEWindowsCompatible", 1)
            }));

        l.Add(new RegistryTweak("input.hags", "HAGS (programación de GPU por hardware)|HAGS (hardware GPU scheduling)",
            "Activa HwSchMode=2. Solo se ofrece en GPU NVIDIA GTX 10/16/RTX y AMD RX 5500+ con Windows 10 2004+. Puede mejorar o empeorar según juego y driver.|Sets HwSchMode=2. Only offered on NVIDIA GTX 10/16/RTX and AMD RX 5500+ with Windows 10 2004+. May help or hurt depending on game and driver.",
            "Resultado variable: prueba tus juegos antes y después.|Results vary: test your games before and after.",
            Risk.Medium, Category.Input,
            new[] { D(@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2) })
        { NeedsReboot = true, Compat = ModernGpu });

        string msiSub = @"\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";
        var gpuMsi = string.IsNullOrEmpty(hw.GpuPnp) ? new List<RegEntry>() : new List<RegEntry> { D(@"HKLM\SYSTEM\CurrentControlSet\Enum\" + hw.GpuPnp + msiSub, "MSISupported", 1) };
        gpuMsi = gpuMsi.Where(e => Reg.KeyExists(e.Path)).ToList();
        l.Add(new RegistryTweak("input.msi_gpu", "Modo MSI para la GPU|MSI mode for GPU",
            "Activa interrupciones por mensaje (MSI) en la GPU. Solo se ofrece si el dispositivo ya expone la clave MSI.|Enables message-signaled interrupts (MSI) on the GPU. Only offered if the device already exposes the MSI key.",
            "Posible reducción de latencia de interrupciones. Si el driver falla, revierte.|Possible lower interrupt latency. If the driver misbehaves, revert.",
            Risk.Advanced, Category.Input, gpuMsi)
        { NeedsReboot = true, Compat = _ => gpuMsi.Count > 0 });

        var nicMsi = hw.Nics.Where(n => n.Pnp.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase))
            .Select(n => D(@"HKLM\SYSTEM\CurrentControlSet\Enum\" + n.Pnp + msiSub, "MSISupported", 1))
            .Where(e => Reg.KeyExists(e.Path)).ToList();
        l.Add(new RegistryTweak("input.msi_nic", "Modo MSI para la tarjeta de red|MSI mode for network card",
            "Activa MSI en la NIC PCI. Solo se ofrece si el dispositivo ya expone la clave MSI.|Enables MSI on the PCI NIC. Only offered if the device already exposes the MSI key.",
            "Posible reducción de latencia de interrupciones de red. Si pierdes conexión, revierte.|Possible lower network interrupt latency. If you lose connection, revert.",
            Risk.Advanced, Category.Input, nicMsi)
        { NeedsReboot = true, Compat = _ => nicMsi.Count > 0 });

        // ───────── CPU Y ENERGÍA ─────────
        l.Add(new CommandTweak("power.ultimate", "Plan Ultimate Performance|Ultimate Performance plan",
            "Activa el plan Ultimate Performance (lo crea si no existe). No se ofrece en portátiles.|Activates the Ultimate Performance plan (creates it if missing). Not offered on laptops.",
            "Menos latencia al subir frecuencia de CPU. Mayor consumo y temperatura en reposo.|Less latency when CPU ramps up. Higher idle power and heat.",
            Risk.Medium, Category.Power,
            detect: () => ActiveScheme().Contains(UltGuid, StringComparison.OrdinalIgnoreCase),
            apply: ts =>
            {
                ts.Extra["scheme"] = guidRx.Match(ActiveScheme()).Value;
                Sh.Run("powercfg", $"-duplicatescheme {UltGuid} {UltGuid}");
                Sh.Ok("powercfg", $"/setactive {UltGuid}");
            },
            revert: ts => Sh.Ok("powercfg", $"/setactive {ts.Extra["scheme"]}"))
        { Compat = h => !h.IsLaptop });

        const string SubProc = "54533251-82be-4824-96c1-47b60b740d00";
        l.Add(PowerCfg("power.core_parking", "Core parking off|Core parking off",
            "Mantiene todos los núcleos activos (mínimo de núcleos en 100 %) en el plan actual.|Keeps all cores active (minimum cores at 100%) on the current plan.",
            "Menos latencia al despertar núcleos. Mayor consumo en reposo.|Less latency waking cores. Higher idle power.",
            SubProc, "0cc5b647-c1df-4637-891a-dec35c318583", 100, h => !h.IsLaptop));

        l.Add(new RegistryTweak("power.throttling", "PowerThrottling off|PowerThrottling off",
            "Impide que Windows limite la frecuencia de procesos en segundo plano por ahorro de energía.|Prevents Windows from throttling background processes for power saving.",
            "Rendimiento más estable de procesos de juego/streaming en segundo plano.|More stable performance for background game/streaming processes.",
            Risk.Medium, Category.Power,
            new[] { D(PWRK + @"\PowerThrottling", "PowerThrottlingOff", 1) })
        { NeedsReboot = true, Compat = h => !h.IsLaptop && h.Build >= 16299 });

        l.Add(PowerCfg("power.usb_suspend", "USB selective suspend off|USB selective suspend off",
            "Evita que Windows apague puertos USB por inactividad.|Stops Windows from powering down USB ports when idle.",
            "Evita micro-cortes o reconexiones de mouse/teclado/mando.|Avoids micro-dropouts or reconnects of mouse/keyboard/controller.",
            "2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", 0));

        l.Add(PowerCfg("power.pcie_aspm", "PCIe link state off|PCIe link state off",
            "Desactiva el ahorro de energía del enlace PCIe (ASPM) en el plan actual.|Disables PCIe link power saving (ASPM) on the current plan.",
            "Evita latencia al despertar GPU/NVMe/NIC. Más consumo en reposo.|Avoids wake latency on GPU/NVMe/NIC. More idle power.",
            "501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5", 0));

        l.Add(new RegistryTweak("power.prio_sep", "Win32PrioritySeparation = 38|Win32PrioritySeparation = 38",
            "Valor 0x26: quantum corto, longitud fija y más prioridad al programa en primer plano.|Value 0x26: short quantum, fixed length, higher foreground priority.",
            "El juego en primer plano recibe CPU antes que procesos de fondo.|Foreground game gets CPU before background processes.",
            Risk.Medium, Category.Power,
            new[] { D(@"HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 38) }));

        // ───────── RED ─────────
        var nagle = new List<RegEntry>();
        foreach (var n in hw.Nics)
        {
            var p = @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + n.Guid;
            nagle.Add(D(p, "TcpAckFrequency", 1)); nagle.Add(D(p, "TCPNoDelay", 1));
        }
        l.Add(new RegistryTweak("net.nagle", "TcpAckFrequency y TCPNoDelay|TcpAckFrequency & TCPNoDelay",
            "Desactiva Nagle y el ACK retardado en tus adaptadores activos. Solo afecta tráfico TCP (no UDP).|Disables Nagle and delayed ACK on your active adapters. Only affects TCP traffic (not UDP).",
            "Puede bajar latencia en juegos TCP. En juegos UDP no cambia nada.|May lower latency in TCP games. No change in UDP games.",
            Risk.Medium, Category.Network, nagle)
        { NeedsReboot = true, Compat = _ => nagle.Count > 0 });

        l.Add(new RegistryTweak("net.throttle", "Network throttling off|Network throttling off",
            "NetworkThrottlingIndex=0xFFFFFFFF: quita el límite de paquetes/s del planificador multimedia.|NetworkThrottlingIndex=0xFFFFFFFF: removes the multimedia scheduler packet-rate limit.",
            "Evita limitación de red mientras hay multimedia. Efecto pequeño.|Avoids network limiting during multimedia. Small effect.",
            Risk.Medium, Category.Network,
            new[] { D(SP, "NetworkThrottlingIndex", -1) }));

        l.Add(new CommandTweak("net.autotune", "Autotuning de TCP en normal|TCP autotuning normal",
            "Fija el autotuning de ventana de recepción en Normal (valor recomendado) por si otro programa lo limitó.|Sets receive window autotuning to Normal (recommended) in case another tool restricted it.",
            "Sin cambio si ya estaba en Normal. Restaura throughput correcto.|No change if already Normal. Restores proper throughput.",
            Risk.Safe, Category.Network,
            detect: () => Sh.Ps("(Get-NetTCPSetting -SettingName Internet).AutoTuningLevelLocal").Trim().Equals("Normal", StringComparison.OrdinalIgnoreCase),
            apply: ts =>
            {
                ts.Extra["lvl"] = Sh.Ps("(Get-NetTCPSetting -SettingName Internet).AutoTuningLevelLocal").Trim();
                Sh.Ps("Set-NetTCPSetting -SettingName Internet -AutoTuningLevelLocal Normal");
            },
            revert: ts => Sh.Ps($"Set-NetTCPSetting -SettingName Internet -AutoTuningLevelLocal {ts.Extra["lvl"]}")));

        l.Add(new CommandTweak("net.flushdns", "Vaciar caché DNS|Flush DNS cache",
            "Ejecuta ipconfig /flushdns. Acción puntual, no se revierte.|Runs ipconfig /flushdns. One-time action, not reversible.",
            "Corrige resoluciones DNS viejas. No cambia la latencia de juego.|Fixes stale DNS entries. Does not change game latency.",
            Risk.Safe, Category.Network,
            detect: () => false,
            apply: _ => Sh.Ok("ipconfig", "/flushdns"),
            revert: _ => { })
        { OneShot = true });

        var nicPwr = hw.Nics.Where(n => n.ClassKey != null).Select(n => D(n.ClassKey!, "PnPCapabilities", 24)).ToList();
        l.Add(new RegistryTweak("net.nic_power", "Ahorro de energía de la NIC off|NIC power saving off",
            "PnPCapabilities=24: impide que Windows apague el adaptador de red para ahorrar energía.|PnPCapabilities=24: stops Windows from powering off the network adapter to save energy.",
            "Evita desconexiones o latencia al despertar el adaptador.|Avoids drops or wake latency on the adapter.",
            Risk.Medium, Category.Network, nicPwr)
        { NeedsReboot = true, Compat = _ => nicPwr.Count > 0 });

        // ───────── SERVICIOS Y ARRANQUE ─────────
        var telSvc = new[] { "DiagTrack", "dmwappushservice" };
        var telEntries = SvcStart(telSvc);
        telEntries.Add(D(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0));
        l.Add(new RegistryTweak("svc.telemetry", "Telemetría off|Telemetry off",
            "Desactiva DiagTrack y dmwappushservice y fija AllowTelemetry=0 (en Home/Pro Windows lo trata como nivel básico). Windows Update sigue funcionando.|Disables DiagTrack and dmwappushservice and sets AllowTelemetry=0 (on Home/Pro Windows treats it as basic). Windows Update keeps working.",
            "Menos procesos y escrituras en segundo plano. Efecto pequeño.|Fewer background processes and writes. Small effect.",
            Risk.Medium, Category.Services, telEntries)
        { After = on => { if (on) StopSvc(telSvc); else StartIfAuto(telSvc); }, Compat = _ => telEntries.Count > 1 });

        l.Add(new RegistryTweak("svc.sysmain", "SysMain (Superfetch) off, solo SSD|SysMain (Superfetch) off, SSD only",
            "Desactiva SysMain. En SSD aporta poco; en HDD ayuda, por eso aquí no se ofrece.|Disables SysMain. On SSDs it adds little; on HDDs it helps, so it is not offered there.",
            "Menos lecturas/escrituras de precarga y algo de RAM libre.|Fewer prefetch reads/writes and some free RAM.",
            Risk.Medium, Category.Services, SvcStart("SysMain"))
        { After = on => { if (on) StopSvc(new[] { "SysMain" }); else StartIfAuto(new[] { "SysMain" }); }, Compat = h => h.IsSsd && Reg.KeyExists(SVC + "SysMain") });

        var unneeded = new[] { "Fax", "MapsBroker", "RetailDemo", "lfsvc", "WMPNetworkSvc" };
        var unEntries = SvcStart(unneeded);
        l.Add(new RegistryTweak("svc.unneeded", "Servicios innecesarios off|Unneeded services off",
            "Desactiva los que existan de: Fax, MapsBroker, RetailDemo, lfsvc (geolocalización), WMPNetworkSvc.|Disables whichever exist of: Fax, MapsBroker, RetailDemo, lfsvc (geolocation), WMPNetworkSvc.",
            "Menos servicios en segundo plano. No usar si usas mapas sin conexión o geolocalización.|Fewer background services. Don't use if you rely on offline maps or geolocation.",
            Risk.Medium, Category.Services, unEntries)
        { After = on => { if (on) StopSvc(unneeded); else StartIfAuto(unneeded); }, Compat = _ => unEntries.Count > 0 });

        var tasks = new (string Path, string Name)[]
        {
            (@"\Microsoft\Windows\Application Experience\", "Microsoft Compatibility Appraiser"),
            (@"\Microsoft\Windows\Application Experience\", "ProgramDataUpdater"),
            (@"\Microsoft\Windows\Customer Experience Improvement Program\", "Consolidator"),
            (@"\Microsoft\Windows\Customer Experience Improvement Program\", "UsbCeip")
        };
        string TaskStates() => Sh.Ps(string.Join(";", tasks.Select(t =>
            $"$t=Get-ScheduledTask -TaskPath '{t.Path}' -TaskName '{t.Name}' -ErrorAction SilentlyContinue; if($t){{'{t.Name}='+$t.State}}else{{'{t.Name}=Missing'}}")));
        l.Add(new CommandTweak("svc.tasks", "Tareas de telemetría off|Telemetry tasks off",
            "Deshabilita las tareas programadas Compatibility Appraiser, ProgramDataUpdater, Consolidator y UsbCeip.|Disables the Compatibility Appraiser, ProgramDataUpdater, Consolidator and UsbCeip scheduled tasks.",
            "Menos picos de CPU/disco ocasionales en segundo plano.|Fewer occasional CPU/disk spikes in the background.",
            Risk.Medium, Category.Services,
            detect: () => TaskStates().Split('\n').Select(x => x.Trim()).Where(x => x.Contains('=') && !x.EndsWith("=Missing")).All(x => x.EndsWith("=Disabled")),
            apply: ts =>
            {
                foreach (var line in TaskStates().Split('\n').Select(x => x.Trim()).Where(x => x.Contains('=')))
                {
                    var name = line[..line.IndexOf('=')]; var state = line[(line.IndexOf('=') + 1)..];
                    if (state == "Missing" || state == "Disabled") continue;
                    var t = tasks.First(x => x.Name == name);
                    ts.Extra[name] = "enabled";
                    Sh.Ps($"Disable-ScheduledTask -TaskPath '{t.Path}' -TaskName '{t.Name}' | Out-Null");
                }
            },
            revert: ts =>
            {
                foreach (var t in tasks.Where(t => ts.Extra.ContainsKey(t.Name)))
                    Sh.Ps($"Enable-ScheduledTask -TaskPath '{t.Path}' -TaskName '{t.Name}' | Out-Null");
            }));

        // ───────── VISUALES ─────────
        l.Add(new RegistryTweak("vis.effects", "Efectos visuales en modo rendimiento|Visual effects in performance mode",
            "Desactiva animaciones de ventanas, de barra de tareas y sombras en listas.|Disables window and taskbar animations and list shadows.",
            "Interfaz de Windows más ágil. Requiere cerrar sesión.|Snappier Windows UI. Needs sign-out.",
            Risk.Safe, Category.Visuals,
            new[]
            {
                D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2),
                new RegEntry(@"HKCU\Control Panel\Desktop", "UserPreferencesMask", new byte[] { 0x90, 0x12, 0x03, 0x80, 0x10, 0x00, 0x00, 0x00 }, RegistryValueKind.Binary),
                S(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate", "0"),
                D(ADV, "TaskbarAnimations", 0), D(ADV, "ListviewAlphaSelect", 0), D(ADV, "ListviewShadow", 0)
            })
        { NeedsReboot = true });

        l.Add(new RegistryTweak("vis.transparency", "Transparencias off (opcional)|Transparency off (optional)",
            "Desactiva los efectos de transparencia de Windows.|Disables Windows transparency effects.",
            "Algo menos de carga de GPU en el escritorio. Cambio estético.|Slightly less GPU load on the desktop. Cosmetic change.",
            Risk.Safe, Category.Visuals,
            new[] { D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0) })
        { Optional = true });

        // ───────── ALMACENAMIENTO Y RAM ─────────
        int TrimVal() { var m = Regex.Match(Sh.Ok("fsutil", "behavior query DisableDeleteNotify"), @"DisableDeleteNotify\s*=\s*(\d)"); return m.Success ? int.Parse(m.Groups[1].Value) : -1; }
        l.Add(new CommandTweak("sto.trim", "TRIM activado (solo SSD)|TRIM enabled (SSD only)",
            "Asegura que Windows envíe TRIM al SSD (DisableDeleteNotify=0).|Ensures Windows sends TRIM to the SSD (DisableDeleteNotify=0).",
            "Mantiene el rendimiento de escritura del SSD a largo plazo. Sin cambio si ya estaba activo.|Keeps SSD write performance over time. No change if already active.",
            Risk.Safe, Category.Storage,
            detect: () => TrimVal() == 0,
            apply: ts => { ts.Extra["v"] = TrimVal().ToString(); Sh.Ok("fsutil", "behavior set DisableDeleteNotify 0"); },
            revert: ts => Sh.Ok("fsutil", $"behavior set DisableDeleteNotify {(ts.Extra["v"] == "-1" ? "0" : ts.Extra["v"])}"))
        { Compat = h => h.IsSsd });

        l.Add(new CommandTweak("sto.hibernate", "Hibernación off (opcional)|Hibernation off (optional)",
            "Ejecuta powercfg /h off: borra hiberfil.sys y desactiva Inicio rápido e hibernación.|Runs powercfg /h off: deletes hiberfil.sys and disables Fast Startup and hibernation.",
            "Libera varios GB de disco. Arranque en frío algo más lento. No usar en portátiles.|Frees several GB. Slightly slower cold boot. Don't use on laptops.",
            Risk.Medium, Category.Storage,
            detect: () => Reg.Get(PWRK, "HibernateEnabled", out _) is int v && v == 0,
            apply: _ => Sh.Ok("powercfg", "/h off"),
            revert: _ => Sh.Ok("powercfg", "/h on"))
        { Optional = true, Compat = h => !h.IsLaptop });

        long ram = hw.RamMb;
        int pfMin = ram <= 8192 ? (int)ram : 4096, pfMax = ram <= 8192 ? (int)(ram * 2) : 8192;
        string pfVal = $@"{hw.SystemDrive}\pagefile.sys {pfMin} {pfMax}";
        l.Add(new RegistryTweak("sto.pagefile", "Pagefile sugerido según RAM (opcional)|Suggested pagefile for your RAM (optional)",
            $"Fija el pagefile de {hw.SystemDrive} en {pfMin}–{pfMax} MB (con ≤8 GB de RAM: 1–2× la RAM; con más: 4096–8192 MB) en lugar de administrado por el sistema.|Sets the {hw.SystemDrive} pagefile to {pfMin}–{pfMax} MB (RAM ≤8 GB: 1–2× RAM; more: 4096–8192 MB) instead of system-managed.",
            "Tamaño predecible; ahorra disco si el administrado era grande. Un pagefile pequeño puede dar errores en cargas muy pesadas.|Predictable size; saves disk if the managed one was large. A small pagefile can cause errors under heavy loads.",
            Risk.Advanced, Category.Storage,
            new[] { new RegEntry(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles", new[] { pfVal }, RegistryValueKind.MultiString) })
        {
            Optional = true, NeedsReboot = true,
            Pre = on => { if (on) SetAutoPagefile(false); },
            After = on =>
            {
                if (!on && Reg.Get(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles", out _) is string[] a && a.Any(s => s.StartsWith("?:")))
                    SetAutoPagefile(true);
            }
        });

        return l;
    }
}
