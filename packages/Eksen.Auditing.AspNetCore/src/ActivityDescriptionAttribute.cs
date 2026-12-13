namespace Eksen.Auditing.AspNetCore;

[AttributeUsage(AttributeTargets.Method)]
public sealed class ActivityDescriptionAttribute(string template) : Attribute
{
    public string Template { get; } = template;

    public string? ActivityType { get; init; }
}

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class SuppressActivityAttribute : Attribute;
