using System.Data;
using Eksen.TestBase;
using Eksen.TestBase.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Eksen.EntityFrameworkCore.SqlServer.Tests;

public class TransactionIsolationResetTests(SqlServerWorkerPool pool) : TestDbContextSqlServerTestBase(pool)
{
    private const short ReadCommitted = 2;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Connection_returns_to_read_committed_after_a_serializable_transaction_ends(bool commit)
    {
        await using var scope = ServiceProvider.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var cancellationToken = TestContext.Current.CancellationToken;

        await dbContext.Database.OpenConnectionAsync(cancellationToken);
        await using (var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken))
        {
            (await ReadIsolationLevelAsync(dbContext)).ShouldBe((short)4);

            if (commit)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken);
            }
        }

        (await ReadIsolationLevelAsync(dbContext)).ShouldBe(ReadCommitted);
    }

    private static async Task<short> ReadIsolationLevelAsync(TestDbContext dbContext)
    {
        return await dbContext.Database
            .SqlQueryRaw<short>("SELECT transaction_isolation_level AS [Value] FROM sys.dm_exec_sessions WHERE session_id = @@SPID")
            .SingleAsync();
    }
}
