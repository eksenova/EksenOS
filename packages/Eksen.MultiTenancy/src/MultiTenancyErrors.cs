using Eksen.Core;
using Eksen.ErrorHandling;

namespace Eksen.MultiTenancy;

public static class MultiTenancyErrors
{
    public static readonly string Category = AppModules.MultiTenancy;

    public delegate ErrorInstance EntityTypeError(string entityType);

    public static readonly ErrorDescriptor<EntityTypeError> TenantRequired = new(
        ErrorType.Validation,
        Category,
        self => entityType =>
            new ErrorInstance(self)
                .WithValue(entityType, nameof(entityType))
    );

    public static readonly ErrorDescriptor<EntityTypeError> TenantChangeNotAllowed = new(
        ErrorType.Validation,
        Category,
        self => entityType =>
            new ErrorInstance(self)
                .WithValue(entityType, nameof(entityType))
    );

    public static readonly ErrorDescriptor<EntityTypeError> TransferContributorMissing = new(
        ErrorType.Validation,
        Category,
        self => entityType =>
            new ErrorInstance(self)
                .WithValue(entityType, nameof(entityType))
    );
}
