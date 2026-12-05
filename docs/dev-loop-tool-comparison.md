# Dataverse developer-loop tool comparison

Last checked: 2026-12-05.

The developer loop is the inner cycle: write a plugin or a web resource, get it into DEV, test it,
bring the solution changes back to source. Deploying to TEST and PROD is covered in
[`alm-tool-comparison.md`](alm-tool-comparison.md).

Sources, each checked against source code or official docs:

- Flowline: this repo and the wiki.
- PAC CLI: `pac help` (version 2.12.2) and
  [Microsoft Learn: pac plugin](https://learn.microsoft.com/power-platform/developer/cli/reference/plugin).
- Plugin Registration Tool (PRT):
  [Register a plug-in](https://learn.microsoft.com/power-apps/developer/data-platform/register-plug-in),
  [Create a custom API with the PRT](https://learn.microsoft.com/power-apps/developer/data-platform/create-custom-api-prt),
  [Plug-in packages](https://learn.microsoft.com/power-platform/developer/howto/cli-create-package).
- spkl: [scottdurow/SparkleXrm](https://github.com/scottdurow/SparkleXrm), `spkl/` folder, last commit 2021-09-01.
- Daxif: [delegateas/Daxif](https://github.com/delegateas/Daxif), release 5.6.0 (2024-04-25).
- PACX: [neronotte/Greg.Xrm.Command](https://github.com/neronotte/Greg.Xrm.Command), release `1.2026.10.257` (2026-10-19).

## Legend

| Rating | Meaning |
|---|---|
| **Standard** | Built in |
| **Partial** | Built in, but covers part of the capability |
| **By extension** | You build it: script or another tool |
| **Not present** | Not supported |
| **?** | Not verified yet |

"From source" means the tool reads the registration from your code or files. A tool that registers
the same thing through a GUI dialog or one command per item rates **Not present** on a "from source"
row, with the manual route in the note.

## 1. Plugins

| Capability | Flowline CLI | PAC CLI | Plugin Registration Tool | spkl | Daxif | PACX |
|---|---|---|---|---|---|---|
| **Push plugin assembly**<br>Create or update the `.dll` | **Standard**<br>`push` builds, then creates or updates | **Partial**<br>`pac plugin push` updates by id; first registration needs the PRT | **Standard**<br>GUI dialog | **Standard**<br>`spkl plugins` | **Standard**<br>`Plugin.Sync`; skips an unchanged assembly | **Standard**<br>`plugin push` |
| **Push plugin package**<br>`.nupkg` with dependent assemblies | **Standard** | **Partial**<br>Updates an existing package by id | **Standard**<br>GUI dialog | **Not present** | **Not present** | **Standard**<br>`plugin push` |
| **Steps and images from source** | **Standard**<br>`[Step]`, `[Filter]`, `[PreImage]`, `[PostImage]`; stage and message from class name | **Not present** | **Not present**<br>Registered by hand in the GUI | **Standard**<br>`[CrmPluginRegistration]` | **Partial**<br>Fluent API; needs Daxif's `Plugin` base class | **Not present**<br>`plugin step register` per step |
| **Custom APIs from source** | **Standard**<br>`[CustomApi]`, `[Input]`, `[Output]` | **Not present** | **Not present**<br>Custom API designer, by hand | **Partial**<br>Links a type to an existing Custom API | **Standard**<br>Needs Daxif's `CustomAPI` base class | **Not present**<br>`customapi create` per API and parameter |
| **Workflow activities**<br>`CodeActivity` types | **Standard**<br>`.dll` only | **Not present** | **Standard**<br>Registered with the assembly | **Standard**<br>`spkl workflow` | **Standard**<br>`Workflow.Sync` | **Not present**<br>Help text points to the PRT |
| **Orphan cleanup**<br>Remove steps, images and types deleted from source | **Standard**<br>`--no-delete` opts out | **Not present** | **Not present**<br>Package update is rejected while steps reference removed types | **Standard** | **Standard**<br>Also Custom APIs and parameters | **Not present**<br>`step unregister` by hand |
| **Turn plugin steps on or off** | **Standard**<br>`settings toggle`, per step | **Not present** | **Standard**<br>GUI | **Not present** | **Partial**<br>All steps of a solution at once | **Standard**<br>`plugin step enable/disable` |

## 2. Web resources

| Capability | Flowline CLI | PAC CLI | Plugin Registration Tool | spkl | Daxif | PACX |
|---|---|---|---|---|---|---|
| **Push web resources from a folder**<br>Create or update | **Standard**<br>Builds, then syncs `dist/` | **Not present** | **Not present** | **Standard**<br>File list in `spkl.json`, or `autodetect` | **Standard**<br>Discovers files by extension | **Standard**<br>`webresources push` |
| **Delete orphaned web resources** | **Standard**<br>`--no-delete` opts out | **Not present** | **Not present** | **Partial**<br>Opt-in via `deleteaction` | **Standard** | **Not present** |
| **Form event handlers from source**<br>onload, onsave, onchange | **Standard**<br>`// flowline:onload` and friends | **Not present** | **Not present** | **Not present** | **Not present** | **Partial**<br>`forms addhandler` per handler, not from source |
| **Web resource dependencies from source** | **Standard**<br>`// flowline:depends` | **Not present** | **Not present** | **Not present** | **Not present** | **Not present** |
| **Publish after push** | **Standard** | **Not present** | **Not present** | **Standard** | **Standard**<br>`publishAfterSync` | **Standard**<br>`--no-publish` skips |

## 3. Source and projects

| Capability | Flowline CLI | PAC CLI | Plugin Registration Tool | spkl | Daxif | PACX |
|---|---|---|---|---|---|---|
| **Pull solution changes to source**<br>Export and unpack | **Standard**<br>`pull`, with version bump and change summary | **Standard**<br>`pac solution sync` | **Not present** | **Standard**<br>`unpack` | **Standard**<br>`Solution.Export` + `Extract` | **Not present** |
| **Early-bound types** | **Standard**<br>`generate`, four generators | **Standard**<br>`pac modelbuilder build` | **Not present** | **Standard**<br>`earlybound` via CrmSvcUtil | **Partial**<br>Wraps XrmContext and XrmDefinitelyTyped; you supply the exe | **Partial**<br>Late-bound constants only |
| **Project scaffolding** | **Standard**<br>`clone`, `init`, `scaffold plugins\|webresources` | **Standard**<br>`pac plugin init`, `pac solution init`, `pac pcf init` | **Not present** | **Partial**<br>`spkl.json` template only | **Partial**<br>Script templates and base classes | **Partial**<br>`webresources init`; no plugin project |
| **PCF controls** | **Not present** | **Standard**<br>`pac pcf push` | **Not present** | **Not present** | **Not present** | **Not present** |

## 4. Automation and safety

| Capability | Flowline CLI | PAC CLI | Plugin Registration Tool | spkl | Daxif | PACX |
|---|---|---|---|---|---|---|
| **Dry run**<br>Show the plan before touching Dataverse | **Standard**<br>`--dry-run` on push, deploy, settings | **Not present** | **Not present** | **Not present** | **Partial**<br>Plugin sync only | **Partial**<br>`webresources push --no-action` only |
| **Headless in CI**<br>Non-interactive, fails with an exit code | **Standard**<br>Typed exit codes per failure kind | **Standard** | **Not present**<br>GUI only | **Partial**<br>Exit code 1 on task errors | **Partial**<br>F# script; exit codes not verified | **Partial**<br>Exits -1 on any failure |
| **Service principal auth** | **Standard**<br>Reuses PAC profiles: secret, certificate, managed identity, federation | **Standard** | **Not present**<br>Interactive sign-in | **Not present**<br>User credentials or interactive | **Partial**<br>Client secret; credential store is Windows-only | **Partial**<br>Client secret, own profiles |
| **Cross-platform**<br>Linux and macOS | **Standard**<br>.NET tool | **Standard**<br>.NET tool | **Not present**<br>Windows client | **Not present**<br>.NET Framework 4.6.2 | **Not present**<br>.NET Framework 4.6.2 | **Standard**<br>.NET tool |
| **AI agent support** | **Standard**<br>`DATAVERSE_CONTEXT.md`, `AGENTS.md`, Claude Code / Codex plugin | **Partial**<br>`pac tool init-skills` | **Not present** | **Not present** | **Not present** | **?** |
| **Install** | **Standard**<br>`dotnet tool install -g Flowline` | **Standard**<br>.NET tool or MSI | **Standard**<br>`pac tool prt` | **Partial**<br>NuGet package with `spkl.exe` | **Partial**<br>NuGet library used from `.fsx` scripts | **Standard**<br>`dotnet tool install -g Greg.Xrm.Command` |
| **Actively maintained** | **Yes** | **Yes** | **Yes** | **No**<br>Last release 2021 | **Low**<br>Last release Apr 2024 | **Yes** |
