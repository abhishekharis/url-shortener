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

    public Task IncrementClicksAsync(long id, CancellationToken ct = default) =>
        db.Links.Where(l => l.Id == id).ExecuteUpdateAsync(s => s.SetProperty(l => l.ClickCount, l => l.ClickCount + 1), ct);
}
