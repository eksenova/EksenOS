using Microsoft.EntityFrameworkCore;

#pragma warning disable IDE0130

namespace Microsoft.Extensions.DependencyInjection;

public static class OpenIddictEntityFrameworkCoreDependencyInjectionExtensions
{
    public static IEksenOpenIddictBuilder UseEntityFrameworkCore<TDbContext>(this IEksenOpenIddictBuilder builder)
        where TDbContext : DbContext
    {
        builder.Core.UseEntityFrameworkCore().UseDbContext<TDbContext>();
        return builder;
    }

    public static ModelBuilder ConfigureEksenOpenIddict(this ModelBuilder modelBuilder)
    {
        return modelBuilder.UseOpenIddict();
    }
}
