namespace Eksen.MultiTenancy;

public interface ITenantFilter
{
    bool IsEnabled { get; }

    IDisposable Disable();

    IDisposable Enable();
}

internal sealed class TenantFilter : ITenantFilter
{
    private static readonly AsyncLocal<bool?> State = new();

    public bool IsEnabled
    {
        get { return State.Value ?? true; }
    }

    public IDisposable Disable()
    {
        return Set(false);
    }

    public IDisposable Enable()
    {
        return Set(true);
    }

    private static RestoreOnDispose Set(bool isEnabled)
    {
        var previous = State.Value;
        State.Value = isEnabled;
        return new RestoreOnDispose(() => State.Value = previous);
    }
}
