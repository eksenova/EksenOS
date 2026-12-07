using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Eksen.EntityFrameworkCore.SqlServer;

public sealed class TransactionIsolationResetInterceptor : IDbTransactionInterceptor, IDbConnectionInterceptor
{
    public static readonly TransactionIsolationResetInterceptor Instance = new();

    private const string ResetCommandText = "SET TRANSACTION ISOLATION LEVEL READ COMMITTED;";

    private static readonly ConditionalWeakTable<DbConnection, object> ChangedConnections = new();

    private static readonly object ChangedMarker = new();

    private TransactionIsolationResetInterceptor()
    {
    }

    public DbTransaction TransactionStarted(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result)
    {
        Track(connection, result);

        return result;
    }

    public ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        Track(connection, result);

        return ValueTask.FromResult(result);
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        Reset(eventData.Context);
    }

    public Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        return ResetAsync(eventData.Context, cancellationToken);
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData)
    {
        Reset(eventData.Context);
    }

    public Task TransactionRolledBackAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        return ResetAsync(eventData.Context, cancellationToken);
    }

    public void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData)
    {
        Reset(eventData.Context);
    }

    public Task TransactionFailedAsync(
        DbTransaction transaction,
        TransactionErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        return ResetAsync(eventData.Context, cancellationToken);
    }

    public InterceptionResult ConnectionClosing(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        Reset(connection);

        return result;
    }

    public async ValueTask<InterceptionResult> ConnectionClosingAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        await ResetAsync(connection, CancellationToken.None);

        return result;
    }

    private static void Track(DbConnection connection, DbTransaction transaction)
    {
        if (transaction.IsolationLevel is IsolationLevel.ReadCommitted or IsolationLevel.Unspecified)
        {
            return;
        }

        ChangedConnections.AddOrUpdate(connection, ChangedMarker);
    }

    private static void Reset(DbContext? context)
    {
        if (context != null)
        {
            Reset(context.Database.GetDbConnection());
        }
    }

    private static Task ResetAsync(DbContext? context, CancellationToken cancellationToken)
    {
        return context != null
            ? ResetAsync(context.Database.GetDbConnection(), cancellationToken)
            : Task.CompletedTask;
    }

    private static void Reset(DbConnection connection)
    {
        if (!TakeChanged(connection))
        {
            return;
        }

        using var command = connection.CreateCommand();
        command.CommandText = ResetCommandText;
        command.ExecuteNonQuery();
    }

    private static async Task ResetAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        if (!TakeChanged(connection))
        {
            return;
        }

        await using var command = connection.CreateCommand();
        command.CommandText = ResetCommandText;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static bool TakeChanged(DbConnection connection)
    {
        return connection.State == ConnectionState.Open && ChangedConnections.Remove(connection);
    }
}
