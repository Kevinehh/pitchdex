using System.Data.Common;
using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Pitchdex.Application.Common;

namespace Pitchdex.Infrastructure.Persistence;

/// <summary>
/// Background work's locks and claims, done by Postgres itself so they hold across every
/// container. Runs on the scope's own database connection, which the handlers then reuse.
/// </summary>
internal sealed class PostgresBackgroundWork(AppDbContext db) : IWorkLocks, IEnrollmentClaims
{
    /// <summary>
    /// A session advisory lock on (job, workspace). It belongs to the database connection, so
    /// the connection stays open until the lock is released, and closes with it if the
    /// container stops.
    /// </summary>
    public async Task<IAsyncDisposable?> TryTakeAsync(BackgroundJob job, Guid workspaceId, CancellationToken ct)
    {
        var key = Key(workspaceId);
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = Command("SELECT pg_try_advisory_lock(@job, @key)", ("job", (int)job), ("key", key));
            if (await command.ExecuteScalarAsync(ct) is true)
            {
                return new HeldLock(db, (int)job, key);
            }
        }
        catch
        {
            await db.Database.CloseConnectionAsync();
            throw;
        }

        await db.Database.CloseConnectionAsync();
        return null;
    }

    public async Task<IReadOnlyList<Guid>> ClaimDueAsync(Guid workspaceId, DateTimeOffset now, DateTimeOffset holdUntil, int max, CancellationToken ct)
    {
        // SKIP LOCKED: two runs claiming at the same moment take different rows, never the same one.
        const string sql = """
            UPDATE enrollments AS e
            SET next_run_at = @hold_until
            FROM (
                SELECT d.id, d.next_run_at
                FROM enrollments AS d
                JOIN campaigns AS c ON c.id = d.campaign_id
                WHERE d.workspace_id = @workspace_id
                  AND d.status = 'Active'
                  AND d.next_run_at <= @now
                  AND c.status = 'Active'
                ORDER BY d.next_run_at
                LIMIT @max
                FOR UPDATE OF d SKIP LOCKED
            ) AS due
            WHERE e.id = due.id
            RETURNING e.id, due.next_run_at
            """;

        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = Command(sql, ("hold_until", holdUntil), ("workspace_id", workspaceId), ("now", now), ("max", max));
            var claimed = new List<(Guid Id, DateTimeOffset DueAt)>();
            await using (var reader = await command.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    claimed.Add((reader.GetGuid(0), reader.GetFieldValue<DateTimeOffset>(1)));
                }
            }

            return claimed.OrderBy(c => c.DueAt).Select(c => c.Id).ToList();
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private DbCommand Command(string sql, params (string Name, object Value)[] parameters)
    {
        var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter(name, value));
        }

        return command;
    }

    /// <summary>The workspace id folded into the 32 bits a lock key holds. A rare clash only makes two workspaces take turns.</summary>
    private static int Key(Guid workspaceId)
    {
        Span<byte> bytes = stackalloc byte[16];
        workspaceId.TryWriteBytes(bytes);
        var parts = MemoryMarshal.Cast<byte, int>(bytes);
        return parts[0] ^ parts[1] ^ parts[2] ^ parts[3];
    }

    private sealed class HeldLock(AppDbContext db, int job, int key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            var connection = db.Database.GetDbConnection();
            try
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT pg_advisory_unlock(@job, @key)";
                command.Parameters.Add(new NpgsqlParameter("job", job));
                command.Parameters.Add(new NpgsqlParameter("key", key));
                await command.ExecuteScalarAsync(CancellationToken.None);
            }
            catch (Exception ex) when (ex is DbException or InvalidOperationException)
            {
                // Never hand a connection that may still hold the lock back to the pool: the
                // pool closes it instead, which ends the session and releases the lock.
                if (connection is NpgsqlConnection npgsql)
                {
                    NpgsqlConnection.ClearPool(npgsql);
                }
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }
}
