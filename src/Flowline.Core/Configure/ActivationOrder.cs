using System.ServiceModel;
using Flowline.Core.Models;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;

namespace Flowline.Core.Configure;

/// <summary>Orders the activations so a process goes on after the processes it calls.</summary>
/// <remarks>
/// Dataverse refuses to turn a cloud flow on while a child flow it calls has never been on in that
/// environment (<c>ChildFlowNeverPublished</c>, confirmed live). That is the first deploy into a new
/// environment, where the import leaves the child off. Dataverse records the call as a dependency of the
/// parent on the child, so asking it for each process's required components gives the order directly.
///
/// The lookup is best effort. A refused lookup leaves the file order, and the retry pass in the apply
/// service still turns on a parent whose child came on later in the same run.
/// </remarks>
internal static class ActivationOrder
{
    const int WorkflowComponentType = 29;

    /// <summary>
    /// Returns the tier with each activation moved after the activations it depends on. Deactivations,
    /// and the activations/deactivations split, are left as they are.
    /// </summary>
    public static async Task<(ConfigurableComponentKind Kind, ComponentStateEntry Entry)[]> SortAsync(
        IOrganizationServiceAsync2 service,
        (ConfigurableComponentKind Kind, ComponentStateEntry Entry)[] tier,
        SolutionInventory inventory,
        CancellationToken ct)
    {
        // Only processes that are about to go on can be blocked by a child that is off.
        var pending = tier
            .Select((x, index) => (Index: index, x.Entry.Enabled,
                Component: inventory.Match(x.Kind, x.Entry.Name).Component))
            .Where(x => x.Enabled && x.Component is { } c && IsProcess(c.Kind) && (c.Enabled != true || c.Suspended))
            .ToDictionary(x => x.Component!.Id, x => x.Index);

        if (pending.Count < 2) return tier;

        var requires = new Dictionary<int, HashSet<int>>();
        foreach (var (id, index) in pending)
        {
            var required = await RequiredProcessesAsync(service, id, ct).ConfigureAwait(false);
            requires[index] = required.Where(pending.ContainsKey).Select(r => pending[r]).Where(r => r != index).ToHashSet();
        }

        // Stable: repeatedly take the first entry in file order whose dependencies are already placed. A
        // cycle leaves nothing ready, and then file order decides; the retry pass is the fallback for it.
        var remaining = Enumerable.Range(0, tier.Length).ToList();
        var placed = new HashSet<int>();
        var result = new List<(ConfigurableComponentKind, ComponentStateEntry)>(tier.Length);
        while (remaining.Count > 0)
        {
            var next = remaining.FirstOrDefault(i => !requires.TryGetValue(i, out var deps) || deps.All(placed.Contains), remaining[0]);
            remaining.Remove(next);
            placed.Add(next);
            result.Add(tier[next]);
        }

        return result.ToArray();
    }

    static async Task<IReadOnlyList<Guid>> RequiredProcessesAsync(IOrganizationServiceAsync2 service, Guid id, CancellationToken ct)
    {
        try
        {
            var response = await service.ExecuteAsync(
                new RetrieveRequiredComponentsRequest { ObjectId = id, ComponentType = WorkflowComponentType }, ct)
                .ConfigureAwait(false) as RetrieveRequiredComponentsResponse;

            return response?.EntityCollection?.Entities
                .Where(d => d.GetAttributeValue<OptionSetValue>("requiredcomponenttype")?.Value == WorkflowComponentType)
                .Select(d => d.GetAttributeValue<Guid>("requiredcomponentobjectid"))
                .ToList() ?? [];
        }
        catch (FaultException<OrganizationServiceFault>)
        {
            return [];
        }
    }

    static bool IsProcess(ConfigurableComponentKind kind) => kind is
        ConfigurableComponentKind.CloudFlow or ConfigurableComponentKind.Workflow or
        ConfigurableComponentKind.BusinessRule or ConfigurableComponentKind.BusinessProcessFlow or
        ConfigurableComponentKind.Action;
}
