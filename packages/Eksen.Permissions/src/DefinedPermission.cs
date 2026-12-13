namespace Eksen.Permissions;

public record DefinedPermission(PermissionName Name, bool IsTenantSeedDisabled, bool RequiresApproval = false);
