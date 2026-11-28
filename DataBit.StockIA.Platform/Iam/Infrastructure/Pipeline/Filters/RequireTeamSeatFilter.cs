using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Localization;
using DataBit.StockIA.Platform.Iam.Application.Errors;
using DataBit.StockIA.Platform.Iam.Domain.Repositories;
using DataBit.StockIA.Platform.Iam.Domain.Services;
using DataBit.StockIA.Platform.Iam.Resources;
using DataBit.StockIA.Platform.Shared.Application;
using DataBit.StockIA.Platform.SubscriptionPayments.Interfaces.ACL;
using ProblemDetailsFactory = DataBit.StockIA.Platform.Shared.Interfaces.REST.ProblemDetails.ProblemDetailsFactory;

namespace DataBit.StockIA.Platform.Iam.Infrastructure.Pipeline.Filters;

/// <summary>
///     Global filter: a user suspended by a downgrade (see <see cref="TeamSeatPolicy" />) is refused on every request, so a
///     token issued before the downgrade does not keep working until it expires. Anonymous requests pass.
/// </summary>
public sealed class RequireTeamSeatFilter(
    ICurrentUserAccessor currentUser,
    IUserRepository userRepository,
    ISubscriptionContextFacade subscriptionContextFacade,
    ProblemDetailsFactory problemDetailsFactory,
    IStringLocalizer<IamMessages> localizer) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (currentUser.CurrentUserId is not { } userId || currentUser.CurrentRestaurantId is not { } restaurantId)
        {
            await next();
            return;
        }

        var cancellationToken = context.HttpContext.RequestAborted;
        var entitlements = await subscriptionContextFacade.GetEntitlements(restaurantId, cancellationToken);
        var team = await userRepository.FindAllByRestaurantIdAsync(restaurantId, cancellationToken);
        if (!TeamSeatPolicy.IsSuspended(team, entitlements.MaxUsers, userId))
        {
            await next();
            return;
        }

        context.Result = problemDetailsFactory.ToActionResult(StatusCodes.Status403Forbidden, nameof(IamError.AccountSuspended),
            localizer[nameof(IamError.AccountSuspended)], new { maxUsers = entitlements.MaxUsers, plan = entitlements.PlanName });
    }
}
