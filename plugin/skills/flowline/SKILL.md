---
name: flowline
description: Dataverse ALM via the Flowline CLI — greenfield solution creation, plugin registration, web resource sync, and solution deploy for Git-tracked Dataverse solutions. Use when the repo has a `.flowline` file at its root, when the user mentions Dataverse plugins, web resources, Custom APIs, or solution deploy, or when spkl/PAC plugin registration workflows come up.
---

# Flowline — deterministic Dataverse ALM

## Detect

A Flowline project has `.flowline` at the repo root and **exactly one** Dataverse solution directly at
that root: `Solution/` (PAC-managed solution XML), `Plugins/`, `WebResources/`. There is no
`solutions/<Name>/` wrapper — a second solution is a separate repo.

Those three folders are the scaffolded default, not a requirement: every command after `clone`/`init`
locates the projects by reading the `.slnx`/`.sln` file, so they can be moved or renamed freely. Never
assume a path — read the solution file.

No `.flowline`? Route in this order:

1. **Migration candidate** — `spkl.json`, a Daxif `_Config.fsx`/`*.daxif`, a `.pacxproj`, or an ALM
   Accelerator pipeline: defer to the `flowline-migration` skill. Don't offer `clone`/`init`.
2. **Plugin-DLL-only task** (register a compiled assembly, no project wanted): standalone mode —
   `flowline push plugins --path <dll|nupkg> --solution-name <SolutionName> --env <url>`, or
   `flowline push webresources --path <folder> ...` for web resources. One target per call.
   No `clone`, no `.flowline`. The solution must already exist in the environment.
3. **The solution already exists in Dataverse** → `flowline clone <SolutionName> --env <url>`. Bare
   `flowline clone` picks interactively (environment, then one of its unmanaged solutions). Clone only
   *adopts* — it never creates a solution.
4. **Nothing to adopt — true greenfield** → `flowline init <Name> --env <url> --publisher-prefix <prefix>`.
   This creates the publisher and an empty unmanaged solution in Dataverse, then scaffolds the repo
   around it. Sandbox and Developer environments only; it refuses a Production target.

`clone` needs an existing git repo — run `git init` first if there is none.

## Source-of-truth model

By default **PROD holds the unmanaged solution and plays the role `master` plays in Git**; a DEV
environment is a branch of it. So `clone` normally pulls from PROD, `push`/`pull` work against DEV, and
`deploy` promotes DEV's work onward. A team keeping only managed in PROD and treating DEV as truth is
also supported — don't assume either way beyond what `.flowline` says.

`flowline provision [dev|test|uat]` is how a DEV gets branched off PROD — it copies PROD into the
target with `pac admin copy`, creating the environment as a **Sandbox** when it doesn't exist yet —
so a provisioned DEV is always a Sandbox. A Developer environment is a fine `clone`/`pull` source but
can't be reached this way. Copy mode defaults to
minimal (schema, no data) for `dev` and full for `test`/`uat`; `--copy full|minimal` overrides.
An existing target asks to overwrite interactively; non-interactively it needs `--force overwrite`.

Re-provisioning is the intended way to resync DEV with PROD after promoting — but **it is slow**:
typically 30 minutes to 2 hours, and Flowline raises `pac`'s wait ceiling to 8 hours for the rare
long copy rather than because one is expected. In practice you make several changes against one DEV and
re-provision only when it has drifted far enough from PROD to be misleading. Never suggest it as a
routine post-deploy step.

## Core loop

1. **Edit code.** Registration intent lives in the code, never in the Plugin Registration Tool:
   - C# plugin classes: `[Step]`, `[Filter]`, `[PreImage]`, `[PostImage]`, `[Handles]`,
     `[CustomApi]` (+ `[Input]`/`[Output]`). `[CustomApi(UniqueName = "prefix_Name")]` adopts an
     already-live Custom API whose name doesn't match the class-name convention.
   - JS web resources: `// flowline:onload`, `onsave`, `onchange`, `depends`, plus tab
     (`tabstatechange`) and IFRAME (`onreadystatecomplete`) events. Append `[order:N]` to fix
     cross-file handler order, `[bulkEdit]` (onload only) to toggle the library's bulk-edit setting.
   - Generated early-bound classes under `Models/` are `flowline generate` output — never hand-edit
     them, and see the `flowline-generate` skill when they're stale, missing, or won't compile.
2. `flowline push --dry-run` → read the printed plan (creates, updates, deletes, orphans) and show it
   to the user before anything mutating. It ends with `Air push complete`; nothing was written.
3. `flowline push` → deterministic sync to DEV, including orphan cleanup. A second run says
   `Nothing to push — already up to date.`
4. `flowline pull` after any Maker Portal change; commit the result.
5. Promote: `flowline deploy test` → `flowline deploy prod`, DTAP-gated. `flowline deploy <env> --dry-run`
   runs every pre-flight (git-clean, drift, pack, DTAP gate, solution checker, orphan report) plus a
   labeled backup, then stops before importing; it ends with `Dry run complete`.
   To ship a zip instead of deploying (CI artifact, ISV hand-off), run `flowline pack`: it packs the
   committed solution into `artifacts/<Solution>_<version>_managed|unmanaged.zip` without a target,
   and `flowline deploy <env> --path <zip>` imports that same file later.

6. `flowline settings apply <env>` after a deploy, when the environment needs values or component state a
   deploy can't carry: environment variable values, connection reference bindings, and the cloud flows,
   classic workflows or plugin steps that must be off. It reads `Solution/deploymentSettings.<env>.json`
   and touches only what that file names — `CloudFlows`, `Workflows` and `PluginSteps` are name-to-boolean
   maps, and business process flows and business rules are outside its reach entirely. Re-running it changes nothing, so it is safe on every pipeline run; `--dry-run` reports
   the change set and writes nothing. `flowline settings capture <env>` writes the file from the
   environment instead — use it to create the first one, then commit it. Name the environment: omitting it
   exits 15 in a non-interactive run, and only at a terminal does it offer a pick of the configured ones.
   After writing, it reports how many entries still have no value; at a terminal it offers to fill those
   in, non-interactively it only counts them.

   Keep secrets out of the committed file: write `${NAME}` as a `Value` or `ConnectionId` and `settings apply`
   reads shell variable `NAME`. Set every referenced variable before an unattended run; an unset one
   exits 15 before anything is applied, and the error names each one. A Secret variable backed by Key Vault
   takes its Key Vault reference as its `Value`, written like any other value.

   `settings apply` follows pac's rules: an empty or missing `Value` exits 11 before connecting, and a
   variable or connection reference the solution doesn't hold exits 15 before any write. Delete an entry to
   leave its component alone; `"Value": null` removes the value so the default applies, and `capture` writes
   it for a variable that has no value but has a default. `${NAME}` and
   `null` are Flowline's only; don't hand such a file to `pac solution import`.

   `"ProcessOwner": "<upn-or-application-id>"` in the file makes `settings apply` reassign every cloud flow
   and classic workflow to that user or application user, so flows survive their maker leaving. `capture`
   never writes it; add it by hand. An owner missing from or disabled in the environment reassigns nothing
   and exits 18. Flowline's identity needs the Change Owner privilege on processes.

   To change a single component without the file, use `flowline settings toggle <env> <name> --on|--off`
   or `flowline settings set <env> <name> --value <v>`; `--value null` clears a variable's value so its
   default applies. The environment comes first: a first argument
   that is neither a role nor a URL exits 15 before anything is read, and when the two were
   swapped the error prints the corrected line. Narrow either with `--type`: on `toggle` that is `flow`,
   `workflow`, `rule`, `bpf`, `action`, `plugin`, `form` or `view`; on `set`, `envvar` or `connref`. A
   name is matched across every class the command covers, and a name matching two stops the run naming
   both. Leave the flag off and it reads and prints the current state instead. Leave the name off in a
   non-interactive read and it lists the components and exits 0 — `toggle` with each one's state and
   type, `set` with names only. Leave the name off a non-interactive write (`--on`, `--off`, `--value`)
   and it exits 15, printing your command with `<name>` to fill in. The file still wins on the next
   `settings apply` for the classes it declares; business rules, business process flows and actions are
   switchable but never in a file, so nothing puts them back.

`flowline drift <env>` is the read-only preview of what a deploy would flag — safe against prod at any
time. `flowline diff` is the same question on the git axis: which components changed between two points
in history, with no connection, no auth and no network. `flowline status` reports environments, auth and
git state without touching anything.

If the solution's schema changed *and* the plugin code uses early-bound types, run `flowline generate`
before building — see the `flowline-generate` skill. Late-bound plugins never need it.

## Contract

- **Branch on exit codes, not output text.** Non-zero is always a named code; the error message embeds
  the fix command verbatim — run it, don't parse prose for it. Output wraps at 80 columns in a non-TTY,
  so prose parsing is unreliable by construction.
- **There is no machine-readable mode and no blast-radius field.** `--dry-run` prints a human-readable
  plan. Read it, summarize it for the user, and get approval before the real run — don't look for a
  field to branch on automatically.
- **`push` exiting 0 doesn't mean the task is done.** It means registration succeeded. Verify the actual
  behavior (the step fires, the form loads the script) before reporting the change complete. A deploy
  can also exit 0 having only *reported* some orphans — see below.
- **Authority rule:** `push` treats the repo as authoritative — anything in DEV not present in source
  gets deleted (that's the point of orphan cleanup). `pull` treats DEV as authoritative for solution
  metadata — the repo gets updated. TEST/UAT/PROD are never authoritative: a change made directly there
  is drift, surfaced by `flowline drift`, fixed by porting it to DEV first. Never push over DEV changes
  that haven't been pulled.
- **Auth profile is guarded.** Every Dataverse-touching command checks that PAC CLI's *active* auth
  profile matches the target environment. Non-interactively a mismatch fails with a `pac auth select`
  remediation — pass `--auto-select-auth-profile` (`-a`) in CI to switch automatically.
- **Diagnose before guessing.** `flowline status` is read-only and answers environment/auth/git
  questions in one call — run it first when an exit code points at auth or connectivity (4, 10).
- **Every run writes a full log** — with the verbose detail regardless of the console filter — but the
  path is printed *only when the command fails*. After a successful run, construct it:
  `<root>/Flowline/logs/<yyyy-MM-ddTHHmmss>Z-<command>.log`, where `<root>` is `%LOCALAPPDATA%` on
  Windows, else `$XDG_CACHE_HOME`, else `~/.cache`. Reading the log is the alternative to re-running
  with `--verbose`.

## What `pull` writes, and how to read it

Every `pull` rewrites two files in the repo. Both are generated output — edit the source, never these.

**`CHANGES.md`** — the same tree `pull` prints, as a file: components added, modified, or removed in
DEV since the last commit. It describes *this pull*, so it is replaced every run, not appended to.

**`docs/DATAVERSE_CONTEXT.md`** — a schema digest built from `Solution/src/`. Read it for logical
names, types, option set values, and which columns a form or view uses.

Its one limit, and it causes real mistakes: **it documents what the solution owns, not what a user
sees.** A form's XML carries only the cells this solution touches, so a field that exists on the
form but was never customized here simply isn't listed — its absence is not evidence it doesn't
exist. Conversely a listed field can still be hidden at runtime by a form script. Confirm against
Dataverse before concluding a column or control is missing.

Two more reading notes:

- `~ entity metadata` in a change report means the entity's XML changed without a listed
  attribute-level change — often ordering or a dependency block, not a customization.
- Flipping `--managed` changes the *extraction format* (`Solution.xml` goes `<Managed>0</Managed>` →
  `2`), so the first pull after it reports a large one-time diff that isn't a customization change.
  Commit it once and move on.

## Orphan cleanup — what actually gets deleted

`push` reconciles what it owns automatically; deleting a whole orphaned assembly or an unattributable
Custom API needs `--force delete-orphans`.

On `deploy`, the action depends on how confidently the component can be identified:

| Component | On deploy |
|---|---|
| Plugin assemblies, Custom APIs | deleted automatically |
| Web resources | deleted only with `--force delete-orphans` |
| Bots, connection references, tables, security roles, workflows | **reported only** — a human removes them |

Anything left in place reads as `detected, not auto-removed`. Treat a deploy that reports those as
"partially reconciled, go look", not as finished. Exit 18 (`PartialSuccess`) means the import landed but
some cleanup failed.

## Flags worth knowing

- `push`: bare `push` pushes every target the project has. `push plugins` and `push webresources`
  (alias `wr`) push one. Every form takes `--no-build`, `--no-delete`, `--dry-run`, `--env <role|url>`
  (DEV only). `push plugins` adds `--assembly-only`, `push webresources` adds `--no-publish`, and both
  take `--path` for standalone mode.
- `deploy`: `--dry-run`, `--path <zip>`, `--no-delete`, `--no-backup`, `--skip-dtap-check`,
  `--skip-solution-check`, `--skip-component-check`, `--binaries-from-build` (pack plugin and web
  resource binaries from the build instead of the committed copies), `--no-build`, `--settings-file <path>`
  (import with that settings file, then run `settings apply` over it in the same run).
- `pack`: `--output <dir>`, `--skip-solution-check`, `--binaries-from-build`, `--no-build`, `--unmanaged` (this run only, from a managed project).
- `pull`: `--bump patch|minor|major|none`, `--managed [false]`, `--no-build`, `--tidy-connrefs`,
  `--env <role|url>` (DEV only). Every pull reads the solution's connection references in DEV before
  the bump and export, and warns with counts plus `Run 'flowline pull --tidy-connrefs' to untangle
  them.` when it finds duplicates, different-account groups, unused references or default names.
  Without the flag nothing changes in DEV, the exit code is unchanged, and a review that can't run
  is one warning. `--tidy-connrefs` applies the cleanup before the export: at a terminal it asks;
  unattended it merges same-connection groups that have a settings file for every role and removes
  unused references, and only reports different-account groups and renames. It is a boolean flag, not
  a `--force` specifier. There is no `pull --dry-run`: a pull
  without the flag is the preview, and with `--bump none` it writes nothing to DEV. Copies of removed
  references stay in TEST/UAT/PROD, where `deploy` reports them as orphans.
- `init`: `--env <role|url>` (DEV only), `--publisher-prefix <prefix>`, `--publisher-name`, `--display-name`.
- `diff`: two optional ref positionals: `diff`, `diff A`, `diff A B`, `diff A..B` (shorthand for
  `A B`), `diff A...B` (merge base of A and B, against B); without a second ref the right side is the
  working tree, so uncommitted and untracked files count. Plus `--write [FILE]` (bare: `CHANGES.md` at
  the project root, left alone when nothing changed since that's `pull`'s file; with a value: a relative
  path resolves against the current folder, and it's rewritten every run), `--exit-code`. Writes nothing
  unless `--write` is passed.
- Global (every command): `--verbose` (`-v`), `--force <specifier>` (`-f`). Dataverse-touching commands
  only (`clone`, `push`, `pull`, `pack`, `deploy`, `provision`, `generate`, `drift`, `settings`): `--no-cache`,
  `--auto-select-auth-profile` (`-a`). `--env <role|url>` on `clone`, `push`, `pull`, `generate`,
  `init` and `provision`. On `provision` it names the Production source to copy from, default `prod`.
- `flowline sln add <path.cdsproj>` wires a `.cdsproj` into the solution file — `dotnet sln add`
  refuses `.cdsproj` *and exits 0 while refusing*. Runs standalone: no `.flowline`, no git, no login.

## `--force` specifiers

Exit 17 (`ForceRequired`) always names the specifier to add. Passing one that isn't valid for that
command fails with the valid list.

| Command | Valid specifiers |
|---|---|
| `push` | `delete-orphans`, `recreate-assembly`, `delete-form-handlers`, `config` |
| `push plugins` | `delete-orphans`, `recreate-assembly`, `config` |
| `push webresources` | `delete-form-handlers`, `config` |
| `deploy` | `drift`, `first-import`, `delete-orphans` |
| `pack` | `drift`, `dirty` |
| `pull` | `dirty`, `config` |
| `provision` | `overwrite`, `config` |
| `clone`, `init`, `settings`, `drift`, `generate` | `config` |

`deploy`'s `delete-orphans` is narrower than `push`'s: it gates exactly one unattributable case (a
Custom API with no plugin type) plus web-resource orphans. Everything else follows the table above.

## Exit codes

Exit codes are a stable public API — they don't change meaning across Flowline versions.

| Code | Name | Meaning | Corrective action |
|------|------|---------|-------------------|
| 0 | Success | Command completed | — |
| 1 | GeneralError | Unexpected/unhandled error | Check error output |
| 3 | NotFound | A Dataverse solution, or a local file the command needs, wasn't found | Verify the name or path named in the error |
| 4 | NotAuthenticated | No usable PAC auth profile | Run: `pac auth create --environment <url>` |
| 10 | ConnectionFailed | Dataverse environment unreachable | Check the environment URL in `.flowline` |
| 11 | ConfigInvalid | `.flowline`, the `.sln`/`.slnx`, or a settings file is missing or malformed; a role keyword was used with no project to resolve it from; the solution couldn't be identified outside a project; a settings file holds a `${...}` that isn't a `${NAME}` reference; or `settings apply` found an environment variable with an empty or missing `Value` or a `null` `ConnectionId` | Check the file named in the error. For a role outside a project, pass the environment URL. When the error asks for a flag, pass it — `--solution-name` outside a project |
| 12 | DirtyWorkingDirectory | Uncommitted git changes block the operation | `git commit` or `git stash` first (`pull` and `pack` also accept `--force dirty`; `deploy` does not) |
| 13 | BuildFailed | `dotnet build` or PAC pack failed | Fix the build errors and retry |
| 14 | VersionConflict | Reserved: allocated in this contract but never thrown by any command | — |
| 15 | ValidationFailed | Missing dependencies, invalid `--force` value, an unknown option, schema mismatch, contradictory flags, a `settings` target that is neither a role nor a URL, a scripted `settings toggle`/`set` write with no component name, a settings file `${NAME}` whose variable is unset, a settings file variable or connection reference the target's solution doesn't hold, or a managed `deploy` target still holding a staged upgrade | Read the error; for `${NAME}`, set the variables it names; a staged upgrade prints the `pac` command for each fix, so check Solution history in the target before running either; a flag conflict names both flags, an unknown option names it, and a missing name or swapped order prints the line to run |
| 16 | Timeout | PAC CLI 60-minute limit exceeded | Retry; check environment health |
| 17 | ForceRequired | Destructive operation needs explicit confirmation, including a declined confirmation prompt (e.g. `deploy`'s first-import prompt, `provision`'s overwrite prompt) | Add the `--force <specifier>` the message names |
| 18 | PartialSuccess | `deploy` imported but some orphan cleanup failed, `settings apply` (or `deploy --settings-file`) couldn't write some components, a `settings capture` sweep couldn't reach an environment, or `pull --tidy-connrefs` stopped part way (nothing exported) | One failure and every failure share this code — read the printed counts. Fix what the output names and re-run; both commands are safe to repeat |
| 19 | Inconclusive | A check couldn't run to completion — `drift`'s empty-input guard skipped the comparison, a deploy verification step couldn't finish (e.g. a locked directory or a Dataverse query fault), or every component in a `settings apply` (or `deploy --settings-file`) file's state sections was missing from the target | Not a pass/fail signal — read the printed reason. For `settings apply` it usually means the wrong settings file or the wrong environment |
| 20 | WriteTargetOccupied | A file already occupies a path the command would write to (e.g. `scaffold` meeting an existing template file) | Nothing is broken — something valid is in the way. Move the named file aside, or run the command somewhere else |
| 21 | AssemblyNotRegistered | Deploy imported, but a plug-in package holds an assembly with no registration in the target, or one registered with no plugin types | Create the `pluginassembly` record under that package (sandbox isolation, matching version/culture/public key token), then deploy again so the content write populates its plugin types — repeats every deploy until that record exists |
| 22 | ChangesFound | `drift --exit-code` or `diff --exit-code` found changes | **Not a failure**: the comparison ran and something differs. Only returned when `--exit-code` is passed; without it a run with changes still exits 0 (`drift`'s default). Branch on it instead of parsing output |
| 130 | Cancelled | Ctrl+C / SIGINT | An interrupted `settings apply` still prints the components it applied before stopping; re-run to finish |

Codes 2 and 5 are intentionally unused.

## Gotchas that look like bugs

- `deploy dev` is rejected outright, `--dry-run` or not. Use `flowline pull`, or `flowline drift dev`
  as the preview.
- `drift`/`deploy` compare Dataverse against **committed** `Solution/src/`, not build output — anything
  pushed but not yet pulled and committed shows as an orphan. Correct behavior.
- A long `deploy`/`clone`/`pull` is genuinely slow (a real import can exceed 10 minutes, silent for
  minutes at a stretch). Don't kill it on apparent idleness — a kill mid-publish leaves the import
  committed with post-import cleanup unrun.
- Commands act on the current directory; there is no `--project` flag. A harness that resets cwd must
  wrap every call.
- Plugin **package** (`.nupkg`) content syncs by content, not version — the version can stay fixed
  while code changes apply. A package's name and version can't be changed after creation.
