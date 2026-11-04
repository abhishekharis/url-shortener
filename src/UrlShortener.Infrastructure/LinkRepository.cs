using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using UrlShortener.Core;

namespace UrlShortener.Infrastructure;

public class LinkRepository(AppDbContext db) : ILinkRepository
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task AddAsync(Link link, CancellationToken ct = default)
    {
        db.Links.Add(link);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            db.Entry(link).State = EntityState.Detached;
            throw new CodeTakenException();
        }
    }

    public Task UpdateCodeAsync(long id, string code, CancellationToken ct = default) =>
        db.Links.Where(l => l.Id == id).ExecuteUpdateAsync(s => s.SetProperty(l => l.Code, code), ct);

    public Task<Link?> GetByCodeAsync(string code, CancellationToken ct = default) =>
        db.Links.AsNoTracking().FirstOrDefaultAsync(l => l.Code == code, ct);

    // Hot path: a single indexed read, kept off the EF change tracker.
    public Task<LinkTarget?> ResolveAsync(string code, CancellationToken ct = default) =>
        db.Database.GetDbConnection().QuerySingleOrDefaultAsync<LinkTarget>(
            new CommandDefinition(
                "SELECT Id, OriginalUrl, ExpiresAt, IsActive FROM Links WHERE Code = @code",
                new { code },
                cancellationToken: ct));

    public Task DeactivateAsync(long id, CancellationToken ct = default) =>
        db.Links.Where(l => l.Id == id).ExecuteUpdateAsync(s => s.SetProperty(l => l.IsActive, false), ct);

    public Task<int> DeleteExpiredAsync(DateTime cutoffUtc, CancellationToken ct = default) =>
        db.Links.Where(l => l.ExpiresAt != null && l.ExpiresAt < cutoffUtc).ExecuteDeleteAsync(ct);

    public async Task AddClicksAsync(IReadOnlyList<ClickEvent> clicks, CancellationToken ct = default)
    {
        if (clicks.Count == 0) return;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        db.Clicks.AddRange(clicks.Select(c => new Click
        {
            LinkId = c.LinkId,
            ClickedAt = c.ClickedAt,
            Referrer = c.Referrer,
            UserAgent = c.UserAgent,
            IpHash = c.IpHash,
        }));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        foreach (var group in clicks.GroupBy(c => c.LinkId))
        {
            var count = group.Count();
            await db.Links.Where(l => l.Id == group.Key)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.ClickCount, l => l.ClickCount + count), ct);
        }

        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<DayCount>> GetDailyClicksAsync(long linkId, DateTime sinceUtc, CancellationToken ct = default)
    {
        var rows = await db.Clicks.AsNoTracking()
            .Where(c => c.LinkId == linkId && c.ClickedAt >= sinceUtc)
            .GroupBy(c => c.ClickedAt.Date)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        return rows.Select(r => new DayCount(DateOnly.FromDateTime(r.Day), r.Count)).ToList();
    }

    public async Task<IReadOnlyList<ReferrerCount>> GetTopReferrersAsync(long linkId, int take, CancellationToken ct = default)
    {
        var rows = await db.Clicks.AsNoTracking()
            .Where(c => c.LinkId == linkId)
            .GroupBy(c => c.Referrer)
            .Select(g => new { Referrer = g.Key, Count = g.Count() })
            .OrderByDescending(r => r.Count)
            .Take(take)
            .ToListAsync(ct);

        return rows.Select(r => new ReferrerCount(r.Referrer ?? "Direct / unknown", r.Count)).ToList();
    }
}
