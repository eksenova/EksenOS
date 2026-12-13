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

    public static IEksenOpenIddictBuilder UseUserSessionEntityFrameworkCore<TDbContext>(this IEksenOpenIddictBuilder builder)
        where TDbContext : Eksen.EntityFrameworkCore.EksenDbContext
    {
        builder.EksenBuilder.Services.AddScoped<Eksen.OpenIddict.Sessions.IEksenUserSessionRepository, Eksen.OpenIddict.EntityFrameworkCore.EfCoreUserSessionRepository<TDbContext>>();
        return builder;
    }

    public static ModelBuilder ConfigureEksenOpenIddict(this ModelBuilder modelBuilder)
    {
        return modelBuilder.UseOpenIddict();
    }

    public static ModelBuilder ConfigureEksenUserSessions(this ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new Eksen.OpenIddict.EntityFrameworkCore.EksenUserSessionEntityTypeConfiguration());
        return modelBuilder;
    }
}
