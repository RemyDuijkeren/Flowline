using Flowline.Core.Dataverse;
using Flowline.Core.OrphanCleanup;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace Flowline.Core.Configure;

/// <summary>A user, application user or team that owns processes, as the run reports it.</summary>
/// <param name="Id">The <c>systemuserid</c> or <c>teamid</c>.</param>
/// <param name="Name">The full name, or the team name.</param>
/// <param name="IsDisabled">Whether a user is disabled. Always <c>false</c> for a team.</param>
/// <param name="IsApplicationUser">Whether the user is an application user, which changes how its flows are licensed.</param>
/// <param name="IsTeam">Whether this is a team rather than a user.</param>
public sealed record OwnerPrincipal(Guid Id, string Name, bool IsDisabled, bool IsApplicationUser, bool IsTeam = false);

/// <summary>Who owns a solution's cloud flows and classic workflows, and who should.</summary>
/// <remarks>
/// Only those two classes run as their owner. A business rule, business process flow or action keeps
/// working under a disabled owner, so it is never read here and never reassigned.
///
/// Lookups are one query per kind of row; whether to hint is a pure decision over what they return, so it
/// is tested without Dataverse.
/// </remarks>
public static class ProcessOwnership
{
    /// <summary>The classes whose owner a settings file reconciles.</summary>
    public static readonly ConfigurableComponentKind[] Kinds =
        [ConfigurableComponentKind.CloudFlow, ConfigurableComponentKind.Workflow];

    static readonly ColumnSet UserColumns = new("fullname", "isdisabled", "applicationid");

    /// <summary>Finds the declared owner in the target, or <c>null</c> when it has no such user.</summary>
    public static async Task<OwnerPrincipal?> ResolveAsync(
        IOrganizationServiceAsync2 service, ProcessOwner owner, CancellationToken ct)
    {
        var query = new QueryExpression("systemuser") { ColumnSet = UserColumns, TopCount = 1 };
        query.Criteria.AddCondition(
            owner.Kind == ProcessOwnerKind.User ? "domainname" : "applicationid",
            ConditionOperator.Equal,
            owner.Kind == ProcessOwnerKind.User ? owner.Value : Guid.Parse(owner.Value));

        var result = await service.RetrieveMultipleAsync(query, ct).ConfigureAwait(false);
        return result.Entities.Count == 0 ? null : FromUser(result.Entities[0]);
    }

    /// <summary>The current owner of every cloud flow and classic workflow, keyed by owner id.</summary>
    public static async Task<IReadOnlyDictionary<Guid, OwnerPrincipal>> ReadOwnersAsync(
        IOrganizationServiceAsync2 service, SolutionInventory inventory, CancellationToken ct)
    {
        var refs = inventory.OfKinds(Kinds).Select(c => c.Owner).OfType<EntityReference>().ToList();
        var owners = new Dictionary<Guid, OwnerPrincipal>();

        var userIds = refs.Where(r => r.LogicalName != "team").Select(r => r.Id).Distinct().ToList();
        foreach (var user in await ReadAsync(service, "systemuser", UserColumns, userIds, ct).ConfigureAwait(false))
            owners[user.Id] = FromUser(user);

        var teamIds = refs.Where(r => r.LogicalName == "team").Select(r => r.Id).Distinct().ToList();
        foreach (var team in await ReadAsync(service, "team", new ColumnSet("name"), teamIds, ct).ConfigureAwait(false))
            owners[team.Id] = new OwnerPrincipal(team.Id, team.GetAttributeValue<string>("name") ?? team.Id.ToString(), false, false, IsTeam: true);

        return owners;
    }

    /// <summary>Reads every process's owner and returns the ones the mixed-or-disabled hint should name.</summary>
    public static async Task<IReadOnlyList<OwnerPrincipal>> ReadHintOwnersAsync(
        IOrganizationServiceAsync2 service, SolutionInventory inventory, CancellationToken ct)
    {
        var owners = await ReadOwnersAsync(service, inventory, ct).ConfigureAwait(false);
        return HintOwners(inventory.OfKinds(Kinds).Select(c => OwnerOf(c, owners)));
    }

    /// <summary>A process's current owner as read by <see cref="ReadOwnersAsync"/>, or as much as its reference says.</summary>
    /// <remarks>
    /// The fallback covers an owner the batch read did not return, so a hint still counts it rather than
    /// quietly treating the process as unowned.
    /// </remarks>
    public static OwnerPrincipal OwnerOf(InventoryComponent process, IReadOnlyDictionary<Guid, OwnerPrincipal> owners) =>
        process.Owner is { } owner && owners.TryGetValue(owner.Id, out var known)
            ? known
            : new OwnerPrincipal(process.Owner?.Id ?? Guid.Empty, process.Owner?.Name ?? process.Owner?.Id.ToString() ?? "no owner",
                IsDisabled: false, IsApplicationUser: false, IsTeam: process.Owner?.LogicalName == "team");

    /// <summary>
    /// The owners to name in the hint, or none when one enabled owner holds every process.
    /// </summary>
    /// <param name="processOwners">One entry per process, duplicates included.</param>
    public static IReadOnlyList<OwnerPrincipal> HintOwners(IEnumerable<OwnerPrincipal> processOwners)
    {
        var distinct = processOwners.Distinct().ToList();
        return distinct.Count > 1 || distinct.Any(o => o.IsDisabled) ? distinct : [];
    }

    static OwnerPrincipal FromUser(Entity user) => new(
        user.Id,
        user.GetAttributeValue<string>("fullname") ?? user.Id.ToString(),
        user.GetAttributeValue<bool>("isdisabled"),
        user.GetAttributeValue<Guid?>("applicationid") is { } app && app != Guid.Empty);

    static async Task<List<Entity>> ReadAsync(
        IOrganizationServiceAsync2 service, string table, ColumnSet columns, List<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        EntityNameLookup.EnsureInLimit(ids.Count, $"{table} IDs", "Split the solution or narrow what the settings file declares.");

        var query = new QueryExpression(table) { ColumnSet = columns, NoLock = true };
        query.Criteria.AddCondition(table + "id", ConditionOperator.In, ids.Cast<object>().ToArray());
        return await service.RetrieveAllAsync(query, ct).ConfigureAwait(false);
    }
}
