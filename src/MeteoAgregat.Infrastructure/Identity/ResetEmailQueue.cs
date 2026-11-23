using System.Threading.Channels;
using MeteoAgregat.Core.Accounts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MeteoAgregat.Infrastructure.Identity;

public sealed record ResetDelivery(string Recipient, Uri Link, DateTimeOffset ExpiresAtUtc);

public sealed class ResetEmailQueue
{
    private readonly Channel<ResetDelivery> channel = Channel.CreateBounded<ResetDelivery>(
        new BoundedChannelOptions(16) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait }
    );

    public bool TryPublish(ResetDelivery delivery) => channel.Writer.TryWrite(delivery);

    internal IAsyncEnumerable<ResetDelivery> Read(CancellationToken token) => channel.Reader.ReadAllAsync(token);
}

public sealed class ResetEmailWorker(
    ResetEmailQueue queue,
    IEmailSender sender,
    TimeProvider clock,
    ILogger<ResetEmailWorker> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var delivery in queue.Read(stoppingToken))
            {
                if (delivery.ExpiresAtUtc <= clock.GetUtcNow())
                {
                    logger.LogInformation("Expired password reset delivery skipped.");
                    continue;
                }

                try
                {
                    await sender.SendResetAsync(delivery.Recipient, delivery.Link, stoppingToken);
                    logger.LogInformation("Password reset message accepted by the configured sender.");
                }
                catch (EmailDeliveryException)
                {
                    logger.LogWarning("Password reset delivery unavailable; no address or token logged.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
