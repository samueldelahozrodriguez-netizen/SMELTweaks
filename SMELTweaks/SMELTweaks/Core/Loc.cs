namespace SMELTweaks.Core;

public sealed class Loc : INotifyPropertyChanged
{
    public static Loc I { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsEn { get; private set; }

    public void SetLang(bool en)
    {
        IsEn = en;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public string this[string k] => Pick(D.TryGetValue(k, out var v) ? v : k);

    public static string Pick(string s)
    {
        int i = s.IndexOf('|');
        if (i < 0) return s;
        return I.IsEn ? s[(i + 1)..] : s[..i];
    }

    static readonly Dictionary<string, string> D = new()
    {
        ["home"] = "Inicio|Home", ["input"] = "Input Lag|Input Lag", ["power"] = "CPU y Energía|CPU & Power",
        ["network"] = "Red|Network", ["services"] = "Servicios|Services", ["cleanup"] = "Limpieza|Cleanup",
        ["visuals"] = "Visuales|Visuals", ["restore"] = "Restaurar|Restore", ["settings"] = "Ajustes|Settings",
        ["home_sub"] = "Tu PC de un vistazo y optimización en un clic.|Your PC at a glance and one-click optimization.",
        ["input_sub"] = "Latencia de mouse, teclado, timer y juegos.|Mouse, keyboard, timer and game latency.",
        ["power_sub"] = "Plan de energía, CPU, almacenamiento y RAM.|Power plan, CPU, storage and RAM.",
        ["network_sub"] = "Ajustes de red para menor latencia.|Network settings for lower latency.",
        ["services_sub"] = "Telemetría, servicios, tareas y programas de inicio.|Telemetry, services, tasks and startup programs.",
        ["visuals_sub"] = "Efectos de Windows en modo rendimiento.|Windows effects in performance mode.",
        ["cleanup_sub"] = "Libera espacio. Se muestra en MB lo liberado.|Free space. Freed amount shown in MB.",
        ["restore_sub"] = "Vuelve a los valores originales guardados.|Go back to the saved original values.",
        ["settings_sub"] = "Apariencia, idioma y punto de restauración.|Appearance, language and restore point.",
        ["optimize"] = "OPTIMIZAR TODO|OPTIMIZE ALL", ["restore_all"] = "Restaurar todo|Restore all",
        ["profile"] = "Perfil|Profile", ["p_safe"] = "Seguro|Safe", ["p_comp"] = "Competitivo|Competitive", ["p_ext"] = "Extremo|Extreme",
        ["recommended"] = "Recomendado para tu PC:|Recommended for your PC:",
        ["loading"] = "Detectando hardware y estado de tweaks…|Detecting hardware and tweak state…",
        ["expected"] = "Qué esperar|What to expect", ["reboot"] = "Requiere reiniciar o cerrar sesión.|Needs reboot or sign-out.",
        ["analyze"] = "Analizar|Analyze", ["clean_sel"] = "Limpiar selección|Clean selected",
        ["startup"] = "Programas de inicio|Startup programs", ["accent"] = "Color de acento|Accent color",
        ["language"] = "Idioma|Language", ["create_rp"] = "Crear punto de restauración|Create restore point",
        ["open_backups"] = "Abrir respaldos de registro|Open registry backups", ["open_sysrestore"] = "Abrir Restaurar sistema|Open System Restore",
        ["log"] = "Registro|Log", ["run"] = "Ejecutar|Run", ["revert"] = "Revertir|Revert"
    };
}
