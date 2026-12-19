# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Settings files take a `ProcessOwner`: a user's UPN or an application user's application ID. `settings apply` gives every cloud flow and classic workflow in the solution that owner, so flows stop depending on the person who imported them. A cloud flow keeps its state; a classic workflow that is on is turned off, reassigned and turned back on. An owner that is missing or disabled reassigns nothing and exits 18. `capture` never writes it. `capture` and `apply` name the owners when flows have more than one or a disabled one.
- Settings files can take a value from an environment variable: write `${NAME}` in an environment variable `Value` or a connection reference `ConnectionId`, alone or inside other text. `settings apply` resolves every reference before it connects. At a terminal an unset variable is asked for with the input hidden; otherwise the run stops with exit 15 naming each missing variable, `--dry-run` included. Any other `${...}` stops with exit 11. `capture` keeps references as written, `set` warns instead of offering to overwrite one, and `pull`'s connection reference cleanup compares references by the text written, so two entries naming different variables are never offered as one connection.
- `deploy --settings-file <path>` imports with the settings file and applies it in the same run. The file is checked before anything is packed: an empty `Value` exits 11 and an unset `${NAME}` exits 15. A variable or connection reference the package doesn't contain exits 15 before the import. pac gets a copy with `${NAME}` resolved and `null` values left out, written owner-only to a temp folder that is removed afterwards. After the import, `settings apply` runs over the file: owner and component state, and a `null` clears its value. A failed write exits 18, and a file whose every declared component is missing from the target exits 19. `--dry-run` previews the apply against the environment as it is before the import.
- Without `--settings-file`, `deploy` to a role ends by printing `flowline settings apply <role>` when the project has a settings file for that role.
- `pack --unmanaged` packs the unmanaged zip from a managed project for one run, without changing the managed setting in `.flowline`.
- `pack --force dirty` packs uncommitted changes in the pack inputs, so you can check that work packs before you commit it. It packs what `git add -A` would commit, warns with the changed files, and the zip matches no commit. `deploy` still needs a clean tree.
- `settings set <env> <name> --value null` clears an environment variable's current value, so its default applies; at a terminal, a variable with a value offers "Clear it" as a choice. If the settings file declares the variable, `set` offers to record it as `"Value": null`. A connection reference can't be cleared.

### Changed

- **Breaking:** `settings apply` follows pac's rules for environment variables and connection references. A variable with an empty or missing `Value` stops the run with exit 11 before it connects, naming the file and every entry; it used to be skipped. A variable or connection reference the solution doesn't hold stops it with exit 15 before anything is written. `--dry-run` stops the same way. A `Value` of `" "` is written as given. An empty `ConnectionId` is still left alone, and the run now warns about it. Delete an entry to leave its component as it is.
- `"Value": null` in a settings file removes the variable's current value, so its default applies. `--dry-run` reports it as would clear. pac rejects `null`, so apply such a file through `flowline settings apply` or `deploy --settings-file`.
- `capture` writes `"Value": null` for a variable with no value in the environment and a default, so a captured file applies as it is. A variable with neither is still written as `""`, which `apply` stops on until you fill it in.
- `capture` writes an empty `Value` for a secret stored in Dataverse, as `pac solution create-settings` does, instead of `<set-this-secret>`. Apply then stops with exit 11 on that empty value until you fill it or delete the entry; Flowline never writes a secret stored in Dataverse, so delete it and set the value in the maker portal. `settings apply` no longer recognizes `<set-this-secret>`. Guided fill no longer asks for secrets, nor for a value set to `null`.
- `capture` and `pull` remove a variable or connection reference that left the solution from the settings file and name it, as `pac solution create-settings` does. Entries in the state sections are still kept.
- Settings files can hold `//` and `/* */` comments, as pac allows.
- `deploy` packs first, with the same checks as `pack`, before it contacts any environment. A `dev` target is still refused first, before any of those checks. A dirty tree, drift or pack failure now shows before the environment check, and a deploy refused later leaves its zip in `artifacts/`. A `--path` zip has its solution name and managed flag checked before the environment check too. A single failure keeps its exit code; when a run has several, the first in the new order decides it.
- `deploy` prints one line naming the zip it imports and where it came from: the commit it was packed from, `--path`, or standalone. The separate standalone identity note is gone from `deploy`.
- `deploy` now prints the same note as `pack` when a mapping file sits beside the cdsproj.
- The DTAP gate reads the version from the zip on every route.

### Removed

- **Breaking:** `--force all` is gone. Approve each hazard by name and repeat the flag for several, for example `--force drift --force delete-orphans`. An invalid value lists the ones the command takes.

### Fixed

- `generate` with the `pac` or `ebg` generator no longer generates types for every table in the environment when the solution has no tables and no `--extra-tables` are set. It now stops with an error and writes nothing.

## [0.22.0] - 2026-11-28

### Added

- `flowline pack` packs the committed solution into a versioned zip without a target environment, so CI can build it once and import that same file later with `deploy --path`. ([#24](https://github.com/RemyDuijkeren/Flowline/issues/24))
- `pack` and `deploy` take `--binaries-from-build` to build the plugin and WebResources projects and pack that output in place of the committed binaries. It replaces gitignoring the binaries and copying build output into `Solution/src`, and needs the whole repository committed.
- `pull --tidy-connrefs` untangles a solution's connection references in DEV before the export: it merges duplicates, removes unused references, re-points flows and updates the settings files. At a terminal it asks before each kind of change; unattended it only applies the safe ones and reports the rest.

### Changed

- **Breaking:** `deploy` packs fresh on every run, and the cached zip with its `.manifest.json` is gone. To import one build into several environments, run `pack` and pass its zip to `deploy --path`.
- **Breaking:** the zip `deploy` writes is named `<Solution>_<version>_managed.zip` (or `_unmanaged.zip`) instead of `<Solution>_managed.zip`. On GitHub Actions, read the path from the `artifact-path-<Solution>` step output.
- **Breaking:** `deploy` packs only the files committed in `Solution/src`, so a plugin assembly, plugin package or web resource whose binary isn't committed now fails the pack. Use `--binaries-from-build` instead of copying build output into gitignored folders.
- `pull` warns when the solution's connection references in DEV have duplicates, unused references or default names, and suggests `--tidy-connrefs`. It changes nothing in DEV and the exit code stays the same.

### Fixed

- `deploy` no longer deletes a plugin package the deployed solution still carries when the target's package holds an assembly your new package dropped. It now keeps the package and warns before the import, since Dataverse rejects that import until you update the package in the Plug-in Registration Tool.
- A failed solution import in `deploy` points at pac's error instead of telling you to check your PAC login.
- The Plugins project that `clone`, `init` and `scaffold plugins` create now builds on .NET SDK 11 instead of failing with NU5017. For a project created earlier, change `<TargetFramework>net462</TargetFramework>` to `<TargetFrameworks>net462</TargetFrameworks>` in `Plugins/<Name>.Plugins.csproj`; a build that fails with NU5017 now names the project and this change.
- `push webresources` no longer republishes a text web resource whose only difference is line endings or a UTF-8 byte order mark, and the drift warnings in `pull` and `deploy` ignore the same differences.
- `push plugins` no longer reports steps on a service endpoint (Azure Service Bus, webhook, Event Hub) as orphans, so `--force delete-orphans` no longer deletes them. ([#21](https://github.com/RemyDuijkeren/Flowline/issues/21))
- Every command returns to the prompt about two seconds sooner when telemetry is on. The exporter's own SDK usage reporting was waiting on an Azure host check that only times out off Azure, and it is now switched off.

## [0.21.0] - 2026-11-09

### Added

- Flowline reports crashes and usage to its authors. Every run sends the command, its exit code and duration, a timing for each phase it goes through, your OS and tool versions, whether you are on CI, the full exception when something fails, and the run's log lines. On by default, with a notice on stderr after the first run that sends and again after each update. `pac telemetry disable` turns it off and persists; `FLOWLINE_TELEMETRY_OPTOUT` or `PP_TOOLS_TELEMETRY_OPTOUT` do the same for a CI image. Everything that could name you or a client is hashed first: your log file shows exactly what was sent. See the Telemetry section in the README.

### Changed

- **Breaking:** `settings state` is renamed `settings toggle`, `settings value` is renamed `settings set`, `settings push` is renamed `settings apply`, and `settings pull` is renamed `settings capture`. Arguments and flags are unchanged. No aliases: the old names fail as unknown commands.
- **Breaking:** `settings toggle` and `settings set` need the component name to write in a script. With `--on`, `--off` or `--value` and no name, a non-interactive run exits 15 and prints your command with `<name>` to fill in, instead of listing the components and exiting 0 without writing anything. `--dry-run` fails the same way. At a terminal you still pick one from the list, and a read with no name still lists.
- **Breaking:** the `sync` alias for `pull` is removed. Use `flowline pull`.
- **Breaking:** `status`, `diff`, `scaffold` and `sln add` no longer take `-f`/`--force`. They have nothing to force and always rejected it, but their help listed it. Passing it now fails as an unknown option, still exit 15.
- **Breaking:** `deploy` by role checks the environment type before importing. `prod` must point at a Production environment, and `dev`, `test` and `uat` must not. A deploy that used to import into a wrongly typed environment now exits 15 before anything is written. To deploy to an environment that is typed otherwise on purpose, such as a Default or Trial environment used as prod, pass its URL instead of the role: a URL target isn't type-checked.
- **Breaking:** `push` names its target as a subcommand: `push plugins` and `push webresources` (alias `wr`). Bare `push` still pushes every target the project has. `--scope` is gone: `--scope plugins` becomes `push plugins`, `--scope webresources` becomes `push webresources`, and `--scope assemblyonly` becomes `push plugins --assembly-only`. `--no-publish` moves to `push webresources`. Stand-alone mode takes `--path` on the subcommand, one target per call: `--plugin-file <dll>` becomes `push plugins --path <dll>` and `--webresources <folder>` becomes `push webresources --path <folder>`. No aliases: the old options fail as unknown options. A named target the project doesn't have is an error, where bare `push` skips it, and `--force` accepts only the values the command can use.
- **Breaking:** `push` and `generate` take the solution as `-n|--solution-name` instead of a positional. `flowline push Contoso` becomes `flowline push --solution-name Contoso`, the same option the `settings` commands use. No alias: the old form fails with a message naming the flag to use, or `--env` when the word was an environment such as `dev`.
- A managed `deploy` stops early when the target still holds a staged upgrade. An earlier upgrade that timed out or failed leaves a `<Solution>_Upgrade` holding solution, and Dataverse blocks every later upgrade until it's gone. `deploy` now finds it before packing and exits 15, naming the staged version and the `pac solution upgrade` and `pac solution delete` commands that clear it, instead of failing the import after the backup with a message that blamed your PAC login.
- `deploy` to `test`, `uat` or `prod` prints the git commands that record what it deployed, as in `git tag -f -a deployed/prod -m "ContosoSales 1.2.4.0" <commit> && git push -f origin refs/tags/deployed/prod`. Flowline doesn't run them: you do, under your own git rights. Once the tag is pushed, `flowline diff deployed/prod` shows what changed since that deploy. Not printed for a URL target or a `--path` deploy, where no role or commit is known.
- `settings` commands accept `-n` as the short form of `--solution-name`.
- `settings` commands accept `--solution-name` inside a Flowline project when it names the project's own solution. A different name is still an error, now naming both, the way `push` and `generate` already handle a solution name. A stand-alone script keeps working when run from inside a project.
- `settings toggle` leaves forms and views out of its list unless `--type form` or `--type view` is given. A line says how many it left out, and a form or view named in full still resolves.
- A mistyped command suggests the right one, as in `Did you mean 'push'?`. Every parse error now shows the line you typed with a marker under the part that's wrong. Exit code is unchanged.
- A missing required argument points at the command's help, as in `Run 'flowline deploy --help' for usage and examples.`
- An option given without its value says so and lists the values it takes, as in `pull --bump`, instead of `Failed to convert '__default_command' to BumpComponent`.
- A second Ctrl+C quits right away. The first one cancels and says so on stderr; if the run doesn't stop, press again. Exit code is 130 either way.
- Help text fixes. `settings set` no longer claims a value is required (an empty value is what's refused). `--managed` reads the same on `clone` and `pull`. `--bump` and `--generator` show that they take a value. `generate --client-secret` names `AZURE_CLIENT_SECRET` as its fallback, and root help names the telemetry opt-out.
- `clone` and `init` show their positional as `[solution-name]`, the name the flag has on the other commands. How it is passed is unchanged.
- A `settings` or `drift` target that is neither a role nor an `http(s)://` URL fails up front with exit 15, instead of failing at the PAC profile lookup (usually exit 4, with advice to authenticate against it, or 10 with a universal profile active). The error names the line to run. When the environment and the component name were swapped, the error prints the corrected line. A host with no scheme is rejected the same way `--env` rejects it: pass the full URL.
- A role whose `.flowline` value isn't an `http(s)://` URL fails with exit 15 on every command, `clone` included, naming the key to fix. `drift`, `settings`, `clone` and the `--env` commands used to send the value on to the PAC profile lookup as if it were a URL.
- Environment errors read the same on every command. The "isn't a role or a URL" error, the error for a role used outside a Flowline project, and the error for a role with no URL in `.flowline` now share one wording, each ending with that command's way out. A role pointing at the wrong environment type names the `.flowline` key to fix. The environment check names the URL when it can't find the environment, and `deploy`'s "Target:" line becomes that same check line. Exit codes are unchanged.
- Log files hide more. Environment URLs and email addresses were already replaced by a salted hash; filesystem paths, solution names and Git branch names now are too. A path keeps its shape, so `/home/<hash>/Projects/<hash>/Solution` still tells you what the layout was without naming you or your client.
- A failure's exception is written to the log file scrubbed, including the whole inner chain. The type, the message and the stack trace are all still there; what is no longer there is the environment URL or the home path a message happened to quote.
- `generate --generator` marks `xrmcontext` (XrmContext v4) as preview, and the `xrmcontext3` auth error no longer suggests switching to it.

### Fixed

- `pull` with nothing new in DEV says there is nothing to deploy. The version bump left Solution.xml changed, so it used to suggest a commit and `git tag`. It now says only the version moved, and names `--bump none` to skip the bump next time.
- `push` reads every Custom API under your publisher prefix, not just the first 5000. In an environment with more Custom API records than that, the rest were missed, so `push` could try to create one that already existed or fail to clean up one source no longer declares.
- `settings apply` refusing a component that still holds the capture placeholder now names the placeholder text to replace.

## [0.20.0] - 2026-09-19

### Fixed

- **Linux and macOS: every command that reads a PAC auth profile works again.** Flowline looked for PAC's data folder under the wrong spelling, which only ever resolved on Windows.
- **Linux: Flowline reuses the token `pac auth create` already acquired.** It read a plaintext file while PAC stores tokens in the system keyring, so commands stopped at a session-expired message that re-authenticating could not clear. macOS is still affected.
- **`flowline status` is about twice as fast and no longer reports a random environment as unreachable.** It checks each environment over its own Dataverse connection, one at a time, instead of running concurrent PAC processes that contended for the token store.
- **`flowline status` says it could not check an environment, with the reason, instead of claiming you are not authenticated.** The grid legend now reads "check failed".
- **`flowline status` reports the .NET, PAC CLI and Git actually installed**, rather than what was installed up to seven days ago.
- **An error about PAC auth profiles no longer prints PAC's entire help text.**

## [0.19.0] - 2026-09-13

### Breaking

- **`--dev`/`--prod`/`--uat`/`--test` are replaced by one `-e|--env <role|url>`** on `clone`, `push`, `pull`, `generate`, `init` and `provision`. Pass a role keyword (`dev`, `test`, `uat`, `prod`) or a URL. On `provision` it names the Production source to copy from, and its own `--prod <URL>` is gone. No aliases for any removed flag.
- **`--pluginFile` is renamed `--plugin-file`** (short `-p` unchanged).
- **`provision`'s `--allow-overwrite` is replaced by `--force overwrite`.** An existing target now asks before overwriting, and needs the flag non-interactively; it used to proceed without asking.
- **`drift` exits `0` when it finds orphans**, as it always has for a clean comparison. Pass `--exit-code` to get `22` when there is something to report, matching `git diff --exit-code`.
- **`clone` fails instead of guessing** when several environments are configured and `--env` is omitted: exit `15` naming `--env`. Interactively it still prompts.
- **Unknown options are a parse error.** `flowline <command> --bogus` exits `15` instead of being ignored.

### Added

- **`flowline settings` manages what a solution import can't carry**: environment variable values, connection reference bindings, and the on/off state of cloud flows, classic workflows, business rules, business process flows, actions, plugin steps, main forms and public views.

  - `settings push <target>` — apply a settings file to an environment.
  - `settings pull [target]` — capture one from an environment, merging into an existing file rather than overwriting it, then offering to fill in what it could not capture.
  - `settings state <target> [name]` — turn one component on or off, or read its state.
  - `settings value <target> [name]` — set one environment variable value or connection reference binding, or read either.

  Narrow the component operations with `--type`, or omit the name for a searchable picker. After a change, an interactive run offers to record it in the settings file so it survives the next push. A push warns about what a fresh deploy wouldn't reproduce: a component switched off here with nothing recording that, and a value nothing has set. Secrets are never read on capture. See the [Command Reference](https://github.com/RemyDuijkeren/Flowline/wiki/04-Command-Reference#settings).

- **Main forms and public views are addressed as `table.name`**, under `--type form` and `--type view`. Built for releasing a change that is already deployed: switch the new form on and the old one off in one run. A form change only takes effect once its table is published, so the run publishes it and says so; note that this republishes every pending customization on that table. A view change is live immediately.
- **Business rules are addressed as `table.rule name`.** A rule has no unique name, so its key is its display name, and names like "Set date" say nothing about which table they govern.
- **A settings file can declare forms and views**, in `Forms` and `Views` sections. Unlike every other class, a `pull` never captures them and `push` never reports them as undeclared: they are added one at a time when you switch one and accept the offer to record it. See [Settings](https://github.com/RemyDuijkeren/Flowline/wiki/09-Settings#forms-and-views).
- **`flowline diff` reports what changed between two points in git history**, naming solution components rather than XML files, with no connection, authentication or network. Compare with `diff A B`, `diff A..B` or `diff A...B`; `--write` produces a `CHANGES.md`, and `--exit-code` returns `22` when there was anything to report. It is the git-history counterpart to `drift`.
- **`clone` and `pull` keep the shared `deploymentSettings.json` in step with the solution.** A new environment variable or connection reference gains a key with an empty value, values already filled in survive, and a key whose component left the solution is reported rather than deleted.
- **Long-running commands report their state in the terminal tab** past two seconds, then mark the outcome when they stop. Nothing to configure, and piped or redirected runs are left alone.
- **The export command is now called `pull`**, with `sync` kept as a permanent alias.
- **`scaffold plugins`** joins `scaffold webresources`, and is added to the nearest solution file when one is found.
- **A URL passed to `--env` that isn't in `.flowline` yet gets offered a role to save under**, inferred from the environment type and from role keywords in its host or display name. See [Project Configuration](https://github.com/RemyDuijkeren/Flowline/wiki/02-Project-Configuration).

### Fixed

- **Connection reference changes now show up in `sync` output and `CHANGES.md`.** They live inside `Other/Customizations.xml`, which the change summary skipped, so adding or removing one produced no visible entry.
- **The "a newer Flowline is out" notice now reaches every command**, including `scaffold`, `sln add`, `status`, and any run that stops early.

### Changed

- **Form changes in `sync` and `diff` read as a form, not a flat list**: a section is nested under the tab that holds it, and a deleted form reports only its name.
- **`--env` is optional in standalone `generate`**, targeting the active PAC auth profile's environment as standalone `push` already did.
- **A reachable active PAC auth profile is used without a switch prompt.** The URL match, ambiguity picker and switch prompt still apply when it can't reach the target.
- **`provision --copy` defaults to `minimal` for `dev` and `full` for `test`/`uat`**; pass `--copy full|minimal` to override.
- **A declined `deploy` first-import confirmation exits `17` (`ForceRequired`)** instead of `130`; re-run with `--force first-import`.
- **Every flag that persists to `.flowline` says so in its own `--help` text.**
- **Command help is shorter.** Each description now says what the command does, when to run it, and what changes after, and leaves out why it exists and which PAC primitive it wraps. `flowline --help` reads as a list again rather than a wall.

## [0.18.0] - 2026-08-24

### Added

- **`deploy` registers a new plug-in assembly the target is missing**: when you add an assembly to a plug-in package that the target already has, `deploy` registers it before importing, so the assembly and any steps bound to it work on the first deploy. Runs automatically against unmanaged targets, no flag needed. On a managed target it names the assembly and the step to take instead.

- **`deploy` verifies plug-in package assemblies actually registered**: after import it compares each package's `.nupkg` content against what Dataverse registered, names any assembly with no record or no plugin types, and exits `AssemblyNotRegistered` (21). A check it couldn't complete exits `Inconclusive` (19) instead of a false clean pass. Read-only: the fix is a manually created record. `push` now warns when it self-registers a missing package assembly, since that fix doesn't travel to the next target.

- **`generate --generator ebg`**: Daryl LaBar's Early Bound Generator V2 as a fourth generator, run in-process so `pac` is never invoked. Namespace, output folder, service context name and filters come from your solution as with the other generators; a `builderSettings.json` at the project root fills in the rest. `pac` stays the default.

- **`deploy` and `drift` run against a pre-built zip with no project**: `--path <zip>` now works in a folder holding nothing but the artifact, with no `.flowline` and no Git repo, so a CI job that only downloaded an artifact can deploy or inspect it. Solution name and managed flag come from the zip's manifest. Inside a project, `--path` behaves exactly as before.

- **`drift --path <zip>`**: compares a pre-built zip against a target instead of your checkout, read-only. Orphan verdicts read as unresolved, since an artifact has no history.

- **Standalone runs report themselves in the log**: `deploy`, `drift`, `push` and `generate` now record the invocation in standalone mode as they already did in project mode.

### Changed

- **`--force` is validated in standalone `push` and `generate`** (breaking): an unrecognised specifier now stops the run and lists the valid ones, instead of being silently ignored.

- **A `.flowline` governs its whole subtree** (breaking): `push --pluginFile`/`--webresources` is refused from any folder beneath a Flowline project, not only the project root.

- **`generate` from a subfolder runs in project mode** (breaking): it belongs to the enclosing project, so it resolves the configured solution and DEV URL, can fail on those, and can save settings back to `.flowline`.

- **Project resolution stops at the repository root**: a `.flowline` in a parent directory can no longer put every repository beneath it into project mode.

### Fixed

- **Orphan cleanup no longer deletes a plug-in package over an assembly missing from the manifest**: an assembly Dataverse never registered read as removed from source, and the whole package — every other assembly, plugin type and step — was deleted on the next deploy, with no `--force`. Package content now decides, not the manifest. A package genuinely dropped from source still deletes. When package content can't be verified, no package is deleted that run.

- **`generate --output` is saved to `.flowline`**: passing it used to suppress the config write entirely, discarding the generator, namespace and other resolved settings along with it. Note this makes the flag sticky: one `generate --output ./scratch` redirects every later bare `generate`.

- **Flowline recognises a Git repo it is working inside**: the check only looked for `.git` as a folder in the project folder, so it failed in a linked worktree or submodule, and for a project in a subfolder of its repository.

## [0.17.0] - 2026-08-16

### Added

- **`flowline scaffold webresources`** (aliased `new`): writes the WebResources project template locally, with no Dataverse call, no authentication and no network. It finds the solution file by walking up to the nearest `.flowline` or `.git` and adds the project to it; without one, the template lands alone under a generic `WebResources.csproj`. `--output <path>` sets where it is written, `--name <name>` names the project folder and its `.csproj`. Nothing is ever overwritten: a blocked write exits with the new code **20** (`WriteTargetOccupied`). `clone` and `init` now leave a stand-alone scaffold's folder alone instead of rewriting its templates.

- **`drift` and `deploy` say where each orphan came from**: every orphan carries a verdict read from your git history, either removed from source (naming the commit, author, date and subject line), never in source, or unresolved when the lookup could not answer. Nothing about what Flowline deletes changed.

- **Flowline tells you when a newer version is published**: interactive runs ask NuGet at most once a day and print the available version, the one you are on, and the install command. Unattended runs skip the check and make no network call. Flowline never updates itself.

- **`push` warns which components still depend on a web resource** before deleting or unlinking it, naming each dependent by record name or object id. Informational only: it never blocks the operation or changes the exit code.

- **`deploy` checks the target for missing components before importing**: Dataverse stops at the first unresolvable dependency, so the new gate reports all of them in one pass, with the solution that owns each, before anything is written. Skip it with `--skip-component-check`.

### Changed

- **`flowline sln add` finds the solution file from where you are standing**: it now walks up, bounded by the nearest `.flowline` or `.git`. `scaffold` uses the same rule from the same code.

- **`push` no longer overwrites a web resource another solution owns** (breaking): it refuses and names the file, the logical name and the owning solution, reporting every offending file in one pass. A resource belonging to no other solution is still adopted.

- **`// flowline:depends` also means "I don't own this"**: a foreign-owned resource declared as a dependency is skipped rather than blocking the push, and the skip warns to remove the now-unused local file.

- **The orphan report says who removes what on a managed deploy**: entries read "removed by the managed upgrade" instead of "would delete", since a Dataverse Upgrade removes the dropped components and Flowline deletes nothing on that path. Unmanaged deploys and `drift` are unchanged.

- **Verbose web resource snapshot trees print side by side**, Local on the left and Dataverse on the right.

### Removed

- **`push --scope formevents`** (breaking): use `--scope webresources`, which already ran form event registration.

### Fixed

- **`push --no-build` no longer pushes a stale plugin package and calls it a success**: it compares the assembly inside the package against the one on disk and stops with `ValidationFailed`, naming the two ways out.

- **`push` no longer re-uploads an unchanged plugin package**: change detection hashed the container NuGet rewrites on every pack, so it now hashes the `lib/` payload Dataverse consumes. The first push after upgrading re-uploads once, then settles.

- **A managed deploy no longer fails right before the import**: the pre-import unpack now matches the solution's managed setting instead of defaulting to Unmanaged.

- **A Dataverse request timeout now exits `16` with a one-line report** instead of dumping a stack trace. The timeout is client-side, so the message says the write may have landed.

- **Orphan cleanup no longer looks hung while it works**: one spinner now covers the whole comparison, retitled per phase.

- **The resolved-profile line names the environment it resolved for** when profile resolution falls back to the tenant-wide UNIVERSAL profile, instead of printing that profile's own environment.

- **The web resource plan line counts solution adds and removes**, and says "no changes" when there are none.

- **`push --no-publish` warns whenever nothing publishes**, not only when web resources are out of scope.

- **`[PreImage]` on a `CreateMultiple` step is now rejected**, matching the existing rule for `Create`, and the "entity images are not supported" message is derived from the real allowlist instead of a drifted hardcoded list.

- **Verbose logging no longer prints markup as literal tags.**

## [0.16.0] - 2026-08-07

### Added

- **A JavaScript starter in the scaffolded WebResources project**: `src/example-js.js` sits beside `src/example.ts`, so a project that doesn't want TypeScript has something to rename. Rollup, ESLint, and `tsconfig.json` already handled `.js` entry points — only the example was missing.

### Changed

- **Default form-event handler names are now event-first** (breaking): `on<Attribute>Change` becomes `onChange<Attribute>`, `on<TabName>TabStateChange` becomes `tabStateChange<TabName>`, and `on<ControlName>ReadyStateComplete` becomes `onReadyStateComplete<ControlName>`. `onload`/`onsave` are unchanged. Rename the exported function, or pin the old name explicitly in the annotation — the first `push` after renaming replaces each affected registration rather than updating it in place.

### Fixed

- **A plugin test project is no longer pushed as a second plugin project**: a `.Tests` project targeting .NET Framework passed every discovery check, so the assembly under test was pushed twice — the second time as a bare `.dll` even where the first was a `.nupkg`. Any project referencing `Microsoft.NET.Test.Sdk` is now skipped before it is built.

- **`generate` no longer derives its namespace from a test project**: with test projects out of discovery, a `Plugins.Tests`/`Plugins` layout now derives from the real plugin project. Set `Solution.Generate.Namespace` in `.flowline` to pin it explicitly.

- **A `.flowline` that can't be read or written now fails the command**: a read error was swallowed and a save error printed a stack trace while the run carried on. Both now exit with a config error naming the file.

- **`DATAVERSE_CONTEXT.md` no longer renders every form twice on managed projects**: a `--packagetype Both` unpack writes a `{guid}_managed.xml` twin beside each form, and the generator read both. Managed twins are now skipped for forms and views.

- **Form sections in `DATAVERSE_CONTEXT.md` no longer list hidden or deleted fields**: hidden cells (`visible="false"`) and cells this solution takes off the form (`solutionaction="Removed"`) are skipped, and a field appearing twice in one section is listed once.

- **1:N relationship tables in `DATAVERSE_CONTEXT.md` are no longer empty**: the generator read element names that `pac` does not write, so every row rendered blank and mislabelled `ManyToManyRelationship`. It now reads the real unpack format.

## [0.15.0] - 2026-08-03

### Added

- **`flowline init [name]`**: creates a publisher and an empty unmanaged solution in DEV, then scaffolds the repo around it — the greenfield counterpart to `clone`. `--dev <url>` picks the environment, `--publisher-prefix <prefix>` the publisher; omit either and Flowline prompts, or fails naming the flag with no TTY. `--display-name` and `--publisher-name` override the names derived from `<name>` and `<prefix>`. Runs against Sandbox and Developer environments only.

- **`flowline clone` with no solution name is now interactive**: pick an environment, then pick one of its unmanaged solutions. Managed ones are hidden with a count, and the environment's `Default` solution is never listed. Clone only adopts — an environment with nothing to adopt points you at `flowline init`.

- **`deploy --force delete-orphans`**: delete orphaned components that `deploy` otherwise only reports. Today that means web resources. `--force all` covers it too.

- **`flowline pull`**: alias for `flowline sync`.

- **Branded `--help`**: logo, version and tagline on `flowline --help`, coloured section headers, and a docs link on every help screen.

### Changed

- **Orphan cleanup is graded per component type.** What `deploy` does with an orphan now depends on how confidently Flowline can identify it:
  - **Deleted automatically** — plugin assemblies, Custom APIs.
  - **Deleted only with `--force delete-orphans`** — web resources.
  - **Reported for you to remove by hand** — bots, connection references, tables, security roles, workflows.

  Anything left in place reads as `detected, not auto-removed` and is counted separately in the deploy summary.

- **`push --pluginFile` documents its `.nupkg` support**: the flag already accepted a NuGet package as well as a `.dll`; only the help text was out of date. `deploy`, `drift` and `sln add` descriptions were tightened too.

### Fixed

- **`deploy` could delete a live plugin assembly as an orphan**, including a freshly imported `.nupkg` package. Assemblies are now matched by name instead of by an id that changes per environment, so genuine orphans are still cleaned and live ones are left alone.

- **`init` didn't record the solution it created**, so the next `push` or `sync` in a fresh project couldn't find one. It's written to `.flowline` now.

- **Ctrl+C at a prompt could hang** instead of cancelling. Prompts now unwind.

- **`init --force config` did nothing.** Running `init` over a `.flowline` that named a different DEV URL told you to pass `--force config`, and passing it failed the same way. It now approves the overwrite.

## [0.14.0] - 2026-07-31

### Added

- **`[CustomApi]` rejects conflicting bindings**: setting both a table (the constructor argument) and `TableCollection` now fails `push` with an error naming both values. A Custom API binds to a single record or to a collection, never both — previously the table silently won and `TableCollection` was discarded, producing a registration that didn't match the source.

### Changed

- **Status messages now lead with a glyph**: every status line is prefixed by a one-character glyph that carries its meaning — `✓` success, `✗` error, `!` warning, `↷` skip (dim), `·` info, `🚀` finish line — and confirmation prompts lead with a cyan `?`. Output now reads by shape, not colour alone. Presentation only; no behavior or exit-code change.

### Fixed

- **`provision` now waits for the environment create and copy to finish**: `pac admin create` and `pac admin copy` ran with `--async`, which returns the moment the operation is triggered — so `provision` looked for the new environment before it existed and failed with "created but not found", and printed "Provisioned!" while the copy was still running. Both now run synchronously: create blocks until the environment exists, and copy raises `--max-async-wait-time` to 8 hours (a copy can run well past pac's 60-minute default). Success now means the operation actually finished, so `clone`/`sync` are safe immediately after. `pac admin create` also passes the required `--type Sandbox`, and a pac failure reads as a clean one-line error instead of a raw stack trace.

- **`provision --allow-overwrite` no longer aborts on a fresh environment's default solution**: the pre-copy guard that refuses to overwrite an unmanaged solution absent from prod flagged the Common Data Services Default Solution — unmanaged and present in every environment, but with an environment-specific unique name, so it never matched prod by name and every provision stopped with "would be permanently lost". The guard now matches a target solution against prod by solution id as well as unique name: the default solutions share a stable id across environments, while genuine user solutions still match by name and stay protected.

- **Adding a plugin project to a `.nupkg` package left it unregistered**: a new plugin-bearing assembly added to an existing plugin package was never registered, and the push failed claiming a timeout. Dataverse registers every such assembly when a package is *created*, but never when one is added to an existing package's content — measured live: the record was still absent 18 minutes later, `pac plugin push` behaves identically, and re-writing the content changes nothing. `push` now creates the record itself when the confirm step expires, writes the package content again so the new assembly's plugin types populate, and reloads its snapshots. It reports what it registered and needs no `--force` — the push has no other way to succeed, and creating a record is additive. When the create is itself rejected, the failure names the assembly and its package and says the content holds an unregistered DLL, instead of blaming a timeout that already expired.

- **Removing a plugin project from a `.nupkg` package broke the push**: dropping an assembly from a plugin package failed with `Unable to delete '<type>' plugintype due to 1 step(s) registered on it`, after the package content write had already committed. Dataverse rejects an update that removes an assembly whose plugin types still carry step registrations, and expects those registrations to be cleared first — which `push` already did for a class removed from a surviving assembly, but not for an assembly that disappeared from the package entirely. It now clears the dropped assembly's images, Custom API parameters and properties, steps and Custom APIs before the content update, leaving the plugin types and the assembly record to the update itself. `--dry-run` previews each assembly that would be added or dropped; `--no-delete` skips the clearing and warns that the update will be rejected rather than deleting behind the flag's back.

- **`push --force delete-orphans` deleted every Custom API under the publisher prefix**: clearing a single orphan plugin assembly deleted *all* Custom APIs (and their request parameters and response properties) whose unique name starts with the solution's publisher prefix — other projects', other repos', regardless of what the orphan actually implemented — and did it silently, since the cascade preview only listed plugin types, steps and images. A snapshot's plugin types, steps and images are scoped to one assembly, but its Custom APIs are resolved prefix-wide; the orphan path deleted the whole list. It now deletes only the Custom APIs bound to that orphan assembly's own plugin types, and the cascade preview lists them like any other child, so deleting a public API surface is never invisible.

- **Orphan detection on the plugin-package path**: a solution whose plugin projects all pack to a `.nupkg` never got an orphan pass at all — the check ran only on the classic assembly path, and the fallback ("deploy's orphan cleanup covers it") does not apply to a development environment, since `deploy` targets a downstream environment and `deploy dev` is rejected outright. Such a solution had no way to see or clear its orphans. `push` now runs the same orphan-assembly and orphan-step passes on the package path. The original reason for skipping them — a multi-assembly package reading its own secondary assemblies as orphans — no longer applies now that the exclusion takes the whole pushed set; the package path additionally unions in its own reflected assembly names, so the guarantee does not depend on the caller.

- **`push --force delete-orphans` on a package-owned orphan assembly**: an orphan assembly that belongs to a plugin package used to have its plugin types, steps and images deleted and *then* fail on the assembly itself — Dataverse refuses a direct `pluginassembly` delete while `packageid` is set — leaving the run at exit 1 with a raw Dataverse fault and the environment half-cleaned. `push` now reads `packageid` with the orphan and deletes the owning package instead, which is the only thing that removes such an assembly. If the package also owns something the run can't account for (an assembly in another solution, or one this push just registered), nothing is deleted — not even the orphan's children — and the warning names the package and says it owns assemblies that aren't orphans. The orphan-*step* pass, which used to sweep up those same steps a few lines later on the "not in this push" rule, now honours that refusal. The `--force delete-orphans` hint and the `--dry-run` cascade lines also tell the truth for these orphans instead of promising a delete that would be refused.

- **`push` no longer fails on a stale `.nupkg` after a version bump**: a rebuild following a version bump could leave the previous package alongside the new one in the build output, and `push` aborted with a "multiple `.nupkg` files" error even without `--no-build`. Stale packages are cleared before the build now, so the push proceeds without manual cleanup.

- **`sync`/`deploy` web-resource drift no longer false-flags when the repo folder isn't named after the solution**: drift detection resolved the unpacked web-resource root from the repo folder name instead of the configured solution name, so any project whose folder differs from its Dataverse solution name — the common case — saw every web resource reported as drift in both directions on a byte-identical tree, and `deploy` then demanded `--force drift`. It now resolves the root from the solution name and drift is detected correctly.

- **`flowline --version` reports the real package version**: prerelease builds printed the 4-part assembly file version (e.g. `0.13.1.0`) instead of the package version (e.g. `0.13.1-alpha.0.2`), so you couldn't tell which build was installed. It now prints the package version.

## [0.13.0] - 2026-07-24

### Removed

- **`PreImageAttribute.Name` / `PostImageAttribute.Name`**: get-only duplicates of `Alias` that nothing read. C# forbids setting a read-only property as a named attribute argument, so they could never be assigned in `[PreImage(...)]`/`[PostImage(...)]`, and the metadata scanner only ever read `Alias`. Dataverse's image `name` field is unaffected — it's still written on every registration, defaulting to `"Pre Image"`/`"Post Image"` and following `Alias` when set. Only breaks code that *read* `.Name` off an attribute instance; substitute `.Alias`, which returns the identical value.
- **`HandlesAttribute.IsCustomMessage`**: never read by anything. It was assigned in the constructor body, and the metadata scanner reads attributes via `CustomAttributeData` (constructor arguments only) — so a ctor-body assignment was never visible to it in the first place. Distinguishing a Custom API message from a built-in one is done by inspecting the constructor argument's type instead, which is unaffected. Only breaks code that *read* `.IsCustomMessage` off an attribute instance.
- **Unused package references**: `Microsoft.Extensions.Logging.Console` (no `AddConsole` anywhere — logging goes through Serilog) and three `PackageVersion` entries pinning nothing (`Microsoft.CrmSdk.CoreAssemblies`, `Microsoft.CodeAnalysis.CSharp`, `Microsoft.CodeAnalysis.Analyzers`). No behavior change.

### Added

- **`deploy --dry-run`**: runs every pre-deploy check — DTAP gate, git-clean, local plugin/web-resource drift, packing, the solution checker gate, and the orphan-cleanup report — plus a labeled environment backup (`flowline-dryrun-...`, distinct from a real deploy's `flowline-deploy-...`), then stops before importing. Never calls `pac solution import`, never runs post-import cleanup, and never publishes a CI artifact-publish signal. The first-import confirmation prompt becomes an informational note instead of a block, since dry-run never performs the irreversible action it guards.
- **Multiple plugin projects per solution**: `push` now discovers plugin projects by reading the solution file and reflecting each candidate's build output for `IPlugin`/`CodeActivity` types, rather than assuming one project named `Plugins` producing an assembly named `Plugins` at `bin/Release/net462/publish/`. Each discovered project registers independently — its own assembly, plugin types, steps, and Custom APIs — in a single `push`. Project names, folder locations, a custom `<AssemblyName>`, and non-standard build output paths all work as long as the solution file references the project. A project whose build output reflects cleanly and bears neither type is skipped; `--verbose` reports what was skipped and why. `PluginPackageMode` remains one setting per solution.

- **`clone` also scaffolds `CLAUDE.md`**: `AGENTS.md` alone isn't picked up by Claude Code, which only auto-loads `CLAUDE.md` — clone now writes a one-line `CLAUDE.md` (`@AGENTS.md`) alongside it so Claude Code loads the same instructions. Skipped if `CLAUDE.md` already exists.
- **`flowline sln add <path>`**: wires a `.cdsproj` into the project's solution file. `dotnet sln add` refuses a `.cdsproj` — and exits 0 while doing it, so a script can't detect the failure ([dotnet/sdk#47638](https://github.com/dotnet/sdk/issues/47638)) — so Flowline writes the entry itself. `clone` already does this for projects it creates; the command exists for the ones it didn't, like a repo migrating off spkl, Daxif, or PACX. Runs standalone: no `.flowline`, no git repo, no PAC login. Works with `.sln` and `.slnx`, finds the solution file in the current directory (matching plain `dotnet sln add`'s own scoping — it does not walk upward), and never converts an existing file. It won't create a solution file — with none in the current directory it exits `3` and points at `dotnet new sln`.

- **Guards the active PAC auth profile before every Dataverse call**: `clone`, `deploy`, `drift`, `generate`, `provision`, `push`, and `sync` now check that PAC CLI's currently active `pac auth` profile actually matches the target environment before doing anything — previously a mismatched profile connected silently as whatever identity `pac` happened to have selected. Interactively, a mismatch shows the active and target profile side by side and prompts to switch (default no); declining, or running non-interactively, fails with a `pac auth select --name/--index ...` remediation message. Pass `--auto-select-auth-profile` to switch automatically without a prompt. `deploy` also guards the DTAP predecessor environment's profile before its own `pac.exe solution-list` probe. `flowline status` reports a profile mismatch too, but only as an advisory note — it never blocks. User-facing text now says "PAC auth profile" throughout, not "PAC profile". **Breaking for CI**: a non-interactive run against an environment whose profile isn't currently active now fails instead of silently connecting as the wrong identity — add `--auto-select-auth-profile` to existing pipelines that switch environments without also switching `pac auth select` first.
- **Two-tier fallback for a web resource file with no recognizable type**: a local file with no extension, or an unrecognized one, used to leave `push`/`sync` unable to determine its Dataverse `webresourcetype` at all. Tier 1 resolves it from an existing Dataverse record — checking this solution's own records first, then any other solution's, since a match there means the file is really an update to a record this solution doesn't own. Tier 2 falls back to sniffing the file's own bytes: magic-byte checks for PNG/JPG/GIF/ICO, and for text files a schema/doctype/syntax check for RESX, HTML, and JavaScript — only signals at 90%+ confidence count, so the weaker SVG/XML/CSS heuristics stay disabled. A file neither tier can resolve still fails the push, now with a clear "metadata lookup and content sniffing were both tried and neither resolved a type" message instead of a generic error.

### Changed

- **`clone` scaffolds a `.slnx` by default**: the .NET 10 default format, replacing the classic `.sln`. Flowline previously opted out on the assumption that a `.slnx` can't hold a `.cdsproj` — it can (verified on SDK 10.0.302: `dotnet sln list` enumerates the entry and `dotnet build` runs SolutionPackager through to the zip). Only `dotnet sln add` refuses a `.cdsproj`, and Flowline writes that entry itself now. Existing projects are untouched — Flowline reads both formats and never converts one. A project that already has a `.sln` keeps it — clone writes into whatever solution file is there, and only creates one when there is none.

- **Exactly one Dataverse solution per project, always at the root (BREAKING CHANGE!)**: Flowline no longer supports multiple solutions in one project. `.flowline`'s `Solutions` array collapses to a single `Solution` object (plus a required `SchemaVersion`); `deploy`, `sync`, and `drift` drop their solution-name selector entirely, and `push`/`generate`'s selector now validates against the configured solution instead of picking among several. An old multi-solution `.flowline` fails fast on load, naming the fix: delete the project's config and its `solutions/<Name>/` folder, then `flowline clone <solution>` again — there's no auto-migration. Alongside this, the `Solution/`, `Plugins/`, and `WebResources/` projects are now located by reading the `.slnx`/`.sln` file itself instead of assuming fixed folder names — renaming or moving any of them no longer breaks `clone`/`push`/`sync`/`deploy`, and `clone` now recognizes a project that's already registered even if it moved. A project with no WebResources project is no longer a hard error: `push`, `sync`, and `deploy` now warn and skip the web-resource side instead of blocking (a genuine ambiguous match between two candidate projects still fails). A PowerApps Component Framework project sitting alongside the real WebResources project is no longer misdetected as it.

- **`push` no longer requires a plugin project on a WebResources-only solution**: under the default scope, zero discovered plugin projects is a valid, common case — it only failed with "No plugin project found" when the user explicitly asked for one via `--scope plugins`/`--scope assemblyonly`.

### Fixed

- **`push` refuses to guess a project out of discovery**: the discovered project set also decides what the orphan sweeps treat as having local source, so a project silently dropped from discovery had its live assembly, steps, and Custom APIs deleted — and the Custom API sweep isn't gated by `--force`. Dropping is now allowed only when it's certain. A project whose build output reflects cleanly and carries no `IPlugin`/`CodeActivity` type is still skipped silently (the common case: WebResources, test projects, shared libraries). A project Flowline *couldn't* classify fails the push instead, naming the project: when no assembly in its output could be reflected at all (usually `Microsoft.Xrm.Sdk.dll` isn't copy-local, which hides a real plugin project's base types), or when `--no-build` left nothing in `bin/Release` to reflect. The cheap csproj-text pre-filter now defers to reflection whenever it can't be confident — a `ProjectReference` or a `Directory.Build.props` above the project means the SDK reference may never appear in the csproj itself. Standalone mode (`--pluginFile`) runs no discovery and is unaffected.

- **`push` only deletes a Custom API it can prove is its own**: the Custom API sweep treated "this API's plugin type isn't one I recognise" as "this API is orphaned" and deleted it as part of the normal plan, no `--force delete-orphans` involved. Two things made that wrong. A Custom API *references* a plugin type as its implementation (`customapi.plugintypeid` points down), unlike a step, which is *owned by* its type — so losing an implementation doesn't orphan the contract. And a Custom API has no assembly-shaped handle, so Flowline can only find them publisher-wide: the sweep's input was every Custom API the publisher ever created, including other projects' and other repos'. A Custom API is public API surface with external callers, so the bar to delete one is now higher than for a step, not lower.

  What changes: an API whose plugin type belongs to this push and is no longer declared in source is still deleted on a normal push — unchanged. An API whose plugin type isn't one this push owns is **never** deleted, with or without `--force`; `--verbose` says why it was left. An API with no `plugintypeid` at all — which may be a contract waiting for an implementation — now needs `--force delete-orphans`, the same gate the orphan assembly and step sweeps use. This supersedes the earlier fix that protected a sibling project's Custom APIs by feeding every pushed project's plugin type ids into the planner; that widening is removed, since under positive attribution there is no "unknown" bucket to shrink. Single-project and standalone pushes see the same protection.

- **`push` now protects sibling projects on the plugin-package (`.nupkg`) path too**: the package push path had its own unlinked-Custom-API sweep that didn't get the sibling-assembly protection the classic `.dll` path above already has, so a `.nupkg` project pushed alongside a `.dll` project in the same command could delete the `.dll` project's Custom APIs as unowned orphans — ungated by `--force`. The package path now feeds sibling plugin-type ids into the sweep the same way, and reflects once at prepare time so a multi-assembly package's non-primary assemblies are visible to it.
- **`push` rejects a raw assembly already registered as part of a plugin package**: pushing a `.dll` directly (`--scope assemblyonly`) when Dataverse already has it registered under a `PluginPackage` used to silently override the package-owned assembly. It now fails with a clear message to push the `.nupkg` instead — automated migration isn't supported. The same push also detects a secondary DLL in a multi-assembly package that's already registered classic (non-package) in Dataverse, and fails with a clear message instead of the earlier confusing failure at content-write time.

- **Orphan cleanup no longer misclassifies a reconciled Role as orphaned**: Role was the only orphan-detected type still matched purely by the raw id declared in Solution.xml. Dataverse reconciles security roles by name on import when a role of that name already exists in the target, so a role synced from one environment could carry a different live id in another — the raw id-match alone would then report a still-assigned role as removable. Role is now also resolved live by name (its local `Roles/<name>.xml` file name), the same way WebResource/Entity/OptionSet already are, in addition to the existing id-match.

- **`push` no longer prints a raw stack trace for a bad `[CustomApi]`/`[Step]`/etc. attribute**: every validation error `PluginTypeMetadataScanner` raises while reading a plugin assembly (invalid `[CustomApi(UniqueName = ...)]` format, a bad secondary table, and about 20 other checks) used a plain `InvalidOperationException`, which `Program.cs`'s global handler doesn't recognize — it fell through to a full raw exception dump instead of a clean `Error: ...` line. Both places that analyze a plugin assembly (`push`'s normal and `--scope assemblyonly` paths) now catch that exception and rewrap it as a `FlowlineException`, so any misconfigured attribute reads as a one-line validation error like every other rejected push.

- **Connects via the Windows account broker (WAM) for PAC's "OperatingSystem"-type profiles**: PAC CLI 2.9+ defaults a new profile to storing its refresh token in the Windows account broker rather than PAC's own file-based token cache, which Flowline read exclusively — those profiles failed with a session-expired error even though `pac` itself still worked. Flowline now tries the WAM broker first on Windows, then the OS account, then falls back to the file cache.
- **No longer connects using a sample/tutorial Azure AD app id**: Flowline used Microsoft's own "Dynamics 365 Example Client Application" sample app id, which lacks admin consent in most tenants and could fail with `AADSTS90072` even though `pac`'s own calls worked. It now uses PAC CLI's real registered app id.
- **Picks the cached sign-in by tenant, not by username alone**: the same email cached under more than one tenant — e.g. a stale guest account alongside the real member account — could resolve to the wrong one and fail with `AADSTS90072` ("account doesn't exist in tenant"). The cache lookup now prefers the account whose tenant matches the profile's own, falling back to username-only and then any account.
- **No longer tells users to authenticate against an internal BAP admin URL**: a session-expired error used to suggest `pac auth create --url https://api.bap.microsoft.com`, an internal admin endpoint rather than a real Dataverse environment. Environment lookups now use the target environment's own URL throughout, so the remediation message points at something a user can actually authenticate against.
- **`sync`'s dirty-check no longer ignores changes it can't map to a single component**: files under `Solution/src/Other/` (`Solution.xml`, `Customizations.xml`) have no one-to-one component mapping, so they were excluded from the dirty-tree file count entirely — a change there could silently bypass the safety gate that blocks syncing over uncommitted work. They're now counted toward the total; only the displayed per-file breakdown still depends on whether the path resolves to a component.

- **`drift` no longer false-flags a dotted classic plugin assembly as orphaned**: PAC's solution-unpack strips periods from a classic PluginAssembly's on-disk filename (`Cr07982.LegacyPlugins` unpacks to `Cr07982LegacyPlugins.dll`), while build output keeps the real, dotted name — a raw filename comparison misreported any dotted classic assembly as orphaned, risking its accidental deletion. Drift now resolves the assembly's true name from its companion `.dll.data.xml` metadata before comparing. Nupkg `PluginPackage` exports, which don't strip the dot, and any DLL with no readable metadata are unaffected.
- **`deploy --path` no longer requires a solution file to be present**: it always resolved the solution's package folder from the `.slnx`/`.sln` file even when the deploy source was an already-built zip and didn't need it, so a `--path` deploy from an artifact-only checkout (no solution file in the repo) failed before it started. The solution file is now only resolved on the paths that actually need it (packing, drift, version checks).

## [0.12.0] - 2026-07-17

### Fixed

- **Bare `--managed` no longer crashes `clone`/`sync`**: passing `--managed` with no value threw an unhandled `NullReferenceException` — the option bound to Spectre's optional-value flag syntax without a `[DefaultValue]`, so `IncludeManaged` was left in a state neither command's `.IsSet` check handled. Bare `--managed` now defaults to `true`; `--managed false` and omitting the flag entirely are unaffected.
- **`sync --managed`/`--managed false` on a single-solution project now actually applies**: when no solution name is passed (the common case), `ProjectConfig.GetOrUpdateSolution`'s no-name shortcut returned the resolved solution immediately, skipping the managed-mode conflict check below it — so the requested mode was silently ignored, with no prompt, no `--force config` requirement, and no update. Passing an explicit solution name was unaffected.
- **`sync` now writes `.flowline` back to disk on every run**: a confirmed managed-mode change previously only lived in memory for that invocation — `Config.Save()` was never called, so the change was lost the moment the process exited.
- **`clone` re-syncs an already-cloned solution when it's missing the managed layer**: re-running `clone --managed` on a solution that was previously cloned unmanaged now re-fetches `Package/src/` from Dataverse to pick up the managed layer, instead of silently skipping. Detected by checking for PAC's `*_managed.xml` sibling files on disk — no re-sync (and no extra Dataverse round-trip) when the local source already has what the current mode needs. Fixes a bug where `clone --managed` after an initial unmanaged clone updated `.flowline` but left `Package/src/` unpacked for unmanaged only, causing a later managed `pac solution pack` to fail with a cryptic error. Re-syncing overwrites `Package/src/` — commit local edits there first.
- **Managed/unmanaged status message no longer prints raw C# bool casing**: `Solution X (managed: True) exists` is now `Solution X (managed) exists` / `Solution X (unmanaged) exists`.
- **Log-file pointer now prints on every failing run**: a command that returns a non-zero exit code directly (e.g. a build/pack failure) instead of throwing a `FlowlineException` used to skip the "Log: ..." line entirely, leaving no pointer to the invocation log to debug from.
- **Raw git stderr no longer printed in red for expected-to-fail probe commands**: git-context enrichment (branch/remote detection for invocation logs) and the pre-sync change-summary's `git diff --numstat` probe both hit real, expected non-zero exits on a repo with no commits yet or no upstream configured — output now routes through `--verbose` logging instead of the console's red error styling.

## [0.11.0] - 2026-07-16

### Added

- **`deploy` confirms before a solution's first import to a target**: the first time a solution is imported to an environment that doesn't have it yet, `deploy` asks for confirmation — worded per managed/unmanaged mode, since Flowline can't switch a target's mode back once set. Doesn't fire for `dev` (already rejected by the DTAP gate) or when the solution already exists in the target (the existing, non-bypassable managed/unmanaged mismatch guard covers that case). **Breaking for CI**: a pipeline doing a first-time deploy of a solution to a target now exits `17` unless it already passes `--force first-import` (or `--force all`) — add it to existing non-interactive first-deploy scripts.
- **`deploy` publishes the packed solution zip to CI natively**: on Azure Pipelines, the zip is attached as a build artifact automatically, named `<SolutionName>-<Version>` so the version is visible in the Artifacts tab without changing the underlying zip's own filename; on GitHub Actions, its resolved path is written to the step output `artifact-path-<SolutionName>` for the workflow's own `actions/upload-artifact` step to reference. No new flag, fires regardless of the subsequent import's outcome, and a failure to emit either signal is a warning, never a deploy-blocking error.
- **`[CustomApi(UniqueName = "...")]`**: override a Custom API's unique name with the complete Dataverse name, publisher prefix included — lets a class migrated from another registration tool (spkl, Daxif) adopt an already-live Custom API in place when Flowline's derived name wouldn't match it. The prefix is validated against the live solution's publisher prefix and `push` fails with a clear error on mismatch; two Custom APIs resolving to the same final unique name — derived or explicit — now fail the push instead of silently colliding.
- **`// flowline:onchange` annotation**: bind a web resource function to a specific field's OnChange event, the same way `// flowline:onload`/`onsave` bind to the form's OnLoad/OnSave. Scoped per attribute — two annotations targeting different fields on the same form register and update independently instead of clobbering each other. `push`'s dry-run/verbose change report and the rename-aware diagnostics introduced for onload/onsave in 0.10.0 both cover onchange as well.
- **Tab and IFRAME form events**: form-event annotations now also bind to a Tab's `TabStateChange` event and an IFRAME's `OnReadyStateComplete` event, scoped by tab name or control id the same way onchange is scoped by attribute. IFRAME control ids match prefix-insensitively, so an annotation can use either the bare suffix a maker actually types or the Maker Portal's fully-prefixed `IFRAME_...` control name.
- **`[bulkEdit]` and `[order:N]` annotation modifiers**: append to any `flowline:onload`/`onsave`/`onchange` annotation. `[bulkEdit]` (onload only) toggles the form library's "Enable for bulk edit form" setting. `[order:N]` sets explicit cross-file handler ordering, overriding the default annotation-encounter order — `push` fails if two annotations for the same event/scope claim the same order value. Dataverse's 50-handler-per-event cap is now enforced before any write.
- **Push plugin assemblies packaged as a NuGet package (`PluginPackage`)**: when the Plugins project's build produces a `.nupkg` (e.g. `pac plugin init`'s default project shape), `push` auto-detects it and registers a Dataverse `PluginPackage` instead of a classic assembly — supports multiple plugin-bearing DLLs in one package, each synced independently. Change detection hashes the whole package, so an unchanged package skips the content write and only syncs each assembly's own drifted steps/Custom APIs. Standalone `--pluginFile` now also accepts a `.nupkg` path. New `.flowline` key `PluginPackageMode` (`Auto` default / `Nupkg` / `Dll`) controls the behavior: `Auto` uses a package when the build produced one, else falls back to the classic assembly; `Nupkg` requires a package and fails loudly if the build didn't produce one; `Dll` forces the classic path even when a package exists — the only option for on-premises environments, since Dependent Assemblies packages are cloud-only. Orphan cleanup redirects a package-owned assembly's deletion to its parent package (Dataverse rejects a direct delete on a package-owned assembly) and deletes any Custom API still bound to it first. `push` fails clearly if the build output contains more than one `.nupkg` (a stale package left over from a previous version bump) and self-heals a `.nupkg` that's older than the assembly it was built from (NuGet's incremental Pack step can skip regenerating it) by forcing one full rebuild.
- **Flowline ships as a Claude Code / Codex agent plugin**: adds `flowline` and `flowline-migration` skills plus marketplace catalogs for both ecosystems, so an agent knows how to drive Flowline commands and how to migrate an existing spkl/Daxif/PACX/ALM Accelerator project before a Flowline project even exists. See the README for install instructions.

### Changed

- **Form event handler merge preserves a foreign handler's position**: an out-of-the-box or ISV-authored handler already registered on an event now keeps its original position in the form's handler list instead of always being pushed after Flowline's own handlers — it keeps running exactly where it always ran relative to Flowline-managed handlers.
- **`deploy` no longer accepts `--managed`** (breaking change, no deprecation window): managed/unmanaged mode was already a single project-wide setting read from `.flowline`, decided at `clone`/`sync` time — `deploy --managed` only ever mutated `.flowline` via a confirm prompt, it was never a genuine per-run override. Configure managed/unmanaged exclusively via `clone --managed`/`sync --managed`. `config` is also dropped from `deploy`'s valid `--force` specifiers, since it has no remaining config-write hazard.
- **`deploy`'s artifact-reuse cache now reports its outcome on every run, not just on a hit**: a fresh pack used to print nothing, so a cache miss was indistinguishable from a broken feature. Every non-`--path` deploy now prints the real outcome, naming the reason on a miss (no cached build yet, source changed, unresolvable commit, `--no-cache`, managed-flag mismatch, or a missing artifact file). Projects with Test and/or UAT configured also get a longer "build once, reused across every stage" explanation; on CI the line still reports the real outcome (a self-hosted or persisted-workspace runner can genuinely hit) with a note appended pointing at `--path` for reusing one build across ephemeral per-stage jobs. Cache mechanics are unchanged — this is messaging-only.

### Fixed
### Security

## [0.10.0] - 2026-07-12

### Added

- **Automatic form event registration**: `// flowline:onload`/`// flowline:onsave` annotations in a web resource bind one of its exported functions to a form's OnLoad/OnSave event. `push` registers and keeps in sync the resulting Form Library and Form Event Handler entries in the form's XML — no more manual wiring through the Maker Portal's Configure Event dialog. Function names are matched case-insensitively against the built file's real exports, so a typo or missing function fails the push with a clear error instead of registering a broken reference. Entries `push` created are cleaned up automatically once their annotation or source file is removed; handlers and libraries belonging to other solutions or ISVs are always left untouched, and anything that looks stale but wasn't clearly created by Flowline needs interactive confirmation or `--force` before removal.
- **`push --scope formevents`**: runs form event registration on its own against an already-built `dist/`, without also syncing web resource content. `--dry-run` and `--no-publish` apply to it the same as web resources.
- **Rename-aware diagnostics for form event lookup misses**: when `// flowline:onload`/`onsave` names a form that can no longer be found, `push` now checks three signals — a live form still carrying the annotation's own previously-registered handler fingerprint (strongest), a cached prior resolution for that `(entity, name)` pair (probable), or the sole remaining form on that entity (hedged) — and appends a concrete "update your annotation to: ..." suggestion to the failure message. The push still fails; this never auto-resolves the form, only points at the likely fix.
- **`flowline drift` command**: compares committed source against an arbitrary environment (`prod`, `uat`, `test`, `dev`, or a raw URL) and reports components present there but not declared locally. Read-only — never deletes or modifies anything; always bypasses the solution-info cache so a deleted or renamed target solution can't read as "no drift."
- **Bot and Connection Reference orphan detection**: orphaned Bots and Connection References are now identified via entity-side queries and surfaced in the orphan-cleanup report as manual-removal candidates.
- **Role orphans reported by name**: a Role removed from source now resolves to its display name in the orphan-cleanup report instead of falling through to a generic, verbose-only "unrecognized type" line.
- **Orphan risk tiers in the cleanup report**: automated findings are now grouped by priority — blocks deployment, still running deleted logic, safe to clean up — so the report distinguishes dangerous orphans from hygiene.
- **Verbose preview of unsupported orphan types**: `--verbose` now logs orphan candidates of types Flowline doesn't yet act on, with their resolved type and instance name where possible.
- **`deploy --path <zip>`**: import a pre-built solution artifact directly instead of packing from source. Skips the git-clean and drift checks (they assume the package came from the checked-out `Package/src`), validates the artifact's managed/unmanaged flag against the solution's configured setting, and unpacks the actual imported artifact for post-deploy checks.
- **`deploy` reuses a cached build artifact by default**: a repeat deploy of the same solution skips `pac solution pack` and reuses the last artifact packed for the current source commit (keyed on commit SHA + managed flag). `--no-cache` forces a fresh pack.
- **Unmanaged deploys auto-publish pending changes**: `deploy` now passes `--publish-changes` to `pac solution import` for unmanaged solutions.
- **`deploy` activates plugins and workflows on import**: `pac solution import` now always runs with `--activate-plugins`.
- **`//!`/`/*! ... */` form for `// flowline:depends` annotations**: survives default minifier settings (Terser/esbuild/SWC preserve `!`-prefixed comments) — recommended for WebResources projects with a minification step; prefer the block form `/*! ... */`, since some minifier configs only apply this preservation to block comments, not line comments. The plain `//` form still works.
- **Web resource update reports now say why**: `push`/`sync` output lists the reason for each web resource update (`content`, `displayname`, `dependencies`, or a combination) instead of just the resource name.

### Changed

- **Plugin step/image matching keyed by identity, not name**: `push` now matches an existing step to its assembly-side declaration solely by `(message, table filter, stage, mode)`, and an image solely by `(step, image type)` — `name` is now write-only. Renaming a step (e.g. a multi-`[Handles]` class whose generated name changes) updates in place instead of risking a mismatch. Trade-off: changing a step's **message, table filter, stage, or mode** now always deletes and recreates the step rather than updating it, since those fields are the identity key and can no longer be edited on an existing row.
- **Web resource plan/summary lines now show counts**: "Web resources found (N Dataverse, M local)" and "Web resource plan ready: N creates, M updates, K deletes" replace the previous name-only lines.
- **`--force`/`-f` now requires a value naming the specific hazard being approved** (e.g. `--force delete-orphans`, `--force dirty`, `--force config`, or `--force all`) instead of a bare boolean flag — breaking change, no deprecation window. Bare `--force` is now a parse error on every command. Each command accepts only the specifiers it actually gates; an unrecognized value fails listing the valid ones. See `flowline <command> --help` or the Command Reference wiki for each command's vocabulary.

### Fixed

- **`// flowline:depends` annotations recognized anywhere in the file**: previously the parser stopped scanning at the first non-`//`-comment line, so a bundler-injected banner (e.g. Rollup's `banner` option, used by the default WebResources scaffold) silently dropped every annotation in the built file. Annotations are now found regardless of position.
- **`// flowline:depends` bare filenames now resolve to the Maker Portal's fully-qualified name**: a dependency written as `lib.js` used to be stored as the literal bare filename, which didn't match how the Maker Portal's own dependency editor writes `Library@name`. Flowline now qualifies the bare name against the sibling web resource it matches, warning and leaving it unqualified if the match is ambiguous.
- **Orphan cleanup no longer aborts a deploy on a transient Dataverse fault**: a single failed live query used to abort orphan detection before other component types were even checked, discarding all already-computed findings. Each handler now catches and degrades to its existing "record not found" fallback instead of crashing.
- **`deploy`'s DTAP gate closes a downgrade gap**: it previously only blocked promoting a version the predecessor tier hadn't verified yet; deploying an *older* version than what the predecessor had already verified passed silently. The gate now requires an exact version match between the predecessor tier and the version being promoted.
- **`sync` reports when there's nothing to deploy**: when a sync produces no component changes, the completion message says so directly instead of prompting to commit and tag a no-op.
- **Managed deploy's no-delete report no longer says `(--no-delete active)`**: that text was always shown for managed solutions' preview-only orphan report even though nothing set `--no-delete`. It now distinguishes a first install from a preview of what an upgrade import will remove.
- Subprocess output in verbose mode no longer shows literal `[dim]...[/]` markup instead of dim-colored text.
- WebResources scaffold: the generated ESLint config only linted `.ts` files — `.js` files are now linted too.

### Security

- **Log-file redaction hardened**: email addresses in the per-invocation log are now redacted (new), and email/URL redaction switched from an unsalted hash to a per-install, randomly generated salt (HMAC) — output is no longer correlatable across installs or crackable via a precomputed table.

## [0.9.0] - 2026-07-05

### Added

- **Run commands from any subdirectory**: Flowline walks up from the current directory to find `.flowline` — no need to `cd` back to the project root before running a command.
- **Solution/environment status grid**: `flowline status` renders a solution × environment matrix (Spectre.Console table) with drift detection, dirty-repo indicator, and a legend below the grid — replaces the old nested per-solution output.
- **Deploy Solution Checker gate**: `flowline deploy` runs `pac solution check` before import by default and aborts on failure. Use `--skip-solution-check` to opt out.
- **Deploy pre-import environment backup**: `flowline deploy` takes a `pac admin backup` of the target environment before import, as a safety net ahead of orphan-cleanup deletions. Use `--no-backup` to opt out.
- **`sync --bump none`**: skip version bumping for a sync run.
- **`sync --no-build`**: skip build validation, matching the existing `push --no-build`.
- **`[Step].Description`**: description text is now pushed to the step's description field in Dataverse, visible in the Plugin Registration Tool.
- **`clone` scaffolds a root `.gitignore`**: replaces the previous per-project `.gitignore` files with one at the repo root.
- **Invocation logs enriched with CI, git, and trace context**: each run's structured log now includes CI platform detection, the current git branch, detected tool versions (PAC CLI/dotnet/npm), and a W3C `Activity.TraceId` for correlating log lines within a run.
- **Subprocess output captured to the invocation log**: `dotnet`/`npm`/PAC CLI subprocess output is captured into the structured log file, not just echoed to console, with client secrets, tokens, and URLs redacted before writing.

### Changed

- **`[Step]` and `SecondaryTable` require explicit opt-in for "all tables"**: omitting the table on `[Step]`, or `SecondaryTable` on an Associate/Disassociate step, now fails at push time instead of emitting a warning. Use `[Step("none")]` / `SecondaryTable = "none"` to register on all tables explicitly.
- Dependencies bumped: Serilog, Microsoft.PowerPlatform.Dataverse.Client, Microsoft.Identity.Client.Extensions.Msal, Spectre.Console, Microsoft.Extensions.Logging.Abstractions.
- Progress spinner defaults and sync status messaging streamlined for clearer feedback during `push` and `sync`.
- PAC CLI log prefix relabeled in `dnx`-wrapped subprocess output for clarity.

### Fixed

- `deploy`'s DTAP predecessor-version check now always bypasses the validation cache — prevents promoting against stale cached solution info.
- Solution Checker gate fails closed (blocks the deploy) when `pac solution check`'s summary table can't be parsed, instead of silently passing.
- `status` grid degrades to a dash instead of erroring when a local `Solution.xml` is malformed.

## [0.8.0] - 2026-06-29

### Added

- **`push --no-publish`**: skip `PublishXml` after web resource sync — useful when chaining `push` into a pipeline that handles publish separately.
- **Per-invocation log file**: Flowline writes a structured log file (Serilog) for each run to the Flowline storage path. Console output is tee'd to `ILogger` via a render hook — every command produces a machine-readable trace.
- **Custom API grouping in plugin planner**: custom APIs are grouped and rendered as a tree alongside plugin steps — clearer output when a solution has many registrations.

### Changed

- **`[Handles].On` renamed to `[Handles].Message`**: aligns with the `Message` naming convention used by `[Step]`. Update any plugin class that uses `[Handles(On = "...")]` to `[Handles(Message = "...")]`.
- **Multi-`[Handles]` step names are stage-qualified**: when a plugin class handles multiple messages, the registered step name now includes the stage suffix to ensure uniqueness.

### Fixed

- Orphan plugin assembly deletion no longer blocked by dependent steps — steps are cascade-deleted first.
- `friendlyname` uniqueness validated across namespaces before execution, not mid-run.
- `generate`: user-owned files preserved during temp-swap; deletions scoped to generator-owned files only; empty directories cleaned up after swap.
- `generate`: output path handling corrected for standalone mode; success message formatting improved.
- `generate`: exit codes and error messages corrected for `xrmcontext3` auth failures and general validation errors.
- `provision`: region consistency validated — cross-region environment URL mismatch now fails early with a clear error.
- Sensitive arguments (client secrets, tokens) redacted in verbose subprocess output.

## [0.7.0] - 2026-06-21

### Added

- **AI-native schema context**: `sync` writes `DATAVERSE_CONTEXT.md` — entities, attributes, option sets, forms, views, workflows, and plugin steps extracted from solution XML. Claude Code, Copilot, and Codex load it automatically via `AGENTS.md`.
- **AGENTS.md scaffolding and self-healing**: `clone` creates `AGENTS.md` at the repo root; `sync` keeps it up to date with a pointer to `DATAVERSE_CONTEXT.md`.
- **`generate --output` saved to `.flowline`**: the output path is persisted in the project config and reused on subsequent runs.
- **Deploy orphan cleanup**: `deploy` detects solution components removed since the last import and removes or reports them.
- **DTAP gate on deploy**: `deploy` refuses to promote unless the source environment matches what has been synced — prevents deploying untested configuration drift.
- **Managed/unmanaged type guard on deploy**: pre-flight check blocks deploying a managed solution to an unmanaged target and vice versa.
- **Sync sub-change summaries and `CHANGES.md`**: `sync` drills into attribute, option set, and view column changes — full detail written to `CHANGES.md` after every sync.
- **XrmContext v4 generator** (`--generator xrmcontext`): uses the `xrmcontext` dotnet global tool for early-bound type generation. Supports `--service-context-name`. Binary auto-downloaded and cached via NuGet.
- **Auth: automatic profile selection**: Flowline picks the best PAC auth profile automatically (active profile preferred), shows an interactive picker when ambiguous, and warns when tokens are nearing expiry.
- **Auth: client secret resolution chain**: `--client-secret` flag → environment variable → interactive prompt → fail.
- **`--client-id` and `--client-secret` flags** on `generate` for service-principal auth to XrmContext.
- **Bulk operation messages**: `[Step]` and `[CustomApi]` attributes now accept bulk operation messages (`BulkDetect`, `BulkExport`, etc.).
- **`push --no-build`**: skip the npm/dotnet build and push the existing `dist/` directly. Includes a mass-delete guard when `dist/` is empty.
- **UAT environment**: `deploy uat` promotes to a UAT tier alongside `test` and `prod`.
- **Web resource dependency enrichment**: annotation parser and dependency diffing harden dependency registration. Annotation-referenced web resources are exempted from orphan deletion.
- **Verbatim mode**: web resource folders already carrying the publisher prefix are pushed as-is, without double-prefixing.
- **Typed exit codes**: `Success`, `ConfigInvalid`, `AuthFailed`, `BuildFailed`, `PartialSuccess` — CI pipelines and agents can distinguish failure modes.

### Changed

- Generator name `xrmcontext` (v3) renamed to `xrmcontext3`; `--generator xrmcontext` now targets XrmContext v4.
- `--secret` renamed to `--client-secret` on `generate`.
- Dependencies bumped: CliWrap, Spectre.Console, Microsoft.Extensions.*, Microsoft.Identity.Client.Extensions.Msal, System.Security.Cryptography.Xml.

### Fixed

- GUID-based link-entity alias prefix (`a_<32hex>.fieldname`) stripped from view column names in `DATAVERSE_CONTEXT.md`.
- UTF-8 output encoding set explicitly — prevents logo and spinner corruption in some Windows terminals.
- Deleted plugin step names resolved from git history when generating sync change summaries.
- UTF-8 BOM stripped from solution XML before parsing change summaries.
- CRLF line-ending warning suppressed during sync change summary generation.
- Web resource dependency enrichment hardened; RESX cross-folder matching fixed.
- XrmContext NuGet extraction path corrected — binary lands in the expected `content/XrmContext/` directory.
- XrmContext authentication uses `method:OAuth` for MFA-enforced tenants.
- Orphan cleanup hardened: component ID count limit enforced, unknown components handled gracefully, `PartialSuccess` exit code returned on partial failure.

### Security

- CI workflows: `contents: read` permission scoped explicitly; GitHub Actions pinned to latest versions; `GITHUB_TOKEN` added to NuGet cache cleanup step.

---

## [0.6.0] - 2026-06-05

### Added

- **Scaffolded WebResources project**: `clone` creates a TypeScript + Rollup project under `WebResources/` — wired to `push` from day one.
- **`push --assemblyonly`**: push only the plugin assembly, skipping web resource sync.
- **`push --force`**: force-register a plugin assembly even when the content hash has not changed.
- **Solution version in `status`**: `flowline status` shows the solution version alongside environment and auth info.
- **`generate` standalone mode**: `flowline generate` runs outside a full Flowline project context.

### Changed

- `push --save` renamed to `push --no-delete` — opts out of orphan cleanup.
- `push --dll` renamed to `push --pluginFile`.
- PAC clone/sync output moved into `Package/` subfolder — repo root stays clean.
- `--json` flag removed from commands.

### Fixed

- `Flowline.Attributes` NuGet: `PackagePath` corrected for content files so the source-only package distributes correctly.

---

## [0.5.0] - 2026-05-29

### Added

- **`flowline generate`**: generates early-bound C# types into `Plugins/Models/`. Supports PAC generator (`--generator pac`) and XrmContext v3 (`--generator xrmcontext3`). Output path configurable and persisted in `.flowline`.
- **Sync change summary**: `sync` translates the XML diff into plain language — entities and components added, changed, or removed. Written to `CHANGES.md` after every sync.
- **Pre-sync dirty-tree guard**: `sync` refuses if the working tree has uncommitted changes. `--force` bypasses.
- **Deploy guard**: `deploy` blocks if local changes have not been synced — enforces `push → sync → deploy`. `--force` bypasses.
- **Solution versioning**: `sync --bump` auto-increments the patch version in Dataverse and tags the commit. `--no-tag` skips the git tag.
- **`[Handles]` attribute**: annotate plugin classes that handle multiple messages — no more duplicating `[Step]` for each message.
- **`flowline status`**: shows environment connectivity, auth profile details, Dataverse health, and solution version.
- **No mapping files**: `deploy` packs via `pac solution pack` — `MappingPac.xml` and `MappingBuild.xml` no longer generated or needed.
- **Publisher customization prefix**: fetched from Dataverse and applied automatically for web resource naming.
- **Unmanaged solution guard on `provision`**: `provision` validates the source is an unmanaged solution before copying.

### Changed

- `SecondaryEntityAttribute` renamed to `SecondaryTableAttribute`; migrated into `[Step]` as `SecondaryTable`.
- `MessageName` and `ParameterName` enums removed — use `Message` string constants instead.
- Environment name "Staging" standardized to "Test" throughout.

### Fixed

- R7 false positive in `[Handles]` attribute validation.
- Empty `[Handles]` message now produces a clear validation error.
- Drift checker includes the release folder in orphan assembly detection.
- Unlinked custom APIs cleaned up in verbose tree output.

---

## [0.4.0] - 2026-05-07

### Added

- **Tree-based operation output**: plugin and web resource operations render as a tree — readable for large solutions.
- **Global web resources to solution**: web resources found outside a solution component are added to the solution automatically during sync.

### Fixed

- `FaultException<OrganizationServiceFault>` caught specifically — meaningful error messages instead of generic exceptions.
- Invalid web resource file names reported as errors instead of unhandled exceptions.
- Deprecated Silverlight/XAP files detected and skipped with a warning.

---

## [0.3.0] - 2026-05-05

### Added

- **`[CustomApi]` attribute**: define Dataverse Custom APIs directly in C# — request parameters, response properties, and binding. Registered alongside plugin steps in one pass.
- **`[PreImage]` and `[PostImage]`**: registered in Dataverse automatically.
- **`[RunAs]` on plugin steps**: impersonate a system user during step execution.
- **`DeleteJobOnSuccess`**: auto-delete the async system job on success for async post-operation steps. Defaults to `true`.
- **`push --dry-run`**: shows every registration, update, and deletion Flowline would perform — without touching Dataverse.
- **Hash-based change detection**: plugin assembly updates trigger a Dataverse write only when content has changed.
- **FQN change handling**: `push` handles assembly identity changes (public key token, culture, version) with delete-and-recreate.
- **Standalone `push`**: `push --dll <path>` and `push --webresources` work outside a full project context.
- **Managed solution awareness**: `clone`, `push`, and `sync` detect managed solutions and adapt.
- **Web resource sync**: orphan detection and planning for web resources — resources absent from source are detected and cleaned up.

### Changed

- `[Entity]` attribute renamed to `[Step]` — matches Dataverse terminology.

### Fixed

- Filtering attribute values trimmed and de-duped on load.
- Plugin step registration runs sequentially — prevents `GrantInheritedAccess` race conditions in Dataverse.

---

## [0.2.0] - 2026-04-19

### Added

- **`Flowline.Attributes` NuGet**: source-only package with `[Step]`, `[Filter]`, and `[Image]` for attribute-driven plugin registration. No `spkl.json`, no Plugin Registration Tool.
- **`flowline deploy`**: pack from the repo and import to any target environment.
- **`flowline clone`**: bootstrap an existing Dataverse solution into the repo from a source environment.
- **`flowline provision`**: provision a DEV or TEST environment by copying from production.

### Changed

- Project renamed to **Flowline** and namespaces reorganized.
- `BootstrapCommand`, `StageCommand`, `ReleaseCommand` removed — superseded by `clone` and `deploy`.

---

## [0.1.0] - 2025-06-28

### Added

- Initial Flowline CLI project scaffolding.
- GitHub Actions CI and release workflows.


[Unreleased]: https://github.com/RemyDuijkeren/Flowline/compare/0.22.0...HEAD
[0.22.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.21.0...0.22.0
[0.21.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.20.0...0.21.0
[0.20.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.19.0...0.20.0
[0.19.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.18.0...0.19.0
[0.18.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.17.0...0.18.0
[0.17.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.16.0...0.17.0
[0.16.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.15.0...0.16.0
[0.15.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.14.0...0.15.0
[0.14.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.13.0...0.14.0
[0.13.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.12.0...0.13.0
[0.12.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.11.0...0.12.0
[0.11.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.10.0...0.11.0
[0.10.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.9.0...0.10.0
[0.9.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.8.0...0.9.0
[0.8.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.7.0...0.8.0
[0.7.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.6.0...0.7.0
[0.6.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.5.0...0.6.0
[0.5.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.4.0...0.5.0
[0.4.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.3.0...0.4.0
[0.3.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.2.0...0.3.0
[0.2.0]: https://github.com/RemyDuijkeren/Flowline/compare/0.1.0...0.2.0
[0.1.0]: https://github.com/RemyDuijkeren/Flowline/releases/tag/0.1.0
