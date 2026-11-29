using DataBit.StockIA.Platform.Iam.Interfaces.ACL;
using DataBit.StockIA.Platform.MlRecommendations.Interfaces.ACL;
using DataBit.StockIA.Platform.RecipesManagement.Interfaces.ACL;
using DataBit.StockIA.Platform.Shared.Application;
using DataBit.StockIA.Platform.StockManagement.Interfaces.ACL;
using DataBit.StockIA.Platform.SubscriptionPayments.Application.Services;
using DataBit.StockIA.Platform.SubscriptionPayments.Domain.Model.Queries;
using DataBit.StockIA.Platform.SubscriptionPayments.Domain.Model.ValueObjects;
using DataBit.StockIA.Platform.SubscriptionPayments.Interfaces.ACL;

namespace DataBit.StockIA.Platform.SubscriptionPayments.Application.Internal.QueryServices;

/// <summary>
///     Usage meters of the plan ("31 of 50 supplies"). The counts are asked to each bounded context through its facade, and
///     the limits come from the same entitlements that block the creation, so the meter and the block never disagree.
/// </summary>
public class UsageQueryService(
    ISubscriptionContextFacade subscriptionContextFacade,
    IIamContextFacade iamContextFacade,
    IStockManagementContextFacade stockManagementContextFacade,
    IRecipesManagementContextFacade recipesManagementContextFacade,
    IMlRecommendationsContextFacade mlRecommendationsContextFacade,
    IRestaurantClock clock) : IUsageQueryService
{
    public async Task<PlanUsage> Handle(GetPlanUsageQuery query, CancellationToken cancellationToken)
    {
        var limits = await subscriptionContextFacade.GetEntitlements(query.RestaurantId, cancellationToken);
        var startOfMonth = clock.StartOfMonth();

        // The facades share one database connection per request, so the counts run one after another.
        var users = await iamContextFacade.CountUsers(query.RestaurantId, cancellationToken);
        var inventoryItems = await stockManagementContextFacade.CountInventoryItems(query.RestaurantId, cancellationToken);
        var recipes = await recipesManagementContextFacade.CountRecipes(query.RestaurantId, cancellationToken);
        var sales = await recipesManagementContextFacade.CountConfirmedSalesSince(query.RestaurantId, startOfMonth, cancellationToken);
        var forecasts = await mlRecommendationsContextFacade.CountForecastsSince(query.RestaurantId, startOfMonth, cancellationToken);

        return new PlanUsage(new UsageMeter(users, limits.MaxUsers), new UsageMeter(inventoryItems, limits.MaxInventoryItems),
            new UsageMeter(recipes, limits.MaxRecipes), new UsageMeter(sales, limits.MaxSalesPerMonth),
            new UsageMeter(forecasts, limits.MaxForecastsPerMonth));
    }
}
