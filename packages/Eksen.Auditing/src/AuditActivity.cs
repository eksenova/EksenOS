namespace Eksen.Auditing;

public static class AuditActivity
{
    private static readonly AsyncLocal<IAuditLogScope?> CurrentScope = new();

    public static IAuditLogScope? Current
    {
        get { return CurrentScope.Value; }
    }

    public static void Set(string key, string? value)
    {
        CurrentScope.Value?.SetActivityParameter(key, value);
    }

    internal static void Use(IAuditLogScope? scope)
    {
        CurrentScope.Value = scope;
    }
}
