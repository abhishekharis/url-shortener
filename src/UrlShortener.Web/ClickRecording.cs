using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using UrlShortener.Core;

namespace UrlShortener.Web;

/// <summary>In-memory buffer between the redirect endpoint and the database writer.</summary>
public sealed class ClickQueue
{
    private readonly Channel<ClickEvent> _channel = Channel.CreateBounded<ClickEvent>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public ChannelReader<ClickEvent> Reader => _channel.Reader;

    /// <summary>Never blocks the redirect: if the buffer is full the click is dropped rather than slowing the user down.</summary>
    public bool TryEnqueue(ClickEvent click) => _channel.Writer.TryWrite(click);
}

public static class ClickEvents
{
    public static ClickEvent From(long linkId, HttpContext http, TimeProvider clock, string ipSalt)
    {
        var headers = http.Request.Headers;
        return new ClickEvent(
            linkId,
            clock.GetUtcNow().UtcDateTime,
            ReferrerHost(headers.Referer.ToString()),
            Truncate(headers.UserAgent.ToString(), 300),
            HashIp(http.Connection.RemoteIpAddress?.ToString(), ipSalt));
    }

    private static string? ReferrerHost(string referer) =>
        Uri.TryCreate(referer, UriKind.Absolute, out var uri) ? Truncate(uri.Host, 255) : null;

    private static string? Truncate(string value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..max];

    private static string? HashIp(string? ip, string salt) =>
        ip is null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(salt + ip)));
}

/// <summary>Drains <see cref="ClickQueue"/> and writes clicks to the database in small batches.</summary>
public sealed class ClickRecorder(ClickQueue queue, IServiceScopeFactory scopes, ILogger<ClickRecorder> logger)
    : BackgroundService
{
    private const int MaxBatch = 100;
    private static readonly TimeSpan BatchWindow = TimeSpan.FromMilliseconds(500);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<ClickEvent>(MaxBatch);
        try
        {
            while (await queue.Reader.WaitToReadAsync(stoppingToken))
            {
                // Let a few more clicks accumulate so bursts become one round trip.
                await Task.Delay(BatchWindow, stoppingToken);
                Drain(batch);
                await FlushAsync(batch, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down: persist whatever is still buffered.
        }

        while (queue.Reader.TryPeek(out _))
        {
            Drain(batch);
            await FlushAsync(batch, CancellationToken.None);
        }
    }

    private void Drain(List<ClickEvent> batch)
    {
        while (batch.Count < MaxBatch && queue.Reader.TryRead(out var click)) batch.Add(click);
    }

    private async Task FlushAsync(List<ClickEvent> batch, CancellationToken ct)
    {
        if (batch.Count == 0) return;
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ILinkRepository>().AddClicksAsync(batch, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to record {Count} clicks", batch.Count);
        }
        finally
        {
            batch.Clear();
        }
    }
}
