using Eksen.EntityFrameworkCore;
using Eksen.EntityFrameworkCore.SqlServer;
using Eksen.UnitOfWork;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

#pragma warning disable IDE0130

// ReSharper disable once CheckNamespace
namespace Microsoft.Extensions.DependencyInjection;

public static class DependencyInjectionExtensions
{
    public static IEksenEntityFrameworkCoreBuilder UseSqlServerDbContext<TDbContext>(
        this IEksenEntityFrameworkCoreBuilder builder,
        string connectionString,
        Action<DbContextOptionsBuilder<TDbContext>>? dbContextOptionsAction = null,
        Action<SqlServerDbContextOptionsBuilder>? sqlServerOptionsAction = null)
        where TDbContext : DbContext
    {
        return builder.UseSqlServerDbContext(_ => connectionString, dbContextOptionsAction, sqlServerOptionsAction);
    }

    public static IEksenEntityFrameworkCoreBuilder UseSqlServerDbContext<TDbContext>(
        this IEksenEntityFrameworkCoreBuilder builder,
        Func<IServiceProvider, string> connectionStringFactory,
        Action<DbContextOptionsBuilder<TDbContext>>? dbContextOptionsAction = null,
        Action<SqlServerDbContextOptionsBuilder>? sqlServerOptionsAction = null)
        where TDbContext : DbContext
    {
        var services = builder.Services;

        services.AddScoped<DbContextOptions<TDbContext>>(serviceProvider =>
        {
            var dbContextOptionsBuilder = new DbContextOptionsBuilder<TDbContext>();
            dbContextOptionsBuilder.UseSqlServer(connectionStringFactory(serviceProvider), sqlServerOptionsAction);
            dbContextOptionsAction?.Invoke(dbContextOptionsBuilder);

            var dbContextTracker = serviceProvider.GetRequiredService<IDbContextTracker>();
            var unitOfWorkManager = serviceProvider.GetRequiredService<IUnitOfWorkManager>();

            dbContextOptionsBuilder.AddInterceptors(
                new AutoPropertiesSaveChangesInterceptor(serviceProvider.GetService<TimeProvider>()),
                new DbContextTrackerCommandInterceptor(unitOfWorkManager, dbContextTracker),
                new DbContextTrackerSaveChangesInterceptor(unitOfWorkManager, dbContextTracker),
                TransactionIsolationResetInterceptor.Instance);
            dbContextOptionsBuilder.AddInterceptors(serviceProvider.GetServices<IEksenScopedInterceptor>());

            return dbContextOptionsBuilder
                .Options;
        });

        services.AddScoped<TDbContext>();

        return builder;
    }
}