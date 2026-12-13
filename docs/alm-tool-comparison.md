# Dataverse ALM tool comparison

Last checked: 2026-12-13. Developer-loop tools: [`dev-loop-tool-comparison.md`](dev-loop-tool-comparison.md).

Sources:

- ALM4Dataverse, Power Platform Pipelines and hand-crafted pipelines: transcribed from the
  ALM4Dataverse comparison sheet
  ([`docs/alm4dataverse-vs-power-platform-pipelines.drawio.png`](https://github.com/ALM4Dataverse/ALM4Dataverse/blob/main/docs/alm4dataverse-vs-power-platform-pipelines.drawio.png),
  repo commit `4419400`). These are their ratings and their wording, not ours.
- Flowline: this repo and the wiki.
- spkl: [scottdurow/SparkleXrm](https://github.com/scottdurow/SparkleXrm), last release `spkl-v1.0.440` (2021-01-30), last commit 2021-09-01.
- Daxif: [delegateas/Daxif](https://github.com/delegateas/Daxif), release 5.6.0 (2024-04-25), API in `src/Delegate.Daxif/API/`.

## Legend

| Rating | Meaning |
|---|---|
| **Standard** | Built in, configuration only |
| **Partial** | Built in, but covers part of the capability |
| **By extension** | You build it: script, YAML step, flow or hook |
| **Not present** | Not supported |
| **?** | Not verified yet |

Two rows invert the meaning: "Managed environments" and "In-product maker self-service".
For managed environments, **Not present** means "not required", which is the better answer.

spkl and Daxif are tools, not pipeline frameworks. Where they rate **By extension**, you
call their commands from your own script or pipeline. The same holds for Flowline.

## 1. ALM4Dataverse comparison sheet (transcribed)

| Capability | ALM4Dataverse | Power Platform Pipelines | Hand-crafted pipelines (AzDO / GitHub) |
|---|---|---|---|
| **Git-based source control**<br>Versioned source, history and review | **Standard**<br>Git-backed repo per application | **By extension**<br>Mirror artifacts; Git is not the source | **Standard**<br>Git is native to Azure DevOps & GitHub |
| **Single artifact deployment**<br>Promote one unchanged build | **Standard**<br>Numbered package promoted unchanged | **Standard**<br>Same exported artifact through stages | **By extension**<br>Build once, promote by pipeline |
| **Branching and merging**<br>Isolate features/developers when required | **Standard**<br>Branch-to-environment mapping in config | **Not present**<br>No branching model; see dev env per solution | **By extension**<br>Design your own branch policy |
| **Multiple solutions in dependency order**<br>Import in a declared, safe sequence | **Standard**<br>Declared order, staged imports | **By extension**<br>Orchestrate requests via flows/API | **By extension**<br>Sequence and dependency logic is yours |
| **Solution import vs update vs upgrade**<br>Automatic decision depending on target env state to ensure success and speed | **Standard**<br>Auto update vs staged upgrade | **Not present**<br>Upgrade only; no update mode | **By extension**<br>Pass import mode flags yourself |
| **Automatic solution versioning**<br>Increment without collisions | **Standard**<br>Auto-increment with collision guard | **Standard**<br>Manual version; no auto-increment | **By extension**<br>Implement version rules in scripts |
| **Configuration data export & deployment**<br>Versioned records, not just schema | **Standard**<br>Declarative tables + FetchXML / hooks | **By extension**<br>Power Automate data steps | **By extension**<br>Build export/import data steps |
| **Connection references & environment variables**<br>Apply target values during import | **Standard**<br>Applied from target settings at import | **Standard**<br>Configured and pre-validated per stage | **By extension**<br>Maintain deployment settings files |
| **Process ownership & activation**<br>Set owner and state after import | **Standard**<br>Post-import ownership and activation | **By extension**<br>Post-deploy flow sets owner/state | **By extension**<br>Add set-owner / activate steps |
| **Solution Checker / static analysis**<br>Gate on quality before promotion | **Standard**<br>Optional PAC check; configurable | **Standard**<br>Managed-env enforcement on import | **By extension**<br>Add checker task or action |
| **Validation deployment before promotion**<br>Prove the package in a sandbox first | **Standard**<br>Disposable validation env; optional baseline | **By extension**<br>Add a validation stage before promotion | **By extension**<br>Build a separate validation stage |
| **Deployment approvals**<br>Require sign-off before each stage | **Standard**<br>AzDO approvals or GitHub environments | **By extension**<br>Gated extension + Power Automate flow | **Standard**<br>Native environment protection rules |
| **Custom hooks & extension logic**<br>Run your own code during ALM | **By extension**<br>PowerShell hooks at fixed points | **By extension**<br>Gated steps + Dataverse events | **By extension**<br>Your own YAML tasks |
| **Build pro-code components from source (solution mappings)**<br>Plug-ins, web resources and Code Apps | **Standard**<br>Solution mappings build and pack components | **By extension**<br>Build in CI, ship as a component | **By extension**<br>Add build and pack steps |
| **In-product maker self-service**<br>Makers deploy without touching AzDO/GitHub | **Not present**<br>Makers work through AzDO/GitHub and CI | **Standard**<br>Deploy from the maker portal | **Not present**<br>No in-product maker experience |
| **Easy visual setup**<br>Guided setup without writing YAML | **Standard**<br>Guided browser setup | **Standard**<br>Admin apps; no YAML | **Not present**<br>No guided setup; YAML by hand |
| **Environment settings your product depends on**<br>Org and Power Platform settings | **Standard**<br>Post-deploy org & platform settings | **By extension**<br>Post-deploy flow applies settings | **By extension**<br>Add settings steps to YAML |
| **Delegated deployments using a service principal without secrets**<br>No stored client secret | **Standard**<br>OIDC / workload identity federation | **Standard**<br>Service principal without a secret | **By extension**<br>Configure OIDC in AzDO or GitHub |
| **Managed environments**<br>Requires PP managed environments (premium licences required for all users) | **Not present**<br>No managed-environment requirement | **Standard**<br>Required for all target environments | **Not present**<br>You manage environments yourself |
| **Out-of-the-box deployment analytics**<br>Run history and reporting | **By extension** (roadmap)<br>Build reports from CI logs/artifacts | **Standard**<br>Run history + Power BI reports | **By extension**<br>Build your own dashboards |
| **Post-deployment sharing & security-role assignment**<br>Grant access during deployment | **By extension** (roadmap)<br>Assign via hooks after deployment | **Standard**<br>Native sharing in delegated deployments | **By extension**<br>Add sharing steps to YAML |

## 2. Same capabilities: Flowline, spkl, Daxif

| Capability | Flowline CLI | spkl | Daxif |
|---|---|---|---|
| **Git-based source control** | **Standard**<br>`clone`/`pull` unpack to `Solution/src` | **Standard**<br>`unpack` via SolutionPackager | **Standard**<br>`Solution.Export` + `Extract` |
| **Single artifact deployment** | **Standard**<br>`pack` once, `deploy <env> --path <zip>` | **Standard**<br>`pack` then `import` | **Standard**<br>`Solution.Pack` then `Import` |
| **Branching and merging** | **By extension**<br>`provision dev` branches an environment from PROD; no git-branch to environment mapping | **Not present** | **Not present** |
| **Multiple solutions in dependency order** | **Partial**<br>Several solutions per repo, one per folder hierarchy (own `.flowline`); deploy order is yours, wiki recipe scripts it | **By extension**<br>`spkl.json` lists several solutions; no dependency ordering (?) | **By extension**<br>Order the calls in your F# script |
| **Solution import vs update vs upgrade** | **Standard**<br>Upgrade when managed and already installed, else import; blocks on a leftover holding solution | **Not present**<br>Plain import | **Not present**<br>`Import` has no upgrade option |
| **Automatic solution versioning** | **Standard**<br>`pull --bump patch\|minor\|major`; no cross-branch collision guard | **Standard**<br>`increment_on_import` bumps minor | **By extension**<br>Call `Solution.UpdateVersionNumber` |
| **Configuration data export & deployment** | **Not present** | **Not present** | **Standard**<br>`Data.Export` / `Data.Import` with GUID remapping |
| **Connection references & environment variables** | **Partial**<br>`settings apply` after `deploy`, not during import; values can come from CI secrets as `${NAME}` | **Not present** | **?** |
| **Process ownership & activation** | **Standard**<br>`settings apply` after `deploy`: `ProcessOwner` reassigns cloud flows and classic workflows, the settings file sets activation | **Not present** | **Standard**<br>ExtendedSolution restores state; `reassignWorkflows`; `activatePluginSteps` |
| **Solution Checker / static analysis** | **Standard**<br>Gate in `pack` and `deploy` | **Not present** | **Not present** |
| **Validation deployment before promotion** | **Standard**<br>`provision test` copies PROD, then `deploy test` (wiki recipe); DTAP gate, missing-component gate, `deploy --dry-run`, `drift` | **Not present** | **Not present** |
| **Deployment approvals** | **By extension**<br>CI environment protection | **By extension** | **By extension** |
| **Custom hooks & extension logic** | **By extension**<br>Script steps around the CLI | **By extension** | **Standard**<br>Everything is an F# script, custom logic sits inline |
| **Build pro-code components from source** | **Partial**<br>Plugins (`.dll`, `.nupkg`) and web resources; no PCF or Code Apps | **Partial**<br>Plugins, workflow activities, web resources; `map` into the package, build is yours | **Partial**<br>`Plugin.Sync`, `Workflow.Sync`, `WebResource.Sync`; build is yours |
| **In-product maker self-service** | **Not present**<br>Runs without AzDO/GitHub, but from a terminal, not the maker portal | **Not present** | **Not present** |
| **Easy visual setup** | **Not present**<br>Interactive CLI prompts, no GUI; local loop needs no YAML | **Not present** | **Not present** |
| **Environment settings your product depends on** | **Not present** | **Not present** | **Not present** |
| **Delegated deployments without secrets** | **By extension**<br>Uses the PAC auth profile; PAC supports managed identity, GitHub and Azure DevOps federation | **Not present**<br>User credentials or interactive | **Not present**<br>Client secret at best |
| **Managed environments** | **Not present**<br>Not required | **Not present**<br>Not required | **Not present**<br>Not required |
| **Out-of-the-box deployment analytics** | **Not present** | **Not present** | **Not present** |
| **Post-deployment sharing & security-role assignment** | **Not present** | **Not present** | **Not present** |

## 3. Extra capabilities (Flowline strengths)

Rows the ALM4Dataverse sheet leaves out. Ratings for ALM4Dataverse, Power Platform Pipelines and
hand-crafted pipelines are ours, not theirs.

| Capability | Flowline CLI | ALM4Dataverse | Power Platform Pipelines | Hand-crafted pipelines | spkl | Daxif |
|---|---|---|---|---|---|---|
| **Plugin step registration from code**<br>Steps, images, filters declared in the assembly | **Standard**<br>`[Step]`, `[Filter]`, `[PreImage]`, `[PostImage]` | **Not present**<br>Packs the dll; steps live in solution XML | **Not present** | **By extension** | **Standard**<br>`[CrmPluginRegistration]` | **Standard**<br>Fluent API in plugin constructor |
| **Custom API registration from code** | **Standard**<br>`[CustomApi]`, `[Input]`, `[Output]` | **Not present** | **Not present** | **By extension** | **Partial**<br>Links a type to an existing Custom API | **Standard**<br>Needs Daxif's `CustomAPI` base class |
| **Form events and web resource dependencies from source**<br>No Maker Portal visit | **Standard**<br>`// flowline:onload`, `onsave`, `onchange`, `depends` | **Not present** | **Not present** | **Not present** | **Not present** | **Not present** |
| **Orphan cleanup in unmanaged**<br>Remove steps, web resources and code components deleted from source | **Standard**<br>On `push` and `deploy`; `--no-delete` opts out | **Not present**<br>Relies on managed upgrade | **Not present**<br>Relies on managed upgrade | **By extension** | **Standard**<br>Plugins; web resources opt-in | **Standard**<br>Sync and ExtendedSolution |
| **Dry run**<br>Show the plan before touching Dataverse | **Standard**<br>`--dry-run` on push, deploy, settings | **Not present** | **Not present** | **By extension** | **Not present** | **Partial**<br>`Plugin.Sync dryRun` only |
| **Drift detection**<br>Live environment vs committed source | **Standard**<br>`drift <env>` | **Not present** | **Not present** | **By extension** | **Not present** | **Not present** |
| **Component diff between git refs**<br>What changed in a release, offline | **Standard**<br>`diff [from] [to]` | **Not present** | **Not present** | **By extension** | **Not present** | **Not present** |
| **Pre-deploy environment backup** | **Standard**<br>Skip with `--no-backup` | **Not present** | **?** | **By extension** | **Not present** | **Not present** |
| **Environment provisioning**<br>Create DEV/TEST/UAT from PROD | **Standard**<br>`provision` (`pac admin copy`) | **Not present**<br>"Doesn't create environments" | **Not present** | **By extension** | **Not present** | **Not present** |
| **Local inner dev loop**<br>Push and pull from a terminal, no CI round trip | **Standard**<br>`push` / `pull` | **Not present**<br>Every operation is a pipeline run | **Not present** | **Not present** | **Standard** | **Standard** |
| **Deploy without a CI platform**<br>Import into TEST/PROD with no AzDO or GitHub | **Standard**<br>`deploy` from any terminal | **Not present**<br>Every operation is a pipeline run | **Standard**<br>Maker portal | **Not present** | **Standard**<br>`import` | **Standard**<br>`Solution.Import` script |
| **Early-bound type generation** | **Standard**<br>`generate`, four generators | **Not present** | **Not present** | **By extension** | **Standard**<br>`earlybound` | **Partial**<br>Wraps XrmContext and XrmDefinitelyTyped; you supply the exe |
| **Greenfield solution and publisher creation** | **Standard**<br>`init` | **Not present** | **Not present** | **By extension** | **Not present** | **?** |
| **AI agent context**<br>Schema and workflow knowledge for coding agents | **Standard**<br>`DATAVERSE_CONTEXT.md`, `AGENTS.md`, Claude Code / Codex plugin | **Partial**<br>`AGENTS.md` in the app repo | **Not present** | **Not present** | **Not present** | **Not present** |
| **Actively maintained** | **Yes** | **Yes** | **Yes** | n/a | **No**<br>Last release 2021 | **Low**<br>Last release Apr 2024 |
