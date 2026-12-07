namespace SMELTweaks.Tweaks;

public interface ITweak
{
    string Id { get; }
    string Name { get; }
    string Description { get; }
    string Expected { get; }
    Risk Risk { get; }
    Category Category { get; }
    bool Optional { get; }
    bool OneShot { get; }
    bool NeedsReboot { get; }
    IEnumerable<string> RegistryKeys { get; }
    bool IsCompatible(HardwareInfo hw);
    bool Detect();
    void Apply(StateStore st);
    void Revert(StateStore st);
}

public abstract class TweakBase : ITweak
{
    protected TweakBase(string id, string name, string desc, string exp, Risk risk, Category cat)
    { Id = id; Name = name; Description = desc; Expected = exp; Risk = risk; Category = cat; }

    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public string Expected { get; }
    public Risk Risk { get; }
    public Category Category { get; }
    public bool Optional { get; init; }
    public bool OneShot { get; init; }
    public bool NeedsReboot { get; init; }
    public Func<HardwareInfo, bool>? Compat { get; init; }
    public virtual IEnumerable<string> RegistryKeys => Array.Empty<string>();
    public virtual bool IsCompatible(HardwareInfo hw) => Compat?.Invoke(hw) ?? true;
    public abstract bool Detect();
    public abstract void Apply(StateStore st);
    public abstract void Revert(StateStore st);
}

public sealed class RegistryTweak : TweakBase
{
    public List<RegEntry> Entries { get; }
    public Action<bool>? Pre { get; init; }
    public Action<bool>? After { get; init; }

    public RegistryTweak(string id, string name, string desc, string exp, Risk risk, Category cat, IEnumerable<RegEntry> entries)
        : base(id, name, desc, exp, risk, cat) => Entries = entries.ToList();

    public override IEnumerable<string> RegistryKeys => Entries.Select(e => e.Path).Distinct();

    public override bool Detect() =>
        Entries.Count > 0 && Entries.All(e => Reg.Equal(Reg.Get(e.Path, e.Name, out _), e.Value, e.Kind));

    public override void Apply(StateStore st)
    {
        var ts = st.Get(Id);
        foreach (var e in Entries)
        {
            var k = e.Path + "||" + e.Name;
            if (!ts.Values.ContainsKey(k)) ts.Values[k] = Reg.Capture(e.Path, e.Name);
        }
        st.Save();
        Pre?.Invoke(true);
        foreach (var e in Entries) Reg.Set(e.Path, e.Name, e.Value, e.Kind);
        After?.Invoke(true);
    }

    public override void Revert(StateStore st)
    {
        if (!st.States.TryGetValue(Id, out var ts) || ts.Values.Count == 0)
            throw new InvalidOperationException("No hay valor original guardado para este tweak.");
        foreach (var kv in ts.Values)
        {
            var parts = kv.Key.Split("||");
            Reg.Restore(parts[0], parts[1], kv.Value);
        }
        After?.Invoke(false);
        st.Remove(Id);
    }
}

public sealed class CommandTweak : TweakBase
{
    readonly Func<bool> _detect;
    readonly Action<TweakState> _apply, _revert;
    public string[] Keys { get; init; } = Array.Empty<string>();

    public CommandTweak(string id, string name, string desc, string exp, Risk risk, Category cat,
        Func<bool> detect, Action<TweakState> apply, Action<TweakState> revert)
        : base(id, name, desc, exp, risk, cat) { _detect = detect; _apply = apply; _revert = revert; }

    public override IEnumerable<string> RegistryKeys => Keys;
    public override bool Detect() => _detect();

    public override void Apply(StateStore st)
    {
        if (OneShot) { _apply(new TweakState()); return; }
        var ts = st.Get(Id);
        _apply(ts);
        st.Save();
    }

    public override void Revert(StateStore st)
    {
        if (OneShot) return;
        if (!st.States.TryGetValue(Id, out var ts))
            throw new InvalidOperationException("No hay valor original guardado para este tweak.");
        _revert(ts);
        st.Remove(Id);
    }
}
