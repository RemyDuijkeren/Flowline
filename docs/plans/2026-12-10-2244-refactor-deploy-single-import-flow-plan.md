---
title: Deploy Single Import Flow - Plan
type: refactor
date: 2026-12-10
topic: deploy-single-import-flow
artifact_contract: ce-unified-plan/v1
product_contract_source: ce-plan-bootstrap
execution: code
---

# Deploy Single Import Flow - Plan

## Goal Capsule

- **Objective:** Every `deploy`, whether it packs from the repo or imports a zip, behaves the same after the zip exists, and the output says which input it used. A deploy feature added next (`--settings-file` first) is written once and holds on every route.
- **Means:** one shared "produce the zip from source" step that `pack` and `deploy` both run first, then a single deploy flow that only ever works from a zip in hand (KTD1, KTD2, KTD3).
- **Product authority:** the Product Contract decides behavior; the Planning Contract decides mechanism within it; a unit overrides neither.
- **Execution profile:** one PR, on its own branch with a worktree (`/ce-work` sets it up, per `AGENTS.md` Branching). Lands before `deploy --settings-file`.
- **Stop conditions:** stop and ask if keeping the command surface unchanged (R1) turns out to need a new flag or a changed `--path` meaning. Stop and ask if a route needs a guard the other routes skip, beyond those R4 and R5 name, because that reopens the three-route split.
- **Finishes the work:** the executor through `/ce-work`, including a Release-build `deploy --dry-run` per route when a TEST environment is reachable; if none is, the user runs those checks. The user ships.
- **Open blockers:** none.

---

## Product Contract

**Product Contract preservation:** new plan, no upstream contract.

### Summary

`deploy` gets one input, a solution zip, from one of two sources: packed from the repo by the same step `pack` uses, or given with `--path`. Packing happens first, before any environment is contacted. From there every route runs the same flow: read the zip's manifest, check the target, run the DTAP gate, import, run post-deploy checks. Each deploy prints one line naming its input. Commands, flags and exit codes stay the same.

### Problem Frame

`src/Flowline/Commands/DeployCommand.cs` (893 lines) decides per route in about 40 places: pack from the repo, `--path` inside a project, and `--path` with no project (standalone). The routes already drift: the version for the DTAP gate comes from the local `Solution.xml` on one route and the zip manifest on the others, the drift check runs at a different point than in `pack`, and comments hold one route to "behave exactly as it does today" while the others move. Each new deploy feature has to be reasoned through three times, and `deploy --settings-file` (`docs/plans/2026-09-06-1512-feat-deploy-settings-file-plan.md`) is next in line.

`pack` (`src/Flowline/Commands/PackCommand.cs`) shares the packing code with `deploy` but repeats the git-clean, build and drift guards around it.

### Key Decisions

- **The command surface stays as it is.** No new flag, `--path` keeps its meaning. (session-settled: user-directed, chosen over a hard split where `deploy` only imports and the user runs `pack` first: that breaks the one-command `clone -> push -> pull -> deploy` loop and loses the guarantees a repo deploy gives.) Governs R1.
- **No `--pack` flag.** (session-settled: user-directed, chosen over `deploy --pack` combining a hard split with an opt-in pack: it duplicates the choice `--path` already makes and adds an invalid flag combination.) Governs R1.
- **Pack first, before the target check.** (session-settled: user-directed, chosen over packing late after the cheap target checks: packing takes seconds, and pack-first gives one offline phase then one online phase.) Governs R2, R6.
- **The output order change is accepted.** Drift and pack failures now show before the environment check line (git-clean and build already did), when several failures apply the first in the new order decides the exit code, and a refused deploy leaves its zip in `artifacts/`. (session-settled: user-directed, chosen over preserving today's order, which would need the two-phase input this plan avoids.) Governs R6.
- **One route line on every route; standalone's identity note folds into it.** (session-settled: user-directed, chosen over keeping the standalone note separate or showing the line only with `--verbose`.) Governs R7.
- **STRATEGY.md's stale "there is no `pack`" text is fixed in this work.** (session-settled: user-directed, chosen over a separate doc change.) Governs R11.

### Requirements

**Command surface**

- R1. `deploy` and `pack` accept the same arguments, flags and `--force` specifiers as today, and each failure on its own returns the same exit code as today. When one run has several failures, the first in the new order decides the code.

**Producing the zip**

- R2. A `deploy` without `--path` produces its zip with the same step `pack` runs, before contacting any environment and after the offline target resolution, which stays the first check.
- R3. That step owns the git-clean check, the build under `--binaries-from-build`, the drift check, the mapping-file note and the pack itself, and reports the version and the last commit of the deploy inputs. Neither command repeats those guards outside it.
- R4. `deploy --path` inside a project still skips git-clean, build and drift, and still checks the zip's solution name and managed flag against `.flowline`.
- R5. The solution checker and the CI artifact handoff stay in each command: `pack` checks without an environment, `deploy` checks against the target before import, as today.

**One deploy flow**

- R6. After the zip exists, every route runs the same sequence: read the zip manifest, check the target, DTAP gate on the manifest's version, first-import confirmation, holding-solution check, CI handoff, unpack, pre-import checks, import, post-import checks. `--dry-run` stops before import on every route, as today.
- R7. Every deploy prints one route line before the target check, naming the input: the commit it packed from, or the zip it imports, with standalone marked as such.
- R8. The `deployed/<env>` tag line still prints only when the zip was packed from the repo for a role target.
- R9. The source-trust note and the orphan cleanup's source folder depend on whether the zip was packed from this checkout, not on whether its commit is known, with the same verdicts as today per route.

**Verification**

- R10. The deploy step order per route is pinned by tests that run without PAC, git or Dataverse, first at today's order and then at the new one, so the test diff shows the accepted change.

**Docs**

- R11. CHANGELOG, wiki, README, plugin skill, CLI help, STRATEGY.md and the test-goal doc describe the new order and route line, closed with one literal search per `docs/solutions/conventions/cli-surface-change-doc-sweep.md`.

### Success Criteria

- A Release-build `deploy test --dry-run` on each of the three routes shows the route line, then the target check, and the same post-deploy checks as today.
- The number of route checks in `DeployCommand.cs` drops to the input step and the places R8 and R9 name.

### Scope Boundaries

- No `deploy --settings-file`; it builds on this.
- No change to the post-deploy services, their order, or `src/Flowline/Program.cs` registration.
- No move of code into `Flowline.Core`: the zip step starts `git`, `dotnet` and `pac`, so it stays in `Flowline` per the project boundary rule in `AGENTS.md`.
- No change to `drift`, `settings` or `status`, which reuse standalone helpers from `DeployCommand`; they keep the standalone identity note.
- Not built: cleaning up the zip a refused deploy leaves in `artifacts/`. `--dry-run` already leaves one and `artifacts/` is regenerated output; revisit if users report clutter.

#### Deferred to Follow-Up Work

- `docs/auth.md:69` has a stale `flowline deploy --prod` example; unrelated, mention only.

### Sources / Research

- `docs/solutions/architecture-patterns/post-deploy-service-di-fanout-protocol.md`: registration order is execution order, and post-deploy services read the unpacked zip. Untouched here.
- `docs/solutions/logic-errors/packed-vs-unpacked-solution-zip-layout.md`: `solution.xml` sits at the zip root; the manifest reader already handles it.
- `docs/solutions/runtime-errors/spectre-console-status-prompt-exclusivity.md`: never prompt inside a spinner; the first-import prompt keeps running outside one.
- `docs/solutions/architecture-patterns/managed-unmanaged-type-guard-in-deploy-command-2026-06-07.md` and the DTAP-gate solution doc state the gate and type guard run before packing. That stops being true; U5 updates them.
- `docs/solutions/conventions/cli-surface-change-doc-sweep.md`: one literal search over all doc surfaces.

---

## Planning Contract

### Key Technical Decisions

- KTD1. **The zip step is a shared service step, not a command calling a command.** `deploy` calls the same zip-producing step in `src/Flowline/Services/SolutionPackService.cs` that `pack` calls; it never runs `PackCommand`. Running the command would double the checker, the CI handoff and the output, and leak `pack`'s `--output` into `deploy`. (session-settled: user-approved, chosen over `deploy` invoking the `pack` command: double output and checking.) Governs R2, R3, R5.
- KTD2. **The input says what is known about the zip.** It carries the zip path, whether it was packed from this checkout, and the last commit of the deploy inputs (which can be unknown even when packed here). A `--path` input carries the path only. The tag line keys on the commit (R8); the trust note and orphan source folder key on packed-from-checkout (R9), so a source deploy with no resolvable commit still gets today's "Couldn't name the checkout's commit" note. Governs R8, R9.
- KTD3. **The DTAP gate always reads the version from the zip manifest.** The packed zip carries the same version as the local `Solution.xml`, so the result is unchanged, and the local read in `deploy` goes. `pack` keeps reading `Solution.xml` to name the zip before it exists. Governs R6.
- KTD4. **The deploy pre-import order is a pure, testable sequence that the command executes.** The order of the pre-import steps per route (input, route line, target check, gate, first-import, holding check, CI handoff) is written as one small ordered list derived from the route and flags. The command walks that list, so the test pins what runs, not a description beside it. Post-deploy services keep their own DI order. (session-settled: user-directed, chosen over recorded real dry-runs or both: no live environment needed, runs in CI.) Governs R10.
- KTD5. **Characterize before moving.** The sequence of KTD4 is introduced first at today's order, with tests, and only then reordered. Governs R10.
- KTD6. **Route line wording follows `docs/tone-of-voice.md`.** Exact text is decided in U3 against the guide; the standalone variant replaces `BuildStandaloneIdentityNote` in `deploy` only, and that builder stays for `drift` and `settings`. Governs R7.
- KTD7. **Per-command wording in guard messages stays.** Git-clean and drift messages keep naming the command that ran them (`pack` or `deploy`), as `SolutionPackService` does today and `tests/Flowline.Tests/` pins. Governs R1.

### High-Level Technical Design

Today and after, the pre-import part of `deploy`:

```mermaid
flowchart TB
  subgraph today[Today]
    A1[git-clean, build: packed route only] --> A2[target check]
    A2 --> A3[version: Solution.xml or zip manifest]
    A3 --> A4[DTAP gate] --> A5[first-import] --> A6[drift: packed route only]
    A6 --> A7[holding check] --> A8[pack: packed route only] --> A9[CI handoff, unpack, checks, import]
  end
  subgraph after[After]
    B1{--path?} -->|no| B2[zip step: git-clean, build, drift, mapping note, pack]
    B1 -->|yes| B3[zip given]
    B2 --> B4[route line]
    B3 --> B4
    B4 --> B5[read zip manifest] --> B6[target check] --> B7[DTAP gate] --> B8[first-import]
    B8 --> B9[holding check] --> B10[CI handoff, unpack, checks, import]
    B10 --> B11[tag line if commit known]
  end
```

Directional sketch of the KTD4 sequence (not a signature):

```text
steps(route, flags) -> ordered list of step names
  every route starts with ResolveTarget (offline, no environment contact)
  from-source:   ProduceZip, RouteLine, ReadManifest, TargetCheck, DtapGate, FirstImport, HoldingCheck, CiHandoff
  zip-in-project: RouteLine, ReadManifest, CheckNameAndManaged, TargetCheck, DtapGate, FirstImport, HoldingCheck, CiHandoff
  standalone:     RouteLine, ReadManifest, TargetCheck, DtapGate, FirstImport, HoldingCheck, CiHandoff
  --dry-run drops CiHandoff (as today)
```

### Assumptions

- The packed zip's manifest version always equals the committed `Solution.xml` version (KTD3). The pack stages committed files only, so this holds; U3's tests check it.

### System-Wide Impact

- CI pipelines that run `deploy` see drift and pack failures before the environment line. A single failure keeps its exit code; a run with several failures can now return the drift or pack code where it returned a target or gate code before (R1).
- `DriftCommand`, `SettingsCommandBase`, `SettingsSupport` and `StatusCommand` call `DeployCommand` statics (`ResolveStandalone`, `ReadArtifactSolutionManifest`, `ResolveStandaloneSolution`, `ParseSolutionManifest`, `BuildStandaloneIdentityNote`). They stay callable with the same behavior.

### Risks

| Risk | Mitigation |
|---|---|
| The step runner (KTD4) grows into a framework | Keep it to an ordered list of names and a switch in the command; no step classes, no DI. |
| A route silently loses a guard during the move | U1 pins every route's steps before any move; U3 changes only the order the Key Decisions accept. |
| `--binaries-from-build` with drift: drift must stay skipped there | Pinned in U1 and U2 scenarios. |

---

## Implementation Units

### U1. Pin today's deploy step order

- **Goal:** the deploy pre-import order per route exists as the pure sequence of KTD4, matches today's order exactly, and the command executes from it.
- **Requirements:** R10; KTD4, KTD5.
- **Dependencies:** none.
- **Files:** `src/Flowline/Commands/DeployCommand.cs`, `tests/Flowline.Tests/DeployCommandStepOrderTests.cs` (new).
- **Approach:**
  1. Write today's order per route and flag combination as the ordered step list.
  2. Make the command walk that list, each name dispatching to the code that runs today, with no behavior change.
  3. Add tests for the rules that have none: tag line only with a commit (`DeployCommand.cs:365`), version source per route.
- **Execution note:** characterization only. Output and exit codes must be byte-identical before and after this unit.
- **Patterns to follow:** the pure `internal static` decision helpers already in `DeployCommand.cs` (`ResolveRunMode`, `BuildDeployedTagHint`) and their test files.
- **Test scenarios:**
  - Packed route, no flags: git-clean, target check, version from `Solution.xml`, gate, first-import, drift, holding check, pack, CI handoff, in that order.
  - Packed route with `--binaries-from-build`: build after git-clean, drift absent.
  - `--path` in a project: no git-clean, no drift, no pack; name and managed checks present.
  - Standalone `--path`: identity note first, managed check absent.
  - Any route with `--dry-run`: CI handoff absent.
  - Tag line: role target plus commit yields the line; `--path` yields none; URL target yields none.
- **Verification:** new tests pass; full `tests/Flowline.Tests` unchanged otherwise; diff of `DeployCommand.cs` shows no reordering.

### U2. One zip step shared by pack and deploy

- **Goal:** git-clean, build, drift, mapping-file note and pack live in one step in `SolutionPackService` that returns zip path, version and commit (KTD1, KTD2); `pack` uses it with unchanged output.
- **Requirements:** R3, R5; KTD1, KTD2, KTD7.
- **Dependencies:** U1.
- **Files:** `src/Flowline/Services/SolutionPackService.cs`, `src/Flowline/Commands/PackCommand.cs`, `tests/Flowline.Tests/SolutionPackServiceTests.cs`, `tests/Flowline.Tests/PackCommandTests.cs`.
- **Approach:**
  1. Move the guard sequence from `PackCommand.ExecuteFlowlineAsync` into the step, taking the command name for message wording (KTD7) and the output folder.
  2. Move the mapping-file lookup with it; repoint `PackCommandTests` at its new home.
  3. `pack` keeps the solution checker, the CI handoff and its done line.
- **Patterns to follow:** existing `SolutionPackService` statics taking `IAnsiConsole` and `SubprocessCapture`.
- **Test scenarios:**
  - Step on a clean tree without `--binaries-from-build`: runs drift, returns the zip path, `Solution.xml` version and last commit of the inputs.
  - Step with `--binaries-from-build`: builds, skips drift, git-clean scope is the repo root.
  - Dirty tree: throws `DirtyWorkingDirectory` naming the calling command.
  - Mapping file beside the cdsproj: the note is printed; none without one.
- **Verification:** `pack` output and exit codes unchanged on a Release build; `PackCommandTests` and `SolutionPackServiceTests` pass.

### U3. Deploy works from a zip in hand

- **Goal:** `deploy` runs the zip step first when there is no `--path`, then the single flow of R6; the U1 sequence changes to the new order.
- **Requirements:** R2, R4, R6, R7, R8, R9; KTD2, KTD3, KTD6.
- **Dependencies:** U2.
- **Files:** `src/Flowline/Commands/DeployCommand.cs`, `tests/Flowline.Tests/DeployCommandStepOrderTests.cs`, `tests/Flowline.Tests/DeployCommandStandaloneTests.cs`, `tests/Flowline.Tests/DeployCommandTagHintTests.cs`, `tests/Flowline.Tests/DeployCommandProvenanceTests.cs`.
- **Approach:**
  1. Keep offline target resolution first, then resolve the input: zip step or `--path`, standalone resolution unchanged.
  2. Print the route line (KTD6); drop the standalone identity note from `deploy` only.
  3. Read the manifest on every route; feed its version to the gate (KTD3); remove the local `Solution.xml` read and the late pack.
  4. Key the tag line on the commit and the source-trust note and orphan source folder on packed-from-checkout (KTD2).
  5. Update U1's expected sequences to the new order; these are the only expected-order changes.
- **Patterns to follow:** existing `--path` route, which already reads the manifest and imports a given zip.
- **Test scenarios:**
  - From source: produce zip, route line, read manifest, target check, gate, first-import, holding check, CI handoff.
  - `--path` in a project: route line, read manifest, name and managed check, then the shared order.
  - Standalone: route line marks standalone, no separate identity note.
  - Gate version on the source route equals the zip manifest's version.
  - Tag line: printed after a source deploy to a role target; absent for `--path` and URL targets.
  - Source deploy whose commit lookup returns null: no tag line, today's "Couldn't name the checkout's commit" note, orphan source folder still set.
  - Invalid target with a dirty tree: the target error wins, nothing is packed.
  - `--dry-run` on each route: CI handoff absent, flow stops before import.
- **Verification:** the route-check count in `DeployCommand.cs` is down to input resolution plus R8 and R9 sites; Release-build `deploy test --dry-run` on each route shows the route line before the environment check.

### U4. Tone check of changed output

- **Goal:** the route line and any moved message pass `docs/tone-of-voice.md`.
- **Requirements:** R7; KTD6.
- **Dependencies:** U3.
- **Files:** `src/Flowline/Commands/DeployCommand.cs`, `src/Flowline/Services/SolutionPackService.cs`.
- **Approach:** run `/tone` if available, else review against the guide.
- **Test expectation:** none -- wording review; U3's tests pin the text that results.
- **Verification:** no open tone findings.

### U5. Docs and changelog

- **Goal:** every surface that describes deploy's order, routes or `pack`'s relation to it matches the new behavior.
- **Requirements:** R11.
- **Dependencies:** U3.
- **Files:**
  - `CHANGELOG.md` (Unreleased, Changed: drift and pack now run before the environment check, route line, mapping note on deploy)
  - `STRATEGY.md` (`:25`, `:42` and the deploy table row)
  - `README.md` (`:69-74`, `:156-157`)
  - `plugin/skills/flowline/SKILL.md` (`:71-76`, `:184-186`)
  - `src/Flowline/Program.cs` deploy and pack help (`:529`, `:534-541`) and the `--path` description in `DeployCommand.cs`
  - `docs/end-to-end-test-goal.md` (`:300-312`)
  - `docs/solutions/` DTAP-gate and type-guard docs (order claims)
  - Wiki `../Flowline.wiki/08-Deploy.md` (step list `:32-43`, `:24-28`, "before packing" at `:65-67`, Artifacts), `04-Command-Reference.md` (deploy, pack, standalone sections), `14-Philosophy.md:18` if wording conflicts
- **Approach:** read `../Flowline.wiki/AGENTS.md` before wiki edits; close with the literal search from `docs/solutions/conventions/cli-surface-change-doc-sweep.md`.
- **Test expectation:** none -- documentation.
- **Verification:** the sweep finds no text claiming the target check, DTAP gate or holding check runs before packing.

---

## Verification Contract

| Gate | Command or check | Applies to |
|---|---|---|
| Build | `dotnet build Flowline.slnx` | all units |
| Targeted tests | `dotnet test tests/Flowline.Tests` with `--filter` on Deploy, Pack, SolutionPackService while iterating | U1 to U3 |
| Full suite | `dotnet test Flowline.slnx` | before done |
| User-facing output | Release build (`-c Release`): `pack`, and `deploy test --dry-run` per route, per `AGENTS.md` | U2, U3 |
| Tone | `/tone` or manual review against `docs/tone-of-voice.md` | U4 |
| Doc sweep | literal search per `docs/solutions/conventions/cli-surface-change-doc-sweep.md` | U5 |

---

## Definition of Done

- U1 landed with no output change, before any reordering.
- R1 holds: no new or changed flags, specifiers or exit codes.
- All tests pass; the full suite runs green.
- Release-build dry-runs per route checked, or the user has been told which routes were not run and why.
- Docs, wiki and CHANGELOG updated per U5; final response lists validation run and anything not verified.
- No leftover code from abandoned approaches in the diff.
