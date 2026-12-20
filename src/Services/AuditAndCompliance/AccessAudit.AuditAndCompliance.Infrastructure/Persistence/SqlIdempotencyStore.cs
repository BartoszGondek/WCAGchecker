using AccessAudit.AuditAndCompliance.Application.Idempotency;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AccessAudit.AuditAndCompliance.Infrastructure.Persistence;

internal sealed class SqlIdempotencyStore(ComplianceDbContext db, TimeProvider clock) : IIdempotencyStore
{
    private static readonly TimeSpan Retention = TimeSpan.FromHours(24);
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(60);

    private IdempotentRequest? _reservation;

    public async Task<StoredResponse?> BeginAsync(Guid idempotencyKey, string endpointRoute, string payloadHash,
        CancellationToken cancellationToken = default)
    {
        while (true)
        {
            var now = clock.GetUtcNow();
            var existing = await db.IdempotentRequests.AsNoTracking().FirstOrDefaultAsync(
                r => r.IdempotencyKey == idempotencyKey && r.EndpointRoute == endpointRoute, cancellationToken);

            if (existing is null)
            {
                if (await TryReserveAsync(idempotencyKey, endpointRoute, payloadHash, now, cancellationToken)) return null;
                continue; // A parallel request won the race for the primary key: read its record.
            }

            var isStale = existing.Status == IdempotentRequest.InProgress && existing.CreatedAtUtc < now - StaleAfter;
            if (existing.ExpiresAtUtc <= now || isStale)
            {
                await db.IdempotentRequests.Where(r => r.IdempotencyKey == idempotencyKey
                    && r.EndpointRoute == endpointRoute && r.CreatedAtUtc == existing.CreatedAtUtc
                    && r.Status == existing.Status).ExecuteDeleteAsync(cancellationToken);
                continue;
            }

            if (existing.RequestPayloadHash != payloadHash) throw new IdempotencyPayloadMismatchException();
            if (existing.Status == IdempotentRequest.InProgress) throw new IdempotencyInProgressException();
            return new StoredResponse(existing.ResponseStatusCode!.Value, existing.ResponseLocation, existing.ResponseBody!);
        }
    }

    public async Task CompleteAsync(StoredResponse response, CancellationToken cancellationToken = default)
    {
        var reservation = _reservation ?? throw new InvalidOperationException("No idempotency key has been reserved.");
        reservation.Status = IdempotentRequest.Completed;
        reservation.ResponseStatusCode = response.StatusCode;
        reservation.ResponseContentType = "application/json";
        reservation.ResponseLocation = response.Location;
        reservation.ResponseBody = response.Body;
        reservation.CompletedAtUtc = clock.GetUtcNow();
        // One SaveChanges = one SQL transaction: the aggregate and its idempotency record live or die together.
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task AbandonAsync(CancellationToken cancellationToken = default)
    {
        db.ChangeTracker.Clear();
        if (_reservation is not { } own) return;
        // Only an unfinished reservation is released: if the commit did succeed, its response must stay replayable.
        await db.IdempotentRequests.Where(r => r.IdempotencyKey == own.IdempotencyKey
            && r.EndpointRoute == own.EndpointRoute && r.CreatedAtUtc == own.CreatedAtUtc
            && r.Status == IdempotentRequest.InProgress).ExecuteDeleteAsync(cancellationToken);
    }

    private async Task<bool> TryReserveAsync(Guid key, string route, string hash, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var reservation = new IdempotentRequest
        {
            IdempotencyKey = key, EndpointRoute = route, RequestPayloadHash = hash,
            CreatedAtUtc = now, ExpiresAtUtc = now + Retention
        };
        db.IdempotentRequests.Add(reservation);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            _reservation = reservation;
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2627 or 2601 })
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }
}
