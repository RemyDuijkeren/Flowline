---
title: Flow and Workflow Owner per Environment - Plan
type: feat
date: 2026-12-13
topic: flow-owner-per-environment
artifact_contract: ce-unified-plan/v1
product_contract_source: ce-brainstorm
execution: code
---

# Flow and Workflow Owner per Environment - Plan

## Goal Capsule

- **Objective:** Every environment's cloud flows and classic workflows run under an owner the team chose on purpose, and getting there is one `flowline settings apply` instead of a hand reassignment per flow per environment.
- **Means:** a `ProcessOwner` setting in the settings file, reconciled by `settings apply` in a tier of its own between values and state (KTD1, KTD3).
- **Product authority:** GitHub issue #14 and the brainstorm dialogue of 2026-12-13. The Product Contract below wins on behavior; the Planning Contract wins on mechanism. Running it from `deploy` belongs to `deploy --settings-file` (idea 1 in `docs/ideation/2026-12-05-alm4dataverse-gap-ideation.html`) and is not this work.
- **Execution profile:** one PR, units U1 to U5 in order. Branch and worktree per the repo's `/ce-work` convention (`AGENTS.md`, Branching).
- **Stop conditions:** stop and ask if Dataverse refuses an `ownerid` write on an active or suspended cloud flow, or on a Draft classic workflow, for any reason other than privileges; either would invalidate KTD3.
- **Who finishes:** the implementer ships through review; the live check in the Verification Contract runs against automatevalue-test only.
- **Open blockers:** none.

---

## Product Contract

### Summary

The settings file gets one optional owner: a user by UPN or an application user by app ID. `settings apply` reassigns every cloud flow and classic workflow in the solution whose owner differs, and leaves each one on or off as the file says. `settings capture` never writes an owner, but both commands point out mixed or disabled owners so teams find the setting when it matters.

### Problem Frame

Cloud flows and background classic workflows run as their owner, and a cloud flow runs on its owner's license and request limits. After an import, the importing identity owns what it created: a developer's own account when deploying from a laptop, the pipeline's service principal in CI. When that developer leaves or loses a license, the flows stop; Microsoft's troubleshooting for "Disabled users cannot access the system" is this case.

Fixing it today is manual, per flow, per environment: turn the flow off, change the owner, turn it back on. Solo developers and small teams want a stable named owner so a departure breaks nothing. Others want flows owned by a service principal, which Power Automate supports for solution-aware flows.

The settings file already holds per-environment state the import cannot carry (CONCEPTS.md:150), but no code reads or writes a process owner today.

### Key Decisions

- **One owner per settings file, no per-flow override.** ALM4Dataverse ships the same granularity (one owner per solution per environment, `pipelines/scripts/deploy.ps1:251-262` in their repo) without an override. (session-settled: user-approved, chosen over a per-flow override: no real case needs one yet, and it can be added without breaking the file.) Governs R1, R2.
- **Cloud flows and classic workflows only.** Those are the process types whose owner changes how they run. (session-settled: user-approved, chosen over every process type as ALM4Dataverse does: business rules, business process flows and actions don't run differently under another owner.) Governs R3.
- **Owner is applied by `settings apply`, not by a deploy step.** Ownership is environment state, the same class as activation. (session-settled: user-approved, chosen over a fixed deploy step and over building `deploy --settings-file` in the same work: deploy picks this up when idea 1 lands.) Governs R4.
- **Capture never writes an owner; it reports instead.** (session-settled: user-approved, chosen over writing the owner when all processes share one, which would pin whichever developer happened to import, and over an opt-in capture flag, which nobody would discover.) Governs R11, R12.
- **Cloud flows are reassigned in place; only classic workflows are turned off and on.** Microsoft's own code sample sets `ownerid` on a cloud flow without turning it off, and the maker portal changes the owner of a running flow; `PublishedWorkflowOwnershipChange` (0x8004500C) is documented for published classic workflows. (session-settled: user-directed, chosen over turning every active process off and on as ALM4Dataverse does: a state change nobody needs adds a trigger gap and a failure point.) Governs R5, R6, R7.
- **Licensing is advised, not checked.** Flowline cannot see license assignments, so it names the rule when it matters and leaves the check to the user. Governs R13, R14.

### Requirements

**Declaring the owner**

- R1. The settings file can declare one owner, identified either by UPN (a user) or by application ID (an application user), in a form that makes the kind unambiguous.
- R2. A file with no owner leaves every process's ownership untouched, matching the rule that what the file doesn't name stays as it is.
- R3. A declared owner applies to every cloud flow and classic workflow in the solution, background and real-time alike; business rules, business process flows and actions are never reassigned.

**Applying the owner**

- R4. `settings apply` reassigns each cloud flow and classic workflow whose current owner differs from the declared one, and leaves the rest alone.
- R5. A cloud flow is reassigned without any change to its state. A classic workflow that is on is turned off, reassigned, and turned back on, because Dataverse only lets a published classic workflow be assigned to the caller.
- R6. After reassignment, a process the file names ends in the state the file declares, and a process it doesn't name ends in the state it had before, so an undeclared process that was off stays off.
- R7. A suspended cloud flow the file doesn't name stays suspended after reassignment; declaring it on in the file turns it on under the new owner.
- R8. When the declared owner doesn't exist or is disabled in the target, apply reports it once with the fix and reassigns nothing, applies the rest of the file, and exits with the partial-success code.
- R9. When one process fails to reassign or fails to turn back on under its new owner, apply reports that process with the likely cause and the fix, carries on with the others, and exits with the partial-success code.
- R10. `--dry-run` lists every reassignment apply would make, without changing anything.

**Discovery**

- R11. `settings capture` never writes an owner into the file.
- R12. `settings capture` and `settings apply` both print a hint when the solution's cloud flows and classic workflows have more than one owner, or any of them is owned by a disabled user, naming the owner setting as the fix; the hint prints whether or not an owner is declared, and on apply it reflects the owners left after reassignment.

**Licensing**

- R13. When the declared owner is an application user, apply prints one line saying flows with premium connectors then need a Process license, a flow group, or a designated licensed user.
- R14. The wiki's settings page explains choosing an owner: user versus application user, the licensing rules from R13, the multiplexing risk of a shared service account, and that a license switch after an owner change can take up to 7 days unless the flow is edited and saved.

### Key Flows

- F1. Pin a stable owner in an existing environment
  - **Trigger:** A team wants PROD flows owned by a service account instead of the developer who imported them.
  - **Steps:** Add the owner to the settings file; run `settings apply prod --dry-run` to see the reassignments; run `settings apply prod`.
  - **Outcome:** Every cloud flow and classic workflow is owned by the service account and is on or off as the file says.
  - **Covered by:** R1, R4, R5, R6, R10
- F2. Discover the setting
  - **Trigger:** A developer captures settings from an environment whose flows are owned by two people, one since disabled.
  - **Steps:** `settings capture` writes state as today and prints the mixed and disabled owner hint.
  - **Outcome:** The developer learns about the owner setting at the moment it matters, without capture having chosen an owner for them.
  - **Covered by:** R11, R12

### Acceptance Examples

- AE1. **Covers R5, R6.** Given a declared owner and an active cloud flow owned by someone else that the file doesn't name, when `settings apply` runs, then the flow is reassigned and stays on, with no state write. An active classic workflow in the same position is turned off, reassigned, and turned on again.
- AE2. **Covers R6.** Given the file declares a cloud flow off and its owner differs, when `settings apply` runs, then the flow is reassigned and stays off.
- AE3. **Covers R7.** Given a cloud flow suspended because its owner was disabled, when `settings apply` runs with a valid owner, then the flow is reassigned and stays suspended unless the file declares it on, in which case it ends on under the new owner.
- AE4. **Covers R8.** Given the declared UPN has no user in the target, when `settings apply` runs, then no process is reassigned, the missing owner is reported once with the fix, environment variables and states are still applied, and the run exits with the partial-success code.
- AE5. **Covers R9.** Given one classic workflow cannot be turned on under the new owner, when `settings apply` runs, then that workflow is reported with its fix, the other processes are reassigned, and the run exits with the partial-success code.
- AE6. **Covers R2, R12.** Given no owner in the file and flows owned by two users, when `settings apply` runs, then no ownership changes and the hint names both owners.
- AE7. **Covers R10.** Given a declared owner, when `settings apply --dry-run` runs, then each reassignment is listed and nothing changes in the environment.

### Scope Boundaries

**Deferred for later**

- Running owner reassignment from `deploy`; it arrives with `deploy --settings-file` (idea 1).
- A per-flow owner override.
- `settings set` for the owner alone. Editing the file and running `settings apply` covers it, and the settings command shape was kept as is on 2026-11-01 unless new friction appears.
- Setting the designated licensed user (`licensee_systemuserid`) from the file. It also needs that user added as co-owner, which is a sharing change.
- Forcing the license switch after an owner change by editing and saving the flow.

**Out of scope**

- Business rules, business process flows, actions and desktop flows (R3).
- Creating the application user, sharing connections, or assigning licenses; Flowline reports what is missing and the user fixes it.
- Changing which connection a connection reference points to; connection references already have their own section in the file.

### Dependencies / Assumptions

- The identity running Flowline holds `prvChangeOwnerIdOfWorkflow` and "Act on Behalf of Another User" in the target; System Administrator has both.
- Business rules keep running when their owner is disabled. No Microsoft page found states it; it follows from them running in the editing user's context.
- Events arriving while a classic workflow is briefly off during reassignment don't trigger it. This happens once per workflow per owner change and is accepted. Cloud flows have no such gap.
- A UPN and an application ID are the same across the tenant, so one owner in the shared `deploymentSettings.json` works for every environment that has that user or application user (`src/Flowline.Core/Configure/SettingsFileLocator.cs:60-85`).

### Sources / Research

- GitHub issue #14, "Flow and workflow ownership per environment".
- Settings apply semantics: partial declaration and absent means untouched (`src/Flowline.Core/Configure/SettingsDocument.cs:6-12`), capture writes only components that are off (`src/Flowline.Core/Configure/ConfigurePullService.cs:179-182`), failures continue and exit 18 (`src/Flowline.Core/Configure/ApplyOutcome.cs:76-79`), suspended flows handled in `src/Flowline.Core/Configure/ComponentStateWriter.cs:94`.
- Process state written through `statecode`/`statuscode`, cloud flow category 5 and classic workflow category 0 (`src/Flowline.Core/Configure/ComponentStateWriter.cs:134-149`, `src/Flowline.Core/Configure/SolutionComponentInventory.cs:244-247`).
- `deploy` does not read the settings file (`src/Flowline/Commands/DeployCommand.cs:599`); `deploy --settings-file` is planned in `docs/plans/2026-12-10-2244-refactor-deploy-single-import-flow-plan.md`.
- Existing `systemuser` lookup to reuse: `src/Flowline.Core/Plugins/PluginReader.cs:504-510`.
- ALM4Dataverse reference implementation: `pipelines/scripts/deploy.ps1:244-310` and `docs/config/alm-config.md:561` in github.com/ALM4Dataverse/ALM4Dataverse.
- Microsoft Learn: [Support for service principal owned flows](https://learn.microsoft.com/power-automate/service-principal-support), [Change the owner of a cloud flow](https://learn.microsoft.com/power-automate/change-cloud-flow-owner), [Assign a user license to a flow owned by a service principal](https://learn.microsoft.com/power-automate/assign-user-license-service-principal-flow), [Web service error codes](https://learn.microsoft.com/power-apps/developer/data-platform/reference/web-service-error-codes) (`PublishedWorkflowOwnershipChange`, 0x8004500C), [Manage security for business process flows](https://learn.microsoft.com/power-automate/developer/business-process-flows-code#manage-security-for-business-process-flows).

---

## Planning Contract

Product Contract preservation: R5, R7, R12, AE1, AE3, AE5 and one assumption changed on 2026-12-13 after the user directed that cloud flows are reassigned without a state change; a Key Decision records it. IDs unchanged. Its four Deferred-to-Planning questions are answered by KTD1, KTD3, KTD8 and the U4 wording note, and the section was removed.

### Key Technical Decisions

- KTD1. **A top-level `ProcessOwner` string, typed by Flowline.** A value containing `@` is a UPN, a GUID is an application ID, and anything else fails the file read with `ConfigInvalid` before any connection. "Process" is Dataverse's own name for the table holding both flows and workflows, so the key says what it governs. Typed rather than left in the pass-through bag because capture rebuilds the pass-through bag from PAC's skeleton alone (`src/Flowline.Core/Configure/ConfigurePullService.cs:77-79`), which would silently drop the line on the next capture. Implements R1, R11. (session-settled: user-directed, chosen over a `{ "Upn": ... }` / `{ "ApplicationId": ... }` object, which matches the shape PAC is known to ignore but adds ceremony, and over separate keys per kind, which split one concept: the `@` versus GUID test already makes the kind unambiguous.)
- KTD2. **Literal value only; no `${NAME}` reference.** A UPN or app ID is not a secret and is tenant-wide, and per-role files already carry per-environment owners. Reference support stays cheap to add later through `src/Flowline.Core/Configure/SettingsValueReferences.cs`. Implements R1.
- KTD3. **Owner reconciliation is its own apply tier, between values and state.** A cloud flow gets one `ownerid` write and nothing else. A classic workflow that is on is turned off, gets the `ownerid` write, then is turned back on only when the file doesn't name it; one the file names is left off and the state tier applies its declared state under the new owner. When the `ownerid` write faults after a classic workflow was turned off, the tier turns it back on if the file doesn't name it, so a missing privilege never leaves workflows off. Implements R4 to R7, R9.
- KTD4. **The state tier sees post-reassignment state.** A normal run hands the state tier an inventory updated for every classic workflow the owner tier left off, so a declared-off workflow reports Unchanged instead of a second write. A dry run writes nothing and passes the inventory through unchanged. Implements R6, R10.
- KTD5. **The owner is written as an `ownerid` update on the workflow row,** the same direct-update style the codebase uses for state (`src/Flowline.Core/Configure/ComponentStateWriter.cs:47-49`), not the deprecated `AssignRequest`. Implements R4.
- KTD6. **One owner lookup per run, then pure logic.** The declared owner resolves to one `systemuser` row (`domainname` for a UPN, `applicationid` for an app ID; reading `isdisabled`, `fullname`). Current owners of all cloud flows and classic workflows resolve in one batched query. Hint and licensing decisions are pure functions over those results, testable without Dataverse. A team owner counts as a different owner and is named as a team. Implements R8, R12, R13.
- KTD7. **Ownership outcomes travel in `ApplyOutcome` beside component outcomes,** and their failures count toward `PartialSuccess` (`src/Flowline.Core/Configure/ApplyOutcome.cs:76-79`). An unresolvable owner is one failed outcome for the owner itself, not one per process. Implements R8, R9.
- KTD8. **A privilege fault on reassignment or reactivation names the missing privilege.** `ComponentStateWriter.DescribeFault` gains a branch for Dataverse's privilege-denied fault that names `prvChangeOwnerIdOfWorkflow` or "Act on Behalf of Another User" depending on the step that failed. Implements R9.

### High-Level Technical Design

Per process the owner tier decides from three facts: its category, its current state, and whether the file names it. The table and diagram carry the same rule; the table is authoritative.

| Process | Current state | Named by the file | Owner tier does | State tier then |
|---|---|---|---|---|
| Cloud flow | Any | Either | Reassign | Applies the declared state, if any |
| Classic workflow | Active | No | Off, reassign, on | Nothing |
| Classic workflow | Active | Yes | Off, reassign | Applies the declared state |
| Classic workflow | Draft | Either | Reassign | Applies the declared state, if any |
| Classic workflow | Active, reassign faulted | No | Off, reassign fails, on | Nothing; reported failed |

```mermaid
flowchart TB
  A[Owner differs from ProcessOwner] --> B{Cloud flow?}
  B -->|yes| W[Write ownerid]
  B -->|no| C{Active?}
  C -->|no| W
  C -->|yes| D[Turn off] --> E[Write ownerid]
  E --> F{Named by the file?}
  F -->|yes| G[Leave off; state tier applies declared state]
  F -->|no| H[Turn on, whether or not the write succeeded]
```

Apply order after this change: values and connection references, then owner, then state, then form publish.

### Assumptions

- Dataverse accepts an `ownerid` update on an active or suspended cloud flow. Microsoft's code sample (Work with cloud flows using code, "Update a cloud flow") writes `ownerid` on a flow without turning it off, but doesn't show it on a running one; the live check confirms both states.
- Dataverse accepts an `ownerid` update on a Draft classic workflow from a System Administrator caller.

### Risks & Dependencies

- **Trigger gap.** Each reassigned active classic workflow is off for the length of two updates. Accepted per the Product Contract's assumptions.
- **PAC and a top-level string.** `pac solution import --settings-file` ignored unknown top-level object sections in a live import on 2026-09-06 (`docs/plans/2026-09-06-1512-feat-deploy-settings-file-plan.md:73`); a top-level string is untested. The live check runs one import with `ProcessOwner` present. If PAC rejects it, switch KTD1 to the object form before merge; only U1's parsing changes.

---

## Implementation Units

### U1. ProcessOwner in the settings file

**Goal:** The settings file reads, validates, writes and carries forward a `ProcessOwner` value.

**Requirements:** R1, R2, R11; KTD1, KTD2.

**Dependencies:** none.

**Files:**
- `src/Flowline.Core/Configure/SettingsDocument.cs`
- `src/Flowline.Core/Configure/SettingsFileReader.cs`
- `src/Flowline.Core/Configure/ConfigurePullService.cs`
- `tests/Flowline.Core.Tests/Configure/SettingsFileReaderTests.cs`
- `tests/Flowline.Core.Tests/Configure/ConfigurePullServiceTests.cs`

**Approach:**
1. Add a typed, nullable owner property to the document with a parsed kind (UPN or app ID), alongside the existing section constants.
2. Read it in the reader's property switch; reject a non-string, empty, or unrecognized value with `ConfigInvalid` naming the accepted forms.
3. Write it when set, before the state sections, so a round-trip keeps it.
4. Capture copies the existing file's owner into the merged document untouched and never derives one from the environment.

**Patterns to follow:** the state-section handling in `SettingsFileReader.Read`/`Write`; `SettingsDocument.StateSection` as the single map.

**Test scenarios:**
- A UPN value reads as a user owner; a GUID reads as an application owner.
- `"ProcessOwner": "svc-flows"` fails with `ConfigInvalid` and a message naming both accepted forms.
- An empty string and a non-string value both fail the same way.
- A file without the key reads with no owner, and writing it back adds no key.
- Read then write of a file with an owner is byte-identical.
- Capture over an existing file with an owner keeps the owner; capture over a file without one writes none.

**Verification:** the owner survives read, write and capture round-trips; invalid values stop before connecting.

### U2. Process owners in the inventory

**Goal:** Apply and capture know each cloud flow's and classic workflow's current owner, and can resolve the declared owner.

**Requirements:** R3, R8, R12; KTD6.

**Dependencies:** none.

**Files:**
- `src/Flowline.Core/Configure/SolutionComponentInventory.cs`
- `src/Flowline.Core/Configure/ProcessOwnership.cs` (new)
- `tests/Flowline.Core.Tests/Configure/SolutionComponentInventoryTests.cs`
- `tests/Flowline.Core.Tests/Configure/ProcessOwnershipTests.cs` (new)

**Approach:**
1. Add `ownerid` to the workflow query and carry the owner reference on inventory components of the cloud flow and classic workflow kinds only.
2. New core type resolves the declared owner (one query) and the current owners (one batched `systemuser` query plus team names), and produces a summary: distinct owners, disabled owners, and whether the declared owner is an application user.
3. Pure functions on that summary decide the hint (R12) and the licensing line (R13); wording stays in the command project.

**Patterns to follow:** `ReadWorkflowsAsync` query style and the `EnsureInLimit` guard; `PluginReader.SystemUserExistsAsync` for the `systemuser` query shape.

**Test scenarios:**
- Inventory rows for flows and classic workflows carry their owner; business rules, BPFs and actions don't need one.
- Declared UPN resolves through `domainname`; declared app ID through `applicationid`.
- Declared owner absent from the environment resolves to "not found"; disabled resolves to "disabled".
- Two distinct owners produce a mixed-owners hint naming both.
- One disabled owner produces a disabled-owner hint even when all processes share it.
- One enabled owner for every process produces no hint.
- A team owner is named as a team and counts as distinct.
- An application-user owner sets the licensing flag; a user owner doesn't.

**Verification:** the summary answers every question R8, R12 and R13 ask, with no Dataverse call beyond the two lookups.

### U3. Owner tier in apply

**Goal:** `settings apply` reassigns mismatched processes and leaves each in the right state.

**Requirements:** R4 to R10; KTD3, KTD4, KTD5, KTD7, KTD8. Governed by the Product Contract Key Decisions on scope (R3) and on apply-only (R4).

**Dependencies:** U1, U2.

**Files:**
- `src/Flowline.Core/Configure/ConfigureApplyService.cs`
- `src/Flowline.Core/Configure/ProcessOwnerWriter.cs` (new)
- `src/Flowline.Core/Configure/ComponentStateWriter.cs`
- `src/Flowline.Core/Configure/ApplyOutcome.cs`
- `tests/Flowline.Core.Tests/Configure/ConfigureApplyServiceTests.cs`
- `tests/Flowline.Core.Tests/Configure/ProcessOwnerWriterTests.cs` (new)
- `tests/Flowline.Core.Tests/Configure/ApplyExitCodeTests.cs`

**Approach:**
1. Insert the owner tier after tier 1 when the document declares an owner; skip it entirely otherwise (R2).
2. Resolve the declared owner once; on not-found or disabled, record one failed ownership outcome and move on to the state tier (R8).
3. Per mismatched process, follow the HTD table through a new writer that reuses `ComponentStateWriter.BuildStateUpdate` for the off and on writes and catches `FaultException<OrganizationServiceFault>` per process.
4. Return the inventory snapshot per KTD4 for the state tier.
5. Extend `ApplyOutcome` with ownership outcomes, its failure count, and its summary line.

**Execution note:** start with the HTD table as failing tests against a substituted service, one test per row.

**Patterns to follow:** `ComponentStateWriter.ApplyAsync` for report-only handling and fault mapping; `ConfigureApplyServiceTests` for substituted-service setup.

**Test scenarios:**
- Covers AE1. Active cloud flow, undeclared, wrong owner: one `ownerid` write, no state writes.
- Covers AE1. Active classic workflow, undeclared, wrong owner: off, owner, on, in that order.
- Covers AE2. Active classic workflow, declared off, wrong owner: off, owner; state tier reports Unchanged.
- Active cloud flow, declared off, wrong owner: owner write, then the state tier turns it off.
- Covers AE3. Suspended cloud flow, undeclared: owner write only, stays suspended.
- Covers AE3. Suspended cloud flow, declared on: owner write, then the state tier activates it.
- Draft classic workflow, undeclared: owner write only, stays Draft.
- Right owner already: no writes for that process.
- Covers AE4. Declared UPN not found: no owner writes, one failed outcome, values and states still applied, exit `PartialSuccess`.
- Owner write fault on one cloud flow: that flow fails with its detail and keeps its state, the next process is still handled, exit `PartialSuccess`.
- Owner write fault on an active undeclared classic workflow: it is turned back on under its old owner and reported failed.
- Covers AE5. Reactivation fault after a successful owner write on a classic workflow: reported failed and left off, with the fix naming the activation privilege.
- Covers AE7. Dry run: no service writes, one "would reassign" outcome per mismatched process.
- Covers AE6. No owner declared: no owner writes even when owners differ.
- Business rules with another owner are never touched (R3).

**Verification:** every HTD table row and AE1 to AE7 has a passing test; exit codes match `ApplyOutcome`'s existing contract.

### U4. Apply and capture output

**Goal:** Operators see reassignments, the mixed or disabled owner hint, and the licensing line.

**Requirements:** R9, R12, R13.

**Dependencies:** U2, U3.

**Files:**
- `src/Flowline/Commands/SettingsApplyCommand.cs`
- `src/Flowline/Commands/SettingsCaptureCommand.cs`
- `src/Flowline/Commands/SettingsSupport.cs`
- `tests/Flowline.Tests/SettingsCommandTests.cs`

**Approach:**
1. Apply prints one line per reassignment (old to new owner name), one line per failure with its fix, the owner-not-found line once, and the summary count.
2. Capture prints the hint from U2 after its existing New/Vanished lines. Apply computes it from the owners left after reassignment (R12), so it prints only when no owner is declared or some processes kept their old owner.
3. Apply prints the licensing line once when the declared owner is an application user.
4. Message builders live in `SettingsSupport` beside the existing ones; wording per `docs/tone-of-voice.md`, checked with `/tone` where available.

**Patterns to follow:** `SettingsApplyCommand.Report` ordering and `SettingsSupport.Build*Line` builders.

**Test scenarios:**
- Reassignment line names the process and both owners; dry run uses the would-change wording.
- Mixed owners hint appears on capture and on apply without a declared owner.
- No hint on apply when a declared owner reassigned every process; the hint names the leftovers when one reassignment failed.
- No hint when every process has one enabled owner.
- Licensing line appears once for an app-ID owner and not for a UPN owner.
- Owner-not-found line names the UPN and the fix (add the user or application user to the environment).

**Verification:** a Release build run shows each line once in the right place, and exit codes are unchanged from U3.

### U5. Documentation

**Goal:** Users can find, choose and apply an owner from the docs.

**Requirements:** R14.

**Dependencies:** U4.

**Files:**
- `../Flowline.wiki/09-Settings.md`
- `CHANGELOG.md`
- `CONCEPTS.md`
- `plugin/skills/flowline/SKILL.md`

**Approach:**
1. Wiki: a "Process owner" section on the settings page with the file example, user versus application user, the licensing rules, the multiplexing risk and the 7-day switch, per R14 and `../Flowline.wiki/AGENTS.md`.
2. CHANGELOG: an entry under Unreleased.
3. CONCEPTS.md: extend the settings-file entry with ProcessOwner.
4. Plugin skill: mention the setting where the settings file is described, after a literal search per `docs/solutions/conventions/cli-surface-change-doc-sweep.md`.

**Test expectation:** none -- documentation only.

**Verification:** the doc sweep search finds every place that lists settings-file sections, and each mentions `ProcessOwner`.

---

## Verification Contract

| Check | Command or action | Proves |
|---|---|---|
| Build | `dotnet build Flowline.slnx -c Release` | Compiles in CI configuration |
| Core tests | `dotnet test tests/Flowline.Core.Tests` | U1 to U3 behavior |
| CLI tests | `dotnet test tests/Flowline.Tests` | U4 output and exit codes |
| Full suite | `dotnet test Flowline.slnx` | No regression in other settings commands |
| Tone | `/tone` on changed `.cs` files, or a manual pass against `docs/tone-of-voice.md` | Message wording |
| Live check | On automatevalue-test: run apply with a `ProcessOwner` over a solution with one active cloud flow, one suspended or off cloud flow and one active classic workflow, all owned by another user, then confirm in the maker portal that each has the new owner and its prior state | KTD3 and both Assumptions |
| PAC tolerance | On automatevalue-test: `pac solution import --settings-file` with a file containing `"ProcessOwner": "<upn>"` beside the state sections; the import succeeds | KTD1 is safe for `deploy --settings-file` |

---

## Definition of Done

- Every unit's test scenarios exist and pass, and the full suite passes.
- The live check and the PAC tolerance check passed on automatevalue-test, or its failure is reported with output.
- CLI messages follow `docs/tone-of-voice.md`.
- Wiki, CHANGELOG, CONCEPTS.md and plugin skill updated per U5.
- No dead-end or experimental code from abandoned approaches remains in the diff.
