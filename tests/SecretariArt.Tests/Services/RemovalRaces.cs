using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace SecretariArt.Tests.Services;

// Two admins at once, made deterministic for B6's removal tests: something else happens at a chosen point of a
// removal, on the same in-memory database.

// Runs the race just before the removal's transaction starts: after its checks, before it claims the memberships.
public sealed class RaceBeforeTransaction(Func<Task> race) : DbTransactionInterceptor
{
    private bool _raced;

    public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
        CancellationToken cancellationToken = default)
    {
        if (!_raced)
        {
            _raced = true;
            await race();
        }
        return result;
    }
}

// Runs the race on the removal's own context just before a save, inside its transaction: as if another
// request had changed those rows a moment earlier. The race says whether it ran (it can wait for a later save).
public sealed class RaceBeforeSave(Func<DbContext, Task<bool>> race) : SaveChangesInterceptor
{
    private bool _raced;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (!_raced)
        {
            _raced = await race(eventData.Context!);
        }
        return result;
    }
}

// Runs the race on the removal's own connection and transaction just before the first command whose text contains
// `marker`: as if another request had committed a moment before that one statement. For a check that must hold in a
// single statement (the claim), not in the reads before it.
public sealed class RaceBeforeCommand(string marker, Func<DbCommand, Task> race) : DbCommandInterceptor
{
    private bool _raced;

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (!_raced && command.CommandText.Contains(marker, StringComparison.Ordinal))
        {
            _raced = true;
            await race(command);
        }
        return result;
    }
}
