using Eksen.TestBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Eksen.EntityFrameworkCore.SqlServer.Tests;

public class ConnectionStringFactoryTests
{
    [Fact]
    public void Each_scope_connects_with_the_connection_string_the_factory_picks_for_it()
    {
        var services = new ServiceCollection();
        services.AddScoped<DatabaseChoice>();
        services.AddEksen(eksen => eksen
            .AddUnitOfWork()
            .AddEntityFrameworkCore(efCore => efCore.UseSqlServerDbContext<TestDbContext>(
                provider => provider.GetRequiredService<DatabaseChoice>().ConnectionString)));
        using var provider = services.BuildServiceProvider();

        ConnectionStringIn(provider, "Server=sql;Database=Harbor").ShouldContain("Initial Catalog=Harbor");
        ConnectionStringIn(provider, "Server=sql;Database=Anchor").ShouldContain("Initial Catalog=Anchor");
    }

    private static string ConnectionStringIn(IServiceProvider provider, string connectionString)
    {
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<DatabaseChoice>().ConnectionString = connectionString;
        return scope.ServiceProvider.GetRequiredService<TestDbContext>().Database.GetConnectionString() ?? "";
    }

    private sealed class DatabaseChoice
    {
        public string ConnectionString { get; set; } = "";
    }
}
