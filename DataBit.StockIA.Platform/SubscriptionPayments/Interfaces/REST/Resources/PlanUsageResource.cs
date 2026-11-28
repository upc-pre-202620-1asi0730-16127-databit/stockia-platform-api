namespace DataBit.StockIA.Platform.SubscriptionPayments.Interfaces.REST.Resources;

/// <summary>Used of a capped quantity; a null Limit means unlimited.</summary>
public record UsageMeterResource(int Used, int? Limit);

/// <summary>Current use of every quantity the plan caps. The "ThisMonth" meters restart each month.</summary>
public record PlanUsageResource(
    UsageMeterResource Users,
    UsageMeterResource InventoryItems,
    UsageMeterResource Recipes,
    UsageMeterResource SalesThisMonth,
    UsageMeterResource ForecastsThisMonth);
