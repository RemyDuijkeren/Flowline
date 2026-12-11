---
name: Flowline
last_updated: 2026-09-05
---

# Flowline Strategy

## Target problem

Unmanaged Dataverse solutions have no credible ALM tooling, which pushes teams
toward managed solutions they don't need — adding complexity small teams can't
absorb. Teams that resist the pressure are left with ad-hoc processes: no source
control discipline, no repeatable delivery, and no guardrails when environments
drift.

## Our approach

Flowline bets on PROD as the canonical baseline and Git as the delivery source —
dev and test environments are short-lived workspaces provisioned from PROD, not
permanent masters. This is the opposite of the ISV golden-env model, and is
designed specifically for teams extending their own Dataverse environment.

**Environment-centric, not source-centric.** DEV is the working canvas — makers and developers
contribute directly in the environment, `pull` captures that state into source
control, and `deploy` packs from `src/`, shipping exactly what was confirmed in
DEV. This is deliberately not the ISV pack-flow where source builds produce the
shippable artifact. For ISV-style reproducible builds (no shared DEV env,
source-as-truth, AppSource distribution), use ALM Accelerator or Power Platform
Build Tools. Flowline makes no attempt to serve that model.

**Progressive adoption.** `push` and `generate` work standalone — no `.flowline`
config required. A consultant can start with `flowline push` on an existing client
project without committing to the full workflow; adopt `clone`, `pull`, and
`deploy` when ready. Low adoption friction is a deliberate design choice.

**Compose PAC, don't mirror it.** Flowline is the Git delivery loop on top of PAC
CLI, PACX and the dotnet SDK, not a second copy of them. A command or flag earns a
place when it does at least one of these: ties primitives into the clone → push →
pull → deploy loop, guards against a loss the underlying tool would allow, or keeps
state in the repo that the tool has nowhere to keep. A one-to-one pass-through of a
single `pac`, `pacx` or `dotnet` verb fails the test, and the help names that verb
instead. That is why there is no `publish`, and why `deprovision` and
`restore` stay open: each would add a guard PAC lacks (CLI surface review G1, G2,
G4, G5, `docs/reviews/2026-09-08-cli-command-surface-design-review.md`).

Every command, against the tool it overlaps:

| Command | Overlaps | Passes because |
|---|---|---|
| `clone`, `pull`, `deploy`, `drift`, `diff` | `pac solution clone`, `sync`, `export`, `import` | Git state, version bump, change report, pre-deploy backup, DTAP and drift gates, orphan cleanup |
| `pack` | `pac solution pack` | Packs the commit, not the folder on disk; clean-tree, drift and solution checker gates; versioned zip name. `deploy` runs the same step before it imports |
| `push` | `pac plugin push`, `pacx plugin push`, `pacx webresources push` | Plugin steps registered from attributes, orphans removed, web resource dependencies linked |
| `provision` | `pac admin copy` | Refuses to copy over a target whose unmanaged solutions would be lost |
| `settings` | `pac solution create-settings`, `pacx workflow activate`, `pacx plugin step enable` | One git-tracked file per environment covering values and component state; `toggle` and `set` offer to record each change in that file |
| `generate` | `pac modelbuilder build` | Types scoped to the solution's tables, choices saved in `.flowline`, hand-written files in `Plugins/Models/` kept on regenerate |
| `init` | `pac solution init` (local only), `pacx solution create` | Solution, and a publisher when none matches, created in DEV in one run, then the repo scaffolded around them |
| `scaffold` | `pac plugin init`, `pacx webresources init` | Project named after the solution file and added to it |
| `status` | none | Configured environments, PAC auth and git state in one report |
| `sln add` | `dotnet sln add` | `dotnet sln add` refuses a `.cdsproj` and exits 0 ([dotnet/sdk#47638](https://github.com/dotnet/sdk/issues/47638)). Delete it once that is fixed. |

## Who it's for

**Primary:** Solo or small-team technical consultant — they're hiring Flowline to
bring source control and a repeatable delivery workflow to a client's Dataverse
environment that would otherwise be managed ad-hoc.

**Secondary:** In-house IT developer doing occasional Dataverse customization —
not full-time on Dataverse, wanting structure without enterprise ceremony.

## Key metrics

- **Personal use** — Remy actively uses it on client work; first signal that it's
  good enough to eat your own cooking
- **NuGet downloads** — lagging adoption signal; measured on NuGet.org
- **GitHub stars** — awareness signal in the Dataverse community
- **Community posts** — someone writing about unmanaged ALM using Flowline;
  evidence the message is landing
- **Real deployment questions** — issues or discussions showing someone ran a
  full clone→pull→deploy workflow

## Tracks

### Core delivery workflow

Provision, clone, pull, push, and deploy — the complete unmanaged pipeline from
source control to Dataverse.

_Why it serves the approach:_ Without a complete working pipeline, the
PROD-as-truth model has no legs.

### Code asset push

Attribute-driven plugin registration, direct web resource push, and early-bound
type generation — the technical-consultant inner loop.

_Why it serves the approach:_ Technical consultants need a fast path to push code
assets without a full solution import; this makes Flowline practical for daily
work. Type generation removes the last reason to keep spkl installed alongside
Flowline.

**v1.0 addition, shipped:** NuGet package (`pluginpackage`/Dependent Assemblies) support in
`push` (`PluginPackageMode`: `Auto`/`Nupkg`/`Dll`), alongside raw `.dll` upload — removes the
ILMerge/ILRepack step for plugins with external NuGet dependencies. See
`docs/plans/2026-07-14-001-feat-pluginpackage-nuget-support-plan.md`.

### Drift detection + component cleanup

Surface drift between environments, detect deleted components, and eventually
auto-delete on deploy. `flowline diff` covers the other comparison axis: what
changed between two points in git history, with no environment involved.

_Why it serves the approach:_ Auto-delete is the primary argument for managed
solutions; closing this gap removes the last credible reason to choose managed
over unmanaged. `diff` makes the unmanaged, Git-tracked source readable as
components rather than XML, so a review or a release note doesn't need a live
environment to answer what changed.

### Environment configuration

Capture an environment's per-environment state (environment variable values,
connection references, flow and workflow activation, plugin step enablement) into
a git-tracked file, apply that file to any environment, and change one component
without the maker portal.

_Why it serves the approach:_ A solution import carries structure, not state, so
the gap it leaves is filled by hand on every environment. Closing it removes
another reason to reach for managed-solution tooling, and makes a provisioned DEV
or a fresh TEST usable without reconstructing configuration from memory.

**Post-v1.** Plan:
`docs/plans/2026-09-05-1332-feat-environment-configure-command-plan.md`. It ships
on its own, ahead of secret resolution, so settings files hold literal values and
are as sensitive as the environment they came from until that work lands.

## Milestones

- **2026-06-04** — Package/ subfolder refactor: PAC-managed files in `Package/Package.cdsproj` ✓
- **2026-06-07** — AI agent improvements: typed exit codes (ExitCode enum), AGENTS.md scaffolding in `flowline clone`, expanded command help text ✓
- **2026-06-10** — Deploy command complete ✓
- **2026-06-15** — Orphan cleanup on deploy (`--no-delete`): auto-delete + report-only classification, cross-solution safety check ✓
- **2026-06-21** — WebResource dependencies push support (`// flowline:depends`, RESX auto-link) ✓
- **2026-06-21** — v0.7.0 released to NuGet ✓
- **2026-06-24** — Migration guide and command reference on GitHub Wiki; README trimmed to overview + quick start ✓
- **2026-06-27** — CHANGELOG with full version history (0.1.0–0.7.0) ✓
- **2026-06-23** — `generate` safe deletion: user-owned files preserved via `IsGeneratorOwned` check during temp-swap ✓
- **2026-06-23** — `provision` region guard: error on config-stored target URL in different region than prod ✓
- **2026-06-24** — `componenttype` constants confirmed via Dataverse `PicklistAttributeMetadata`; low-numbered types are stable platform constants ✓
- **2026-07-04** — CLI observability Wave 1 (invocation logging, stderr capture, ILogger file sink) + Wave 2 (invocation context, W3C `Activity.TraceId` correlation) ✓
- **2026-07-03** — `deploy` pre-backup: `BackupService` wired as pre-import safety net ✓
- **2026-07-04** — `deploy` core flow (pack, import, DTAP gate, type guard, drift check) tested against real org — basic path works ✓
- **2026-07-04** — Orphan cleanup (AE1–AE8) real-org testing — open, unit tests only so far
- **2026-07-04** — WebResource-dependencies (`// flowline:depends`, RESX auto-link) integration tested against a real push ✓
- **2026-07-14** — `push` NuGet package (`pluginpackage`/Dependent Assemblies) support: auto-detects `.nupkg` build output, per-assembly reflection and step registration for multi-DLL packages, orphan-cleanup redirect to the parent package ✓
- **2026-08-01** — v1.0 release (moved from 2026-07-01, then 2026-07-20). Scope now includes the solution-file wiring, multi-plugin discovery, and project-layout/naming plans, which together set the scaffolded layout v1.0 commits to.
- **2026-08-03**: `flowline init` for greenfield projects (create publisher + solution in DEV, scaffold the repo) shipped in 0.15.0 ✓

## Deferred

- Restore state of workflows on deploy (`--no-restore` flag; requirements: `docs/brainstorms/2026-06-12-deploy-state-restoration-requirements.md`) — post-v1, and now contradicts `settings apply`, which treats the settings file as the truth and defaults every state component to on. Its counter-argument is that it needs no settings file at all. Decide whether it survives before building it.
- CLI observability Wave 4 (opt-in telemetry) — should-have, separate product decision
- Secret resolution for `settings` files: reference indirection, a resolution chain, and plugin secure configuration (plan: `docs/plans/2026-09-05-1406-feat-configure-secret-resolution-plan.md`) — after `settings` ships. It also owns masking a secret on the read path, which `settings envvar` deliberately does not do yet
- Export flags on `clone` and `pull`, and auto-applying configuration after a deploy — after `settings` ships
- `flowline diff` extensions (plan: `docs/plans/2026-09-06-1229-feat-diff-command-plan.md`, "Future Extensions") — speculative, captured while the design was fresh rather than driven by a need that was hit. All stay inside `diff`'s git-only boundary; whether `diff` later becomes the container for every comparison Flowline makes is held open. Ranked:
  - **Depth, agreed to do first.** Sub-change detail for the component types that render as a bare status line today — security roles (privileges), cloud flows and workflows, plugin steps, app modules and sitemap, environment variables. Roles are the sharpest gap: security-relevant and invisible. Improves what exists rather than adding surface, and lands in `pull`, `diff`, and `CHANGES.md` at once.
  - **Reach.** Branch merge conflicts reported in Dataverse terms against a merge base; per-component commit history; rendering settings-file changes once `settings` ships.
  - **Distribution.** A deploy preview from the last deployed tag; a CI job posting the component summary on a solution pull request.
  - Cut: release-notes-shaped output distinct from the change tree.

## Marketing

**One-liner:** Flowline is a CLI tool for delivering Dataverse solutions with
unmanaged packages, Git as the source of truth, and a straightforward DEV to TEST
to PROD workflow.

**Documentation:** GitHub Wiki live at https://github.com/RemyDuijkeren/Flowline/wiki — command reference, migration guide, and getting-started.
README covers overview, install, and quick start only — links out to the Wiki.
