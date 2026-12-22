using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Platform;

namespace ProcureFlow.Infrastructure.Persistence;

public sealed class CommandRunner(AppDbContext db, ICurrentUser user, IOutboxSignal outbox, TimeProvider clock) : ICommandRunner
{
    internal const string IdempotencyIndex = "UX_IdempotencyRecords_Actor_Operation_Key";
    private const int MaxAttempts = 4;
    private const int Deadlock = 1205;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null) return await action();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var result = await action();
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                outbox.Pulse();
                return result;
            }
            catch (Exception ex) when (SqlError(ex)?.Number == Deadlock && attempt < MaxAttempts)
            {
                db.ChangeTracker.Clear();
                await Task.Delay(Random.Shared.Next(20, 80) * attempt, ct);
            }
            catch (Exception ex)
            {
                db.ChangeTracker.Clear();
                if (Translate(ex) is { } translated) throw translated;
                throw;
            }
        }
    }

    public async Task<T> RunIdempotentAsync<T>(string operation, object request, Func<Task<T>> action, CancellationToken ct)
    {
        var key = user.IdempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key)) throw Fail.Validation("Idempotency-Key", "Send an Idempotency-Key header with this operation.");
        if (key.Length > 100) throw Fail.Validation("Idempotency-Key", "The Idempotency-Key is too long.");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, Json))));

        if (await FindAsync() is { } replay) return replay.Value;
        try
        {
            return await RunAsync(async () =>
            {
                // Claiming the key first makes a concurrent duplicate wait here until this transaction ends.
                var record = new IdempotencyRecord(user.UserId, operation, key, hash, clock.GetUtcNow());
                db.IdempotencyRecords.Add(record);
                await db.SaveChangesAsync(ct);
                var result = await action();
                record.Complete(JsonSerializer.Serialize(result, Json));
                return result;
            }, ct);
        }
        catch (DuplicateKeyException)
        {
            return (await FindAsync() ?? throw Fail.Conflict("idempotency.in_progress", "This operation is already being processed.")).Value;
        }

        async Task<Replay<T>?> FindAsync()
        {
            var record = await db.IdempotencyRecords.AsNoTracking()
                .FirstOrDefaultAsync(r => r.ActorId == user.UserId && r.Operation == operation && r.Key == key, ct);
            if (record is null) return null;
            if (record.RequestHash != hash)
                throw Fail.Conflict("idempotency.key_reused", "This Idempotency-Key was already used with different details.");
            return new Replay<T>(JsonSerializer.Deserialize<T>(record.ResponseJson, Json)!);
        }
    }

    private static Exception? Translate(Exception ex)
    {
        if (ex is DbUpdateConcurrencyException) return Fail.Stale();
        if (SqlError(ex) is not { } sql) return null;
        return sql.Number switch
        {
            2601 or 2627 when sql.Message.Contains(IdempotencyIndex) => new DuplicateKeyException(),
            2601 or 2627 when sql.Message.Contains("NormalizedInvoiceNo") => Fail.Conflict("invoice.duplicate_number", "You already submitted an invoice with this number."),
            2601 or 2627 when sql.Message.Contains("ExternalReference") => Fail.Conflict("payment.duplicate_reference", "This payment reference is already recorded."),
            2601 or 2627 => Fail.Conflict("duplicate", "A record with these details already exists."),
            547 when sql.Message.Contains("CK_BudgetAllocations") => Fail.Rule("budget.negative_balance", "This movement would leave a negative budget balance."),
            Deadlock => Fail.Conflict("busy", "The record is busy. Try again."),
            _ => null
        };
    }

    private static SqlException? SqlError(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is SqlException sql) return sql;
        return null;
    }

    private sealed record Replay<T>(T Value);
    private sealed class DuplicateKeyException : Exception;
}
