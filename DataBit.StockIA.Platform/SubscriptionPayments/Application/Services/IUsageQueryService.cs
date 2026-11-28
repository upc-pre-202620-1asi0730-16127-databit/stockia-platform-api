using DataBit.StockIA.Platform.SubscriptionPayments.Domain.Model.Queries;
using DataBit.StockIA.Platform.SubscriptionPayments.Domain.Model.ValueObjects;

namespace DataBit.StockIA.Platform.SubscriptionPayments.Application.Services;

public interface IUsageQueryService
{
    /// <summary>How much of each plan cap the restaurant has used, against the limits of the plan it can use today.</summary>
    Task<PlanUsage> Handle(GetPlanUsageQuery query, CancellationToken cancellationToken);
}
