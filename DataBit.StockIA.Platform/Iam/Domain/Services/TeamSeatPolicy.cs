using DataBit.StockIA.Platform.Iam.Domain.Model.Aggregates;

namespace DataBit.StockIA.Platform.Iam.Domain.Services;

/// <summary>
///     Team Seat Policy: when the plan of a restaurant allows fewer users than it has (a downgrade), the accounts that
///     keep their access are the Administrators first (the owner, the oldest Administrator, always among them) and then
///     the employees, oldest first. The others are suspended, never deleted, and come back by themselves when the plan
///     allows them again. The rule is computed from the current plan, so nothing has to be stored or kept in sync.
/// </summary>
public static class TeamSeatPolicy
{
    /// <summary>Ids of the users that keep their access with <paramref name="maxUsers" /> seats (null means unlimited).</summary>
    public static IReadOnlySet<int> SeatedUserIds(IEnumerable<User> team, int? maxUsers)
    {
        var ordered = team.OrderBy(user => user.IsAdmin ? 0 : 1).ThenBy(user => user.Id);
        return (maxUsers is { } limit ? ordered.Take(Math.Max(limit, 0)) : ordered).Select(user => user.Id).ToHashSet();
    }

    public static bool IsSuspended(IEnumerable<User> team, int? maxUsers, int userId) => !SeatedUserIds(team, maxUsers).Contains(userId);
}
