using DataBit.StockIA.Platform.SubscriptionPayments.Application.Services;
using DataBit.StockIA.Platform.SubscriptionPayments.Domain.Model.Commands;

namespace DataBit.StockIA.Platform.SubscriptionPayments.Infrastructure.Pipeline.BackgroundServices;

/// <summary>
///     Periodically sends back to the free plan the restaurants whose paid time is over (grace period after a failed
///     payment, or a cancellation that never arrived). The interval comes from Subscriptions:LifecycleIntervalMinutes
///     (60 by default; 0 or less turns the job off).
/// </summary>
public class SubscriptionLifecycleJob(IServiceScopeFactory scopeFactory, IConfiguration configuration, ILogger<SubscriptionLifecycleJob> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = int.TryParse(configuration["Subscriptions:LifecycleIntervalMinutes"], out var value) ? value : 60;
        if (minutes <= 0) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));
            do
            {
                await EnforceAsync(stoppingToken);
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Application stopping.
        }
    }

    private async Task EnforceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var lifecycle = scope.ServiceProvider.GetRequiredService<ISubscriptionLifecycleCommandService>();
            var result = await lifecycle.Handle(new EnforceSubscriptionLifecycleCommand(), cancellationToken);
            if (result is { IsSuccess: true, Value: > 0 })
                logger.LogInformation("{Count} restaurants went back to the free plan", result.Value);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Subscription lifecycle review failed");
        }
    }
}
