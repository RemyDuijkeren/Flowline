# Flowline
![Flowline CLI](https://raw.githubusercontent.com/RemyDuijkeren/Flowline/master/docs/Flowline-icon-128.png)

**Flowline** is a Dataverse ALM CLI for Dynamics 365 and Power Apps. PAC CLI gives you the primitives, Flowline gives you the workflow.

[About](#about) · [📖 Documentation](https://github.com/RemyDuijkeren/Flowline/wiki) · [Changelog](https://github.com/RemyDuijkeren/Flowline/blob/master/CHANGELOG.md)

[![Docs](https://img.shields.io/badge/docs-wiki-blue?logo=readthedocs&logoColor=white)](https://github.com/RemyDuijkeren/Flowline/wiki)
[![CI](https://img.shields.io/github/actions/workflow/status/RemyDuijkeren/Flowline/ci.yml?branch=master&label=CI&logo=githubactions&logoColor=white)](https://github.com/RemyDuijkeren/Flowline/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Flowline.svg)](https://www.nuget.org/packages/Flowline)
[![NuGet downloads](https://img.shields.io/nuget/dt/Flowline.svg)](https://www.nuget.org/packages/Flowline)
[![Donate](https://img.shields.io/badge/-buy_me_a_coffee-gray?logo=buy-me-a-coffee)](https://buymeacoffee.com/remyduijkeren)
[![ALM: Flowline](https://img.shields.io/badge/ALM-Flowline-4729B2?logo=data:image/svg%2bxml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9Ii0zLjA0IC0yIDI4IDI4Ij48ZyBmaWxsPSJub25lIiBzdHJva2U9IiNmZmYiIHN0cm9rZS13aWR0aD0iMy42MiIgc3Ryb2tlLWxpbmVjYXA9InJvdW5kIj48cGF0aCBkPSJNMi42NiAyMi4xNVY1QTMuMjEgMy4yMSAwIDAgMSA1Ljg3IDEuNzlIMTcuNDYiLz48cGF0aCBkPSJNMi42NiAxNC4yNUEzLjQgMy40IDAgMCAxIDYuMDYgMTAuODVIMTciLz48L2c+PHBhdGggZmlsbD0iI2ZmZiIgZD0iTTE2Ljk0IDcuMjUgMjEuOTIgMTAuODUgMTYuOTQgMTQuNDVaIi8+PC9zdmc+Cg==)](https://github.com/RemyDuijkeren/Flowline)

---

## About

A professional Git-based workflow for plugin developers and solution architects, without the overhead of Power Platform Pipelines or managed solutions. `clone → push → pull → deploy`, from the inner dev loop to production, in one tool.

Where PAC CLI already handles it, Flowline wraps — it doesn't re-implement. Where PAC has no answer, Flowline fills the gap.

> Pipelines are buried steel — permits, compressors, years to commission. A flowline goes where the pipeline can't.

Familiar with [spkl](https://github.com/scottdurow/SparkleXrm/wiki/spkl)? Flowline is an actively maintained successor inspired by spkl, whose last meaningful updates date back to 2021.

What sets Flowline apart:

- **Attribute-driven plugin registration** — decorate your `IPlugin` classes with `[Step]`, `[Filter]`, `[PreImage]`, `[PostImage]`, and `[CustomApi]`; Flowline reads the assembly and handles every Dataverse registration. No Plugin Registration Tool needed. Works with a classic `.dll` or a NuGet `.nupkg` package (Dependent Assemblies).
- **Form events and web resource dependencies auto-wired from source** —
  `// flowline:onload`, `// flowline:onsave`, or `// flowline:onchange` binds a function straight to a form's event, closing the last manual step in the JS dev loop; `// flowline:depends` links JS-to-JS and RESX dependencies the same way. Both are registered and kept in sync on every `push`. No Maker Portal visits, no manual Configure Event dialogs, or dependency trees.
- **Orphan cleanup built in** — steps, step images, and web resources missing from source are deleted from Dataverse on every `push`. `deploy` cleans up removed code components in unmanaged solutions too, the cleanup you'd otherwise only get from managed ([details](https://github.com/RemyDuijkeren/Flowline/wiki/08-Deploy#orphan-cleanup)). No stale registrations, no ghost records. Use `--no-delete` to opt out.
- **The pipeline steps are built in.** `pull` bumps the version, writes `CHANGES.md` and refreshes the settings template. `pack` refuses uncommitted work, checks the binaries against your build and runs the solution checker. `deploy` checks the environment type, promotion order and missing components, backs up the target, cleans up orphans, applies the settings file you pass and checks that plugin packages registered. Nothing to script or configure, and it runs the same on your machine as in CI. Details per command: [pull](https://github.com/RemyDuijkeren/Flowline/wiki/07-Pull#what-pull-does), [pack](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#pack), [deploy](https://github.com/RemyDuijkeren/Flowline/wiki/08-Deploy#what-deploy-does).
- **Dry-run before you touch anything** — `--dry-run` shows exactly what would change before a single Dataverse record is touched. Run it as a CI safety gate or any time you want confidence. No other Dataverse ALM tool offers this.
- **AI-native by design** — `pull` writes `DATAVERSE_CONTEXT.md` with your full schema (entities, attributes, option sets, forms, views, plugin steps); Copilot and Codex load it automatically via the also scaffolded `AGENTS.md`/`CLAUDE.md` file by Flowline. Install Flowline as a [Claude Code / Codex plugin](https://github.com/RemyDuijkeren/Flowline/wiki/12-AI-Agents) (`/plugin marketplace add RemyDuijkeren/Flowline`) and an agent knows the full `clone → push → pull → deploy` loop — and how to migrate off other tools, like spkl — before you've even cloned a project.

---

## Install

```bash
dotnet tool install --global Flowline
```

Update later with `dotnet tool update --global Flowline`.

Prerequisites: [.NET SDK](https://dot.net) 10 or later, [Git](https://git-scm.com), and [PAC CLI](https://learn.microsoft.com/en-us/power-platform/developer/cli/introduction).

Authenticate using PAC CLI before using Flowline:

```bash
pac auth create --environment https://your-org.crm4.dynamics.com
```

---

## Quick start (project mode)

```bash
# One-time: bootstrap an existing solution into the Git repo
flowline clone ContosoSales --env https://contoso.crm4.dynamics.com

# Daily dev loop
flowline push          # push code assets to DEV
flowline pull          # pull Dataverse changes back to source
git commit -m "feat: add validation"

# Promote
flowline diff v1.2.0   # what changed since the last release
flowline deploy test
flowline deploy prod

# Or build the zip once (CI, ISV hand-off) and import that same file
flowline pack
flowline deploy prod --path artifacts/ContosoSales_1_2_0_0_unmanaged.zip
```

Starting from scratch instead? `flowline init <solution-name>` creates the publisher and solution in Dataverse, then scaffolds the repo the same way — see [Command Reference](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#init).

For full setup, auth, and project workflow: **[Getting Started](https://github.com/RemyDuijkeren/Flowline/wiki/01-Getting-Started)**

---

## Plugin registration

`flowline push` inspects your compiled plugin assembly and registers every step, image, and Custom API in Dataverse — no Plugin Registration Tool, no Maker Portal.

Decorate your `IPlugin` classes with `[Step]`, `[Filter]`, `[PreImage]`, `[PostImage]`, or `[CustomApi]` from the source-only [Flowline.Attributes](src/Flowline.Attributes/README.md) package:

```xml
<PackageReference Include="Flowline.Attributes" Version="1.0.0" PrivateAssets="all" />
```

Then you can do:

```csharp
[Step("account")]
[Filter("creditlimit")]
public class CreditLimitValidationUpdatePlugin : IPlugin
{
    public void Execute(IServiceProvider sp)
    {
        var ctx    = (IPluginExecutionContext)sp.GetService(typeof(IPluginExecutionContext));
        var target = (Entity)ctx.InputParameters["Target"];

        if (target.GetAttributeValue<Money>("creditlimit")?.Value > 100_000)
            throw new InvalidPluginExecutionException("Credit limit cannot exceed 100,000.");
    }
}
```

Already have a built assembly? Push it standalone, no cloned project needed:

```bash
flowline push plugins --path ./bin/Release/Plugins.dll --solution-name ContosoSales --env https://contoso-dev.crm4.dynamics.com
```

**[Flowline.Attributes reference](src/Flowline.Attributes/README.md)** · **[Push Plugins and Custom APIs wiki](https://github.com/RemyDuijkeren/Flowline/wiki/05-Push-Plugins-and-Custom-APIs)**

---

## Web resources

`flowline push` syncs your local web resource files straight to Dataverse — no Maker Portal upload, no manually created web resource records.

Point it at a build output folder, and it creates, updates, and removes web resources to match, standalone, no cloned project needed:

```bash
flowline push webresources --path ./dist --solution-name ContosoSales --env https://contoso-dev.crm4.dynamics.com
```

Beyond the sync itself, Flowline reads `// flowline:...` comment annotations straight out of your built files and uses them to auto-wire Dataverse metadata that would otherwise mean a Maker Portal visit:

- `// flowline:onload`, `// flowline:onsave`, or `// flowline:onchange` binds a function to a form's event — Flowline registers (and keeps in sync) the Form Event Handler and its Form Library entry, closing the last manual step in the JS dev loop.
- `// flowline:depends` links JS-to-JS and RESX dependencies, registered automatically on every `push`.

```javascript
// flowline:onload account "Account Main"
export function onLoad(executionContext) { ... }

// flowline:onchange account "Account Main" creditlimit
export function onChangeCreditlimit(executionContext) { ... }
```

**[Push WebResources wiki](https://github.com/RemyDuijkeren/Flowline/wiki/06-Push-WebResources)**

---

## Commands

| Command                                                                                                            | What it does                                                                                                                                                                                                   |
|--------------------------------------------------------------------------------------------------------------------|----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| [`clone [solution-name]`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#clone)               | Bootstrap an existing solution from Dataverse into the repo; run with no solution to pick one interactively                                                                                                    |
| [`init [solution-name]`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#init)                 | Create a new publisher + empty solution in Dataverse (greenfield), then scaffold the repo; run with no name to be prompted                                                                                     |
| [`push`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#push)                                 | Build and sync code assets to DEV; `push plugins` or `push webresources` for one target, or standalone with `--path`                                                                                           |
| [`pull`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#pull)                                 | Pull the current solution state from DEV into source control. Advises on tangled connection references; `--tidy-connrefs` cleans them up                                                                                                                                               |
| [`pack`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#pack)                                 | Pack the committed solution into a versioned zip without a target environment, solution checked; import it later with `deploy --path`                                                                          |
| [`deploy <target>`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#deploy)                    | Pack from the repo with the same checks as `pack`, then import into `test`, `uat`, `prod`, or a URL; or import a pre-built zip with `--path`, standalone outside a project                                    |
| [`provision [dev\|test\|uat]`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#provision)      | Provision a DEV, TEST or UAT environment by copying from production                                                                                                                                            |
| [`generate`](https://github.com/RemyDuijkeren/Flowline/wiki/11-Generate-Early-Bound-Types)                         | Generate early-bound C# types into `Plugins/Models/` (configurable with `--output`)                                                                                                                            |
| [`drift <target>`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#drift)                      | Compare committed source, or a pre-built zip with `--path`, against a live environment; read-only. Exits 0 unless `--exit-code` is passed. Use `diff` for the git-history axis                                 |
| [`diff [from] [to]`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#diff)                     | Report which solution components changed between two git refs (positional, or a range like `A..B`); no Dataverse connection, no auth, no network. The git-axis counterpart to `drift`                          |
| [`settings <operation>`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#settings)             | Read or change one environment's configuration. `apply` sets the environment from a settings file and `capture` writes one from it; `toggle` switches one component on or off and `set` sets one value or binding, without touching the file |
| [`scaffold <webresources\|plugins>`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#scaffold) | Write a project template into this folder and add it to the nearest solution file. No Dataverse, no auth, no network. Alias: `new`                                                                             |
| [`status`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#status)                             | Show environment info, Flowline version, and PAC CLI status                                                                                                                                                    |
| [`sln add <path>`](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#sln-add)                    | Add a `.cdsproj` to the solution file — `dotnet sln add` refuses those. Runs standalone                                                                                                                        |

---

## Documentation

Full docs live on the **[Wiki](https://github.com/RemyDuijkeren/Flowline/wiki)**. Using an AI agent? See **[AI Agents](https://github.com/RemyDuijkeren/Flowline/wiki/12-AI-Agents)** for the exit-code contract and how to install Flowline as a Claude Code / Codex plugin.

Coming from another tool? [Migration from spkl](https://github.com/RemyDuijkeren/Flowline/wiki/15-Migration-from-spkl) · [Migration from Daxif](https://github.com/RemyDuijkeren/Flowline/wiki/16-Migration-from-Daxif) · [Migration from ALM Accelerator](https://github.com/RemyDuijkeren/Flowline/wiki/17-Migration-from-ALM-Accelerator)
