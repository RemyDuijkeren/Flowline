---
name: flowline-migration
description: Migrates a Dataverse project off spkl, Daxif, PACX, or ALM Accelerator onto Flowline. Use when a repo shows a spkl.json, a Daxif _Config.fsx or *.daxif, a .pacxproj, or an ALM Accelerator-style Azure DevOps pipeline with Power Platform Build Tools tasks, and no .flowline exists yet.
---

# Flowline migration — spkl / Daxif / PACX / ALM Accelerator

<!-- Paired with Flowline.wiki/15-Migration-from-spkl.md through 17-Migration-from-ALM-Accelerator.md, and the PACX paragraph in Flowline.wiki/Home.md (KTD7) — an edit to either side should prompt a check of the other. -->

## Detect

Recognize these signatures unprompted, the same way the `flowline` skill detects `.flowline`:

| Tool | Signature |
|---|---|
| spkl | `spkl.json` at the project root |
| Daxif | `_Config.fsx`, `*.daxif`, other `.fsx` scripts referencing `Daxif`/`DG.Daxif`, or a Daxif NuGet package reference in a `.csproj` |
| PACX | `.pacxproj` at the project root |
| ALM Accelerator | An Azure DevOps pipeline (`azure-pipelines.yml` or `.ado/`) referencing Power Platform Build Tools tasks (`PowerPlatformExportSolution`, `PowerPlatformImportSolution`, etc.), with no code-first plugin/web-resource tooling alongside it. This signature is softer than the other three — confirm with the user before assuming it's ALM Accelerator rather than a hand-rolled pipeline. |

**Dual-signature tie-break:** if `.flowline` is already present *and* one of these signatures is also present (e.g., a leftover `spkl.json` from a completed migration), stay silent — the repo is already migrated, don't re-offer.

On a match, proactively offer: *"This looks like a `<tool>` project — want me to migrate it to Flowline?"*

## Guide

Every guide follows the same two phases. **Phase 1 (registration)** converts the old tool's plugin registrations to Flowline attributes, then pushes to DEV in standalone mode from the existing folders: `flowline push plugins --path <dll|nupkg> --solution-name <Solution> --env <dev-url>` and `flowline push webresources --path <folder> ...`, from a folder with no `.flowline`, always with `--dry-run` first. The old tool keeps doing export and import. **Phase 2 (project)** runs `flowline clone` (the solution already exists in Dataverse, the normal migration case; `init` only if it doesn't), moves code into `Plugins/` and `WebResources/dist/`, and replaces export and import with `pull`, `pack` and `deploy`, plus a settings file for connection references, environment variables, flow state and `ProcessOwner`.

Convert the registrations **before** the first `push plugins`: push deletes the steps of any class in the assembly that has no `[Step]`, including the ones the old tool registered. A converted class keeps its steps, because Flowline matches them on message, table, stage and mode. Renaming a class creates a new plugin type, so its steps are recreated; `[Handles]` keeps the class name and the steps.

Web resources keep their names when the top folder starts with a publisher prefix (`new_/`, `dg_MySolution/`): Flowline uses that path as the unique name. Anything else gets `{prefix}_{SolutionName}/` in front. Push deletes web resources in the solution that aren't in the folder, so read the dry run.

### From spkl (`Flowline.wiki/15-Migration-from-spkl.md`)

- Replace `[CrmPluginRegistration(...)]` with `[Step]`/`[Filter]`/`[PreImage]`/`[PostImage]`. Stage and message come from the **class name** (e.g. `AccountPreUpdatePlugin`), not attribute arguments; use `[Handles]` if the class can't be renamed.
- `[CrmPluginRegistration("dev1_MyApi")]` (links an existing Custom API) becomes `[CustomApi]` (Flowline creates and manages the record). Pin `UniqueName` if the live name doesn't match Flowline's class-name convention.
- Web resources: drop `spkl.json`'s explicit file mapping — lay the files out as their unique names and Flowline derives each name from its path.
- `spkl earlybound` → `flowline generate`; `spkl unpack` → `flowline clone`/`pull`; `spkl pack` → `flowline pack`; `spkl import` → `flowline deploy`.
- No equivalent for `spkl instrument` (reverse-engineering existing registrations) or `SecureConfiguration`. A step with a secure configuration is never deleted by push.

### From Daxif (`Flowline.wiki/16-Migration-from-Daxif.md`)

- Replace the fluent `RegisterPluginStep<T>(...)` calls in the `Plugin` base class constructor with `[Step]`/`[Filter]`/`[PreImage]`/`[PostImage]` attributes on a plain `IPlugin` class — Flowline detects any `IPlugin` implementor, including through a custom base class.
- `CustomAPI` base class → `[CustomApi]` + `[Input]`/`[Output]`.
- Web resource naming (`{prefix}_{SolutionName}/{path}`) is the same, and Daxif's `dg_MySolution/` folder starts with a publisher prefix, so push it as-is and the names carry over.
- `.fsx` scripts (`PluginSyncDev.fsx`, `SolutionExportDev.fsx`, `SolutionPack.fsx`, etc.) map to `flowline push`/`pull`/`pack`/`deploy`/`generate` calls — see the wiki guide's script-mapping table.
- Extended Solution: pre-import orphan cleanup is built into `deploy`; post-import workflow state and owner reassignment become a settings file's state sections and `ProcessOwner`.
- No equivalent for Daxif's data migration module or TypeScript generation via XrmDefinitelyTyped.

### From ALM Accelerator (`Flowline.wiki/17-Migration-from-ALM-Accelerator.md`)

- The way of working can stay: makers in DEV, pull requests if the team reviews, pipeline stages behind approvals. Flowline commands are what the pipeline steps call, and they run the same locally. Pipeline replacements: export → `pull` + commit/PR; build → `flowline pack` (versioned zip, surfaced as the pipeline artifact); release → `deploy <role> --path <zip> --settings-file <file>` per stage.
- ALM Accelerator terms: personal dev environment → `flowline provision dev`; validation environment → `provision test --force overwrite` (copy of Prod); PR description → `CHANGES.md` from `pull`; `UseSolutionVersionFromDataverse` → always on (pull bumps DEV); `DisableSolutionChecker` → `--skip-solution-check`; activate flows and component ownership → settings file state sections and `ProcessOwner`. No equivalent: configuration data, app/custom connector sharing, Entra group teams, webhooks, Power Pages settings, delete-solution pipeline.
- ALM Accelerator didn't define its own plugin registration attributes — it deployed whatever assembly existed. If the project uses spkl or Daxif attributes underneath, run that tool's guide for Phase 1. With no code components, skip to Phase 2.
- ALM Accelerator deploys managed downstream, and `clone` refuses a managed-only environment: clone DEV with `--managed`, then add `TestUrl`/`UatUrl`/`ProdUrl` to `.flowline` by hand.
- `flowline clone` adopts the project once; `flowline pull` replaces the export-and-commit stage; `flowline deploy <role>` replaces the pack and import stages (`flowline pack` + `deploy --path` to build once).
- Per-environment deployment settings (connection references, env vars) become `Solution/deploymentSettings.<role>.json`, applied in the same run with `deploy --settings-file`.
- A CI deploy job needs PAC auth profiles for the target and its DTAP predecessor (DEV for Test), plus `-a`; the first deploy to an environment needs `--force first-import`; `pack` needs a PAC profile too, for the solution checker. The wiki guide has an Azure Pipelines sample.

### From PACX (no wiki guide; see the PACX paragraph in `Flowline.wiki/Home.md`)

- PACX covers much more than Flowline (tables, views, relationships, data) — this migration only replaces the **overlap**: plugin push, web resource push, auth, project setup. Keep PACX for everything else.
- `pacx plugin step register` (manual, per step) is replaced entirely by Flowline reading `[Step]`/`[Filter]`/`[PreImage]`/`[PostImage]` attributes from the compiled assembly in one pass.
- Web resources: if an existing file path already starts with `{publisherprefix}_/`, Flowline skips its auto-prefix and reproduces PACX's naming exactly — mirror the PACX folder structure inside `dist/` to keep existing Dataverse names unchanged.
- `.wr.pacx` external references: Flowline doesn't push a web resource another solution owns. Declare it with `// flowline:depends` and keep the file out of `dist/`.
- `.pacxproj` → `.flowline`, created by `flowline clone`/`init`.

## Verify

After the user completes the steps above, confirm the migration actually works — don't just trust that the steps were followed:

1. Run `flowline push --dry-run` (same command regardless of migration depth).
2. Run the phase-appropriate second check:
   - **Project-mode migration** (Phase 2 done, `.flowline` adopted): `flowline pull`.
   - **Standalone-only migration** (deliberately stopped at Phase 1, no `.flowline`): `pac solution sync` directly — `flowline pull` requires a project and would report `ConfigInvalid` here, which is a mismatch, not a migration failure.
3. If either check exits `12` (`DirtyWorkingDirectory`) right after scaffolding — none of the wiki guides include a commit step between scaffolding and the first push — treat it as "commit the scaffolded `Solution/src/` first," not migration failure.
4. Report success or failure honestly, naming which check failed if only one did. Don't report the migration as done just because the guide's steps were followed — only step 2's result decides that. Re-running this verify step after fixing a failure is safe; it doesn't compound the earlier problem.
