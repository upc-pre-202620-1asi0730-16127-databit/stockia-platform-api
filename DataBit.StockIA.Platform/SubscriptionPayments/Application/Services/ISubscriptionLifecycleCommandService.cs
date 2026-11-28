using DataBit.StockIA.Platform.Shared.Application.Patterns;
using DataBit.StockIA.Platform.SubscriptionPayments.Domain.Model.Commands;

namespace DataBit.StockIA.Platform.SubscriptionPayments.Application.Services;

public interface ISubscriptionLifecycleCommandService
{
    /// <summary>Returns how many restaurants went back to the free plan.</summary>
    Task<Result<int>> Handle(EnforceSubscriptionLifecycleCommand command, CancellationToken cancellationToken);
}
