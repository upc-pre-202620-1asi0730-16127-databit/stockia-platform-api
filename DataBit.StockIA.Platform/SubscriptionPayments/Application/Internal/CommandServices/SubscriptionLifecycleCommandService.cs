using DataBit.StockIA.Platform.Shared.Application;
using DataBit.StockIA.Platform.Shared.Application.Patterns;
using DataBit.StockIA.Platform.Shared.Domain.Repositories;
using DataBit.StockIA.Platform.SubscriptionPayments.Application.Internal.OutboundServices;
using DataBit.StockIA.Platform.SubscriptionPayments.Application.Services;
using DataBit.StockIA.Platform.SubscriptionPayments.Domain.Model.Commands;
using DataBit.StockIA.Platform.SubscriptionPayments.Domain.Repositories;

namespace DataBit.StockIA.Platform.SubscriptionPayments.Application.Internal.CommandServices;

/// <summary>
///     Safety net of the lifecycle: Stripe tells the platform when a plan ends, but a lost webhook must not leave a
///     restaurant on a paid plan it no longer pays. Two cases end a paid plan here: the grace period after a failed
///     payment is over, or the cancellation the restaurant asked for never arrived. In both, the Stripe subscription is
///     cancelled first (so the card is never charged again) and then the restaurant goes back to the free plan. Nothing is
///     deleted: the entitlements of the free plan apply from the next request.
/// </summary>
public class SubscriptionLifecycleCommandService(
    IPlanRepository planRepository,
    ISubscriptionRepository subscriptionRepository,
    IPaymentGateway paymentGateway,
    IRestaurantClock clock,
    IUnitOfWork unitOfWork,
    ILogger<SubscriptionLifecycleCommandService> logger) : ISubscriptionLifecycleCommandService
{
    public async Task<Result<int>> Handle(EnforceSubscriptionLifecycleCommand command, CancellationToken cancellationToken)
    {
        var today = clock.Today;
        var due = (await subscriptionRepository.ListPaidWithPendingEndAsync(cancellationToken)).Where(subscription => subscription.MustLeavePaidPlan(today))
            .ToList();
        if (due.Count == 0) return Result<int>.Success(0);

        var freePlan = await planRepository.FindFreePlanAsync(cancellationToken);
        if (freePlan == null)
        {
            logger.LogError("There is no free plan to send {Count} restaurants back to", due.Count);
            return Result<int>.Success(0);
        }

        var downgraded = 0;
        foreach (var subscription in due)
        {
            try
            {
                // Without a confirmed cancellation Stripe could keep charging a plan the platform already took away: try again next run.
                await paymentGateway.CancelSubscriptionAsync(subscription.StripeSubscriptionId!, cancellationToken);
            }
            catch (Exception exception) when (exception is PaymentGatewayException or PaymentGatewayNotConfiguredException)
            {
                logger.LogWarning(exception, "Could not cancel the Stripe subscription of restaurant {RestaurantId}; it will be retried",
                    subscription.RestaurantId);
                continue;
            }

            logger.LogInformation("Restaurant {RestaurantId} goes back to the free plan (status {Status}, renewal {RenewalDate})",
                subscription.RestaurantId, subscription.Status, subscription.RenewalDate);
            subscription.DowngradeToFree(freePlan.Id, today);
            subscriptionRepository.Update(subscription);
            downgraded++;
        }

        if (downgraded > 0) await unitOfWork.CompleteAsync(cancellationToken);
        return Result<int>.Success(downgraded);
    }
}
