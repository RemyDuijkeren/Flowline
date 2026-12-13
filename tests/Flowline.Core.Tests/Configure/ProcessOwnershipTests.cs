using FluentAssertions;
using Flowline.Core.Configure;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using NSubstitute;
using Xunit;

namespace Flowline.Core.Tests.Configure;

public class ProcessOwnershipTests
{
    static readonly Guid AppId = Guid.Parse("5f0c3e1a-2b4d-4e6f-8a9b-0c1d2e3f4a5b");

    /// <summary>A service holding the given user and team rows, answering by the conditions it is asked.</summary>
    static IOrganizationServiceAsync2 Service(params Entity[] rows)
    {
        var service = Substitute.For<IOrganizationServiceAsync2>();
        service.RetrieveMultipleAsync(Arg.Any<QueryExpression>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var query = call.Arg<QueryExpression>();
                var matches = rows.Where(r => r.LogicalName == query.EntityName && query.Criteria.Conditions.All(c => Satisfies(r, c)));
                return Task.FromResult(new EntityCollection(matches.ToList()));
            });
        return service;
    }

    static bool Satisfies(Entity row, ConditionExpression condition)
    {
        var actual = condition.AttributeName == row.LogicalName + "id" ? row.Id : row.Contains(condition.AttributeName) ? row[condition.AttributeName] : null;
        return condition.Operator switch
        {
            ConditionOperator.Equal => Equals(actual?.ToString()?.ToLowerInvariant(), condition.Values[0]?.ToString()?.ToLowerInvariant()),
            ConditionOperator.In => condition.Values.Contains(actual),
            _ => throw new NotSupportedException(condition.Operator.ToString()),
        };
    }

    static Entity User(Guid id, string fullName, string? upn = null, bool disabled = false, Guid? applicationId = null)
    {
        var e = new Entity("systemuser", id) { ["fullname"] = fullName, ["isdisabled"] = disabled };
        if (upn is not null) e["domainname"] = upn;
        if (applicationId is not null) e["applicationid"] = applicationId.Value;
        return e;
    }

    static InventoryComponent Process(ConfigurableComponentKind kind, string name, EntityReference owner) =>
        new(kind, name, Guid.NewGuid(), true, Owner: owner);

    // ── Resolving the declared owner ─────────────────────────────────────────

    [Fact]
    public async Task Resolve_Upn_MatchesTheUsersDomainName()
    {
        var id = Guid.NewGuid();
        var service = Service(User(id, "Service Flows", upn: "svc-flows@contoso.com"));

        var owner = await ProcessOwnership.ResolveAsync(service, ProcessOwner.TryParse("SVC-flows@contoso.com")!, CancellationToken.None);

        owner.Should().Be(new OwnerPrincipal(id, "Service Flows", IsDisabled: false, IsApplicationUser: false));
    }

    [Fact]
    public async Task Resolve_AppId_MatchesTheApplicationUser()
    {
        var id = Guid.NewGuid();
        var service = Service(User(id, "# Flowline CI", applicationId: AppId));

        var owner = await ProcessOwnership.ResolveAsync(service, ProcessOwner.TryParse(AppId.ToString())!, CancellationToken.None);

        owner.Should().Be(new OwnerPrincipal(id, "# Flowline CI", IsDisabled: false, IsApplicationUser: true));
    }

    [Fact]
    public async Task Resolve_UnknownUpn_IsNull()
    {
        var owner = await ProcessOwnership.ResolveAsync(Service(), ProcessOwner.TryParse("gone@contoso.com")!, CancellationToken.None);

        owner.Should().BeNull();
    }

    [Fact]
    public async Task Resolve_DisabledUser_SaysSo()
    {
        var service = Service(User(Guid.NewGuid(), "Leaver", upn: "leaver@contoso.com", disabled: true));

        var owner = await ProcessOwnership.ResolveAsync(service, ProcessOwner.TryParse("leaver@contoso.com")!, CancellationToken.None);

        owner!.IsDisabled.Should().BeTrue();
    }

    // ── Reading the current owners ───────────────────────────────────────────

    [Fact]
    public async Task ReadOwners_NamesUsersAndTeams_ForFlowsAndClassicWorkflowsOnly()
    {
        var alice = Guid.NewGuid();
        var team = Guid.NewGuid();
        var ruleOwner = Guid.NewGuid();
        var service = Service(
            User(alice, "Alice", disabled: true),
            User(ruleOwner, "Rule Owner"),
            new Entity("team", team) { ["name"] = "Makers" });
        var inventory = new SolutionInventory(
        [
            Process(ConfigurableComponentKind.CloudFlow, "flow", new EntityReference("systemuser", alice)),
            Process(ConfigurableComponentKind.Workflow, "wf", new EntityReference("team", team)),
            Process(ConfigurableComponentKind.BusinessRule, "rule", new EntityReference("systemuser", ruleOwner)),
        ]);

        var owners = await ProcessOwnership.ReadOwnersAsync(service, inventory, CancellationToken.None);

        owners.Should().BeEquivalentTo(new Dictionary<Guid, OwnerPrincipal>
        {
            [alice] = new(alice, "Alice", IsDisabled: true, IsApplicationUser: false),
            [team] = new(team, "Makers", IsDisabled: false, IsApplicationUser: false, IsTeam: true),
        });
    }

    // ── When the hint prints ─────────────────────────────────────────────────

    static OwnerPrincipal Principal(string name, bool disabled = false) => new(Guid.NewGuid(), name, disabled, false);

    [Fact]
    public void HintOwners_OneEnabledOwner_IsEmpty()
    {
        var alice = Principal("Alice");

        ProcessOwnership.HintOwners([alice, alice]).Should().BeEmpty();
    }

    [Fact]
    public void HintOwners_TwoOwners_NamesBoth()
    {
        var alice = Principal("Alice");
        var bob = Principal("Bob");

        ProcessOwnership.HintOwners([alice, bob, alice]).Should().Equal(alice, bob);
    }

    [Fact]
    public void HintOwners_OneDisabledOwner_StillHints()
    {
        var leaver = Principal("Leaver", disabled: true);

        ProcessOwnership.HintOwners([leaver]).Should().Equal(leaver);
    }

    [Fact]
    public void HintOwners_NoProcesses_IsEmpty() =>
        ProcessOwnership.HintOwners([]).Should().BeEmpty();
}
