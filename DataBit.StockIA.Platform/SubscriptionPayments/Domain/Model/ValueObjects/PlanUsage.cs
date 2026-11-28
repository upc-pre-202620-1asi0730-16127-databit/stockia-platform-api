namespace DataBit.StockIA.Platform.SubscriptionPayments.Domain.Model.ValueObjects;

/// <summary>What a restaurant has used of one capped quantity. A null limit means the plan does not cap it.</summary>
public record UsageMeter(int Used, int? Limit);

/// <summary>Current use of every quantity the plan caps (the monthly ones count from the start of the month).</summary>
public record PlanUsage(
    UsageMeter Users,
    UsageMeter InventoryItems,
    UsageMeter Recipes,
    UsageMeter SalesThisMonth,
    UsageMeter ForecastsThisMonth);
