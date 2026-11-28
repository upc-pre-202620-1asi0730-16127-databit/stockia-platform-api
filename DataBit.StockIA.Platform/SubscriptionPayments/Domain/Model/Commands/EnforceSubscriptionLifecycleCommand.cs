namespace DataBit.StockIA.Platform.SubscriptionPayments.Domain.Model.Commands;

/// <summary>Reviews every paid subscription and sends back to the free plan the ones whose paid time is over.</summary>
public record EnforceSubscriptionLifecycleCommand;
