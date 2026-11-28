using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Procurement.Infrastructure;

public sealed class CommandTransaction : IAsyncDisposable
{
    private readonly IDbContextTransaction? owned;
    private CommandTransaction(IDbContextTransaction? transaction) => owned = transaction;
    public static async Task<CommandTransaction> BeginAsync(ProcurementDbContext db) => new(db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync() : null);
    public Task CommitAsync() => owned?.CommitAsync() ?? Task.CompletedTask;
    public ValueTask DisposeAsync() => owned?.DisposeAsync() ?? ValueTask.CompletedTask;
}
