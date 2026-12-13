# Concepts

Shared domain vocabulary for this project — entities, named processes, and status concepts with project-specific meaning. Seeded with core domain vocabulary, then accretes as ce-compound and ce-compound-refresh process learnings; direct edits are fine. Glossary only, not a spec or catch-all.

## Dataverse Solutions

### Solution component
A membership record that tracks which objects (plugin assemblies, web resources, workflows, custom APIs, and similar) belong to a solution. Each component has an object identifier and a component type that classify what kind of object it references.

### Component dependency
A platform record that tracks when one solution component references another — for example, when a plugin step references a plugin type. Distinct from a [[Solution component]] (which records membership in a solution): removing a component from a solution does not clear its dependency records. Dataverse enforces these records during deletion — the dependency check fires before any cascade runs — so the required component cannot be deleted while any dependent component still holds a reference to it.

### Missing dependency
A component the solution references but does not itself contain, so it must already exist in whatever environment the solution is imported into. Recorded by the source environment at export time in the solution manifest, carrying the component's schema name, display name, and owning solution — and, for first-party components, the application package and version. Survives unpack into [[Unpacked solution source]] and travels back into the [[Packed solution]], which is what makes it answerable without a live export. Distinct from a [[Component dependency]], which is a live platform record rather than a declaration inside a solution file.

### Missing component
A [[Missing dependency]] that the *target* environment turns out not to have. The distinction is the filter: missing dependencies are a property of the solution and are the same everywhere, while missing components are a property of one target and are what actually blocks an import there.

### Orphan component
A solution component present in the Dataverse environment that is absent from the local solution source. Orphans accumulate because unmanaged solution imports are additive — Dataverse never removes components during import.

### Unmanaged solution
A Dataverse solution whose components can be created, modified, and deleted individually in the target environment. Flowline prefers to targets unmanaged solutions, but can also work with managed solutions. Because unmanaged imports are additive, deployed components are never automatically removed — orphan cleanup must run explicitly to remove components deleted from source.
*managed solution (distinct — a locked distributable solution package. See [[Solution import action]] for how Update vs Upgrade determines whether components get removed)*

### Solution import action
Whether a solution import is treated as an **Update** (adds and modifies components, never removes any) or an **Upgrade** (also removes components no longer present in the imported version). Upgrade only applies to managed solutions, and only when a prior version of the same solution already exists in the target — a first-time install has nothing to upgrade from and is always a plain Update. [[Unmanaged solution]] imports are always additive regardless of which action is chosen.

### Packed solution
A solution in its single-archive transport form — what a pack produces, what an import consumes, and what a deploy artifact is. Its manifest sits at the archive root. This is the form that carries the [[Missing dependency]] list, so it is the form a target environment can be asked about without a live export.
*Avoid:* solution zip (ambiguous — a zipped-up [[Unpacked solution source]] tree is also a zip and does not behave the same)

### Unpacked solution source
The same solution exploded into per-component files for source control — what a clone or pull writes and what is committed, diffed, and reviewed. Its manifest is nested under a well-known subfolder rather than sitting at the root, and its per-component files follow the [[Local-source identity shape]] patterns.

The two forms are not interchangeable, and conflating them is a live failure mode: code that reads inside an archive must target the packed layout, because the nested path only exists in source.

### Build-output slot
The place in [[Unpacked solution source]] where a binary that a build produces lives: a plugin assembly under the plugin assemblies folder, a plugin package under the plugin packages folder, or a web resource's content file, each matched by its metadata file rather than by path. In the default model a slot holds the copy `pull` exported and committed; `pack --binaries-from-build` overlays fresh build output on a temporary copy of the slots instead.

### Local-source identity shape
The pattern by which a solution component's identity is recorded in unpacked solution source, used by [[Orphan component]] detection to check whether a live component is still declared locally. Three shapes recur across component types: an id embedded directly in the component's own file and mirrored by `id` in Solution.xml (e.g. Role); a schemaname/uniquename-keyed folder with no GUID anywhere locally (e.g. CustomApi, Bot); and a declaration inline within Customizations.xml's own named section, also with no GUID (e.g. ConnectionReference). A component type is only trusted for removal recommendations once its shape has a verified local-source check with test coverage for both directions — still-declared components suppressed, genuinely-removed components reported.

## Orphan Cleanup

### Orphan handler
A self-contained unit that owns matching, live-querying, and classifying [[Orphan component]] candidates for one family of related component types (e.g. the CustomApi family, or the PluginAssembly/PluginType/Step/StepImage family), grouped where detection logic already overlaps rather than one handler per componenttype. Replaces a single monolithic per-type lookup table approach with independently-addable units.

### Handler status
A maturity level a handler declares about itself, hardcoded in its own code rather than external config. Four rungs, in ascending order of what the handler is trusted to do. **Silent** handlers run full detection and print verbose findings, but are excluded from the actionable report and never act — this lets a handler ship and be field-tested with no action risk before promotion. **Report** handlers surface real findings with a real [[Orphan priority]] verdict, but never delete; the block is policy (human review before removal), not weak detection. **Guarded** handlers delete, but only under explicit `--force delete-orphans` consent. **Auto** handlers delete with no extra gate. A component type with no handler at all falls back to the generic search-all identifier-harvest signal (verbose "possible match" only, never prioritized, never acted on).

### Provenance verdict
Where a reported [[Orphan component]] came from, derived per run from the repository's history of the [[Unpacked solution source]] and reported beside the entry. Three cases, and only these three names are canonical — "unresolved", "never-in-repository" and similar are drift. **Declared** means source once declared the component and a commit removed it; the verdict carries that commit's sha, author, date and subject, and the subject is the stated reason for removal. It says nothing about the environment — only that source no longer declares it. **NeverInSource** means no commit in the reachable history ever declared it, on a checkout complete enough for that absence to be evidence. **Undetermined** means the lookup could not answer: no [[Local-source identity shape]] mapping, a shallow or partial checkout, an unrebasable path, or an ambiguous result. Undetermined is never rendered or treated as NeverInSource — a failed lookup shown as "never yours" would mark a real deletion safe to ignore, which is the inverted-safety failure the verdict exists to prevent. The verdict is reported only: it changes no [[Handler status]], makes no component newly deletable, and moves no exit code. Nothing is cached between runs, so a failed lookup can never harden into an answer.

### Orphan priority
A per-instance risk classification for an [[Orphan component]], independent of the existing Auto/Manual axis. **Prio1** blocks deployment outright (e.g. a plugin assembly update failing because orphaned plugin types still reference it). **Prio2** doesn't block anything but keeps silently executing logic source no longer has (e.g. an Activated workflow or Enabled plugin step still triggering on deleted business logic). **Prio3** is harmless but should eventually be cleaned up. Unlike Auto/Manual (a static property of the component type), priority is decided per instance inside the [[Orphan handler]] that owns the type — a type is only ever capable of a given priority, not fixed to it.

## Change reporting

### Change summary
The structured record of all Dataverse solution component changes between two comparison points in the [[Unpacked solution source]]. Each point is a git ref or the working tree. `flowline pull` produces one for the working tree against the last commit, as a side effect of the export it just ran; `flowline diff` produces one for any two points, at any time and without contacting Dataverse. Surfaced in the terminal as a labelled tree, and written in full to `CHANGES.md` at the project root (`pull` writes it when there are changes, `diff` writes it when you pass `--write`). Groups components by type (Entities, OptionSets, etc.) and annotates each with an added/removed/modified status. When the solution version differs between the two points, the summary states that transition above the groups.

### Sub-change
A change *within* a component — for example, an attribute added to an entity, a column removed from a view, or an option label changed on an option set. Sub-changes are the child entries under their parent component in both the terminal tree and `CHANGES.md`. The terminal caps the number of named sub-changes shown per component; `CHANGES.md` always contains the full list.

## Environments

### Environment role
One of the four named places a Flowline project addresses: `dev`, `test`, `uat`, `prod`. A role is a key in `.flowline` holding one environment URL, and it is the value a command accepts wherever it names an environment, either as a positional target (`deploy prod`) or through `--env`, which names the existing environment the command connects to. `push`, `pull` and `init` accept only `dev`; `provision` accepts only `prod`, the source it copies from; the others accept any role or a URL. A role also fixes the environment type it may point at: `prod` must be a Production environment and every other role must not be, so a command reached by role refuses a mismatch, while a bare URL is taken as given. A value saved under a role that is not a full URL is refused naming its key.

### Role inference
The rule that assigns an [[Environment role]] to a URL that is not yet in `.flowline`, so the URL can be saved under a key without the user naming one. In order: a Production type is `prod` whatever the name says; then a keyword in the URL's host label (`dev`, `develop`, `development`; `test`, `tst`, `testing`, `qa`, `sit`; `uat`, `acc`, `acceptance`, `acceptatie`, `preprod`, `staging`, `stage`, `stg`), matched as a whole hyphen-separated token in any position with trailing digits ignored, last match wins; then the same keywords in the environment's display name; then a Developer type is `dev`. A Sandbox with no keyword hit is not inferred, because Dataverse reports a test or UAT sandbox with the same type as a DEV one. Interactive runs show a picker, with the inferred role pre-selected when there is one; non-interactive runs save an inferred role and print which key was written and why, and fail naming the key to add when nothing could be inferred.

## Run Modes

### Project mode
A command run inside a Flowline project, meaning anywhere under a folder holding a `.flowline` file, which supplies the solution, the environments and the project layout. The nearest `.flowline` up to the repository root governs its whole subtree.

### Stand-alone mode
A command run outside any Flowline project, with every input passed as a flag and nothing read from or written to a `.flowline`. It exists so CI pipelines and teams that only want one step of Flowline can use it without adopting the project layout. A stand-alone push names one [[Push target]] and its pre-built artifact per call, and is refused inside a project rather than guessed at, so the two modes never mix.

## Push

### Push target
One kind of asset `push` builds and syncs into DEV, such as plugin assemblies or web resources, each reachable as its own subcommand with only the options that apply to it. Bare `push` covers every target the project has and skips one it lacks; naming a target the project lacks is an error, because the user asked for nothing else.

## CLI Force Flag

### Force specifier
The required value passed to `--force`/`-f` (e.g. `--force recreate-assembly`) naming exactly which destructive or overwrite hazard to approve on the invoked command. Each command exposes only the specifier values for the hazards it can hit; `all` approves every hazard the invoked command has, including the shared `config` value where present. Bare `--force` with no value is always a parse error — there is no blanket approval by omission.

## Auth

### PAC auth profile
A named record PAC CLI keeps for one way of reaching Dataverse: which identity signs in, which authority and tenant it belongs to, and which environment it points at. Flowline holds no credentials of its own and resolves a profile per target environment rather than asking anyone to sign in again, so a profile is the unit of "who am I when I talk to this environment". A profile is metadata about a sign-in; the access token it stands for lives in the [[PAC token store]], and the two are kept in different places.

Profiles come in kinds. A [[UNIVERSAL profile]] is a user login good for any environment in the tenant; a ServicePrincipal profile carries an application identity for headless use.

### PAC token store
Where PAC keeps the access tokens its profiles stand for. It is whatever secret store the operating system provides rather than one file format everywhere, so which store holds the token, and what identifies it inside that store, both change with the platform. Reading a profile therefore proves nothing about being able to get a token: the profile and the token are two different lookups against two different stores, and a reader has to target the store that platform's PAC actually writes.

A reader that asks the wrong store, or asks the right store by the wrong identity, gets silence rather than an error, and silence is indistinguishable from an expired session. On a machine with no reachable secret store, such as a remote session with no desktop, the store cannot answer at all and a command has to authenticate on its own.

### UNIVERSAL profile
A [[PAC auth profile]] created via browser/user login (`pac auth create` with no `--applicationId`). Records the user's identity; the token it stands for is held in the [[PAC token store]], not in the profile. Can connect to any Dataverse environment the user has access to in their tenant. Multiple UNIVERSAL profiles can coexist — typically one per named environment (`Dev`, `Prod`, etc.) — each pointing to a different URL but using the same underlying user account. Contrast with a ServicePrincipal profile, which stores an application ID and tenant for headless/CI use.

## Code Generation

### Generator
The code generation backend used by `flowline generate` to produce C# model files from Dataverse entity metadata. Three backends are supported: **pac** (Microsoft's modelbuilder via PAC CLI, default), **xrmcontext** (XrmContext v4 dotnet tool, `DefaultAzureCredential` auth, cross-platform), and **xrmcontext3** (Delegate.XrmContext v3 F# exe, connection-string auth, Windows only, bridge). The generator determines the auth flow, output format, and toolchain invoked. Stored in `.flowline` config so subsequent runs don't require re-specifying it.

### Generator-owned file
A file in the generate output folder whose opening lines carry a generator marker: the standard C# `<auto-generated>` comment block or a `GeneratedCode` attribute. Flowline treats generator-owned files as safe to delete and replace on each generate run; files without a marker are user-owned and are preserved across runs.

## Plugin Registration

### Step identity
The tuple of Dataverse field values that is the *sole* lookup key for an existing plugin step, independent of its generated display name: `plugintypeid`, `sdkmessageid`, `sdkmessagefilterid`, `stage`, and `mode`. Stage alone is insufficient because `PostOperation` (value 40) is shared by both synchronous (mode=0) and asynchronous (mode=1) steps — all five fields participate to avoid ambiguous matches. A step whose display name changes (e.g. after a multi-`[Handles]` migration) is still found by this tuple and updated in place rather than deleted and recreated; the name is written on match, never read for identity. Because these same fields disambiguate multiple `[Handles]` registrations on one class, changing the message, table filter, stage, or mode of an already-registered step is treated as a different registration — it recreates the step rather than updating it in place. If the tuple matches more than one existing row (only possible for pre-Flowline history), Flowline checks whether either colliding row has a linked [[Secure Configuration]] — if so it fails immediately, since deleting the wrong one is irrecoverable; otherwise it falls back to a name-based tiebreak, and fails if that is still ambiguous.

### Secure Configuration
A Dataverse record linked to a plugin step that stores secret values passed to the plugin at runtime, never returned on read and excluded from solution export — once deleted, its content cannot be recovered. Flowline never authors or edits Secure Configuration content; it only checks whether a step has one linked as a signal to gate destructive step operations (obsolete-step deletion, ambiguous [[Step identity]] collisions) that would otherwise silently and irreversibly destroy it.

### Custom API ownership inversion
A Custom API and a plugin step both carry a `plugintypeid`, but the reference runs in opposite directions, and conflating the two is the single recurring source of wrong deletions in `push`. A step is **owned by** its plugin type — `sdkmessageprocessingstep.plugintypeid` points *up* at its owner, deleting the type cascades the step away, and the type is assembly-scoped, so "the type is gone" genuinely means "the step is dead". A Custom API **references** a plugin type as its implementation — `customapi.plugintypeid` points *down*, the API is the parent, and it can exist with no `plugintypeid` at all. Losing an implementation therefore does not orphan a contract. Compounding this, a Custom API has no assembly-shaped handle, so Flowline can only query them publisher-wide (`uniquename BeginsWith "<prefix>_"`) — the candidate set always includes other projects' and other repos' APIs. A Custom API is also public API surface with external callers, so the bar for deleting one is higher than for a step. See [[Positive attribution]] for the rule this forces.

### Positive attribution
The rule governing when `push` may delete a Custom API: only when the API's `plugintypeid` is a plugin type the current pass owns *and* source no longer declares that API. Everything else is left alone and reported under `--verbose` — an API implemented by a plugin type outside the push is another project's, and an API with no `plugintypeid` at all may be a contract awaiting an implementation, so it goes behind `--force delete-orphans` like every other unknown. The rule exists because the sweep's input is publisher-wide (see [[Custom API ownership inversion]]), which makes "we don't know whose this is" the normal case rather than the exceptional one. Widening a known-plugin-type-id set to make more APIs look owned is the failure mode this replaces: it treats "we know this is dead" and "we can't tell whose this is" as the same signal. Note the contrast with a [[Orphan component]] sweep over assemblies or steps, which is assembly-scoped and can safely reason about absence.

The same rule governs writes, not only deletes: adopting a [[Global orphan]] is refused unless the
record can be shown to belong to no other solution. Wherever a resource is reachable by more than one
action, the rule has to hold on each of them independently — a guard on the deleting path is not a
guard on the writing one.

## Deploy Pipeline

### Post-deploy service
A pluggable behavior that runs during a deploy's pre-import and post-import phases — for example, orphan-component cleanup. Every registered post-deploy service executes on every deploy (fan-out), unlike a [[Generator]], where exactly one is selected for a run. A post-deploy service may hold its own state between its pre-import and post-import calls; state does not cross the shared interface between services.

### SolutionFileLayout
The resolved view of a project's solution file (`.sln`/`.slnx`) — the solution-file analog of `ProjectConfig` (`.flowline`'s owner). Reads the solution file exactly once per load and exposes every project Flowline resolves from it: the [[Dataverse solution project]], the plugin projects, and the WebResources project. Per-type detection is delegated to focused resolvers it composes rather than owning the rules itself — an exactly-one-`.cdsproj` rule for the Dataverse solution project, a framework-plus-reflection rule for plugins, an elimination-plus-content-signals rule for WebResources — so each rule is stated once and unit-tested without a command. Resolution is lazy per project type and cached, so a command pays only for the validation the projects it actually reads require. A folder with no solution file at all is the one precondition every command but `clone` shares, and is an error rather than a silent fallback.

### Dataverse solution project
The `.cdsproj` project and, under `src/`, the packed and committed mirror of a solution's Dataverse content that `deploy` always packs and imports from — the single artifact of record for what a given deploy actually ships, at every pipeline stage from a first TEST promotion through PROD. Distinct from a project's own local build output (e.g. a web-resources build's output folder): the two are expected to hold equivalent content after a pull, but only the Dataverse solution project's folder is guaranteed to exist and be current on a build agent that never runs the local build step. A [[Post-deploy service]] that needs to inspect "what's actually being deployed" must read from there, never from a separate build artifact.

The name is a role, not a path. `clone` scaffolds it as `Solution/` (it used to be `Package/`), but no command after `clone` composes that name: resolved via [[SolutionFileLayout]], the folder is *wherever the solution file's `.cdsproj` entry points*, so a project that moves it keeps working. Renamed from the legacy "Package folder" vocabulary to Microsoft's own term for the `.cdsproj` project ("Dataverse solution project" — the `pac solution` reference), because the old name collided with a genuinely different thing: a Dataverse **plugin package** (the `pluginpackage` NuGet shape), which shares the word and nothing else.

## Environment Configuration

### Declared configuration
The per-environment state a solution import cannot carry — environment variable values, connection references, flow and classic workflow activation, plugin step enablement — stated in a git-tracked file per environment and reconciled into the environment by `flowline settings apply`. One component can also be changed directly with `flowline settings toggle|set`, which writes the environment and not the file, so the change is deliberate drift the command warns about. It is a *partial* declaration: the components the file names are reconciled and every other component is left untouched, one rule for every component class. The platform already defaults to on — a deploy passes `--activate-plugins`, which activates plug-in steps and classic workflows, and a first-time import activates cloud flows that were on at export — so the file carries what the platform would get wrong, chiefly a component switched off after a deployment that should be on. Distinct from state restoration, which preserves whatever the target already had across an import instead of declaring what it should be; the two can coexist and neither implies the other. Values are literal, so a settings file is as sensitive as the environment it was captured from. Which values are sensitive cannot be inferred from the component type — a plain-string environment variable can carry a secret, while a Secret-type one carries only an Azure Key Vault reference — so secret indirection is planned as a separate capability rather than a rule keyed on type. [[Secure Configuration]] is the one class that can never round-trip: it is never returned on read, so it can be applied but never captured. The file can also declare a **process owner**, the one user or application user every cloud flow and classic workflow should run as in that environment; it is apply-only, never captured, because the owner an environment happens to have is exactly what it declares away.

## Web Resources

### Logical name
The Dataverse-assigned global identifier for a web resource, composed of a publisher prefix and a
forward-slash-separated path (e.g., `av_ext/forms/account.js`). Logical names are globally unique
within the environment. Flowline auto-prefixes local filenames with the solution's publisher prefix
unless the file is inside a folder whose name already starts with a publisher prefix (verbatim mode).

### Global orphan
A local web resource whose [[Logical name]] already exists somewhere in the environment but not in
the solution being pushed. Because logical names are globally unique, the record cannot be created —
it can only be adopted into the solution, or left alone.

Adoption is gated on ownership, not on absence. A global orphan no other non-default solution owns
is adopted freely: that is how a solution first built outside Flowline takes over records that were
created by hand. One another solution owns is refused, because writing to it would overwrite content
that solution maintains and adopting it would leave two solutions layering the same record, where
whichever deploys last silently wins. A [[Dependency annotation]] naming it is the author's
declaration that the reference is deliberate and ownership is not being claimed, which downgrades the
refusal to a skip. Note the direction is the opposite of an [[Orphan component]]: that one is present
in the environment and absent from source, this one is present in source and absent from the
solution. Both apply [[Positive attribution]] — act only on what can be affirmatively shown to be
ours.

### LCID suffix
The four-digit locale code embedded in RESX filenames (e.g., `.1033.resx` for English, `.1041.resx`
for Japanese). Dataverse loads the correct RESX variant at runtime based on the user's language
setting. A bare RESX reference without an LCID suffix (e.g., `av_ext/strings.resx`) is a shorthand
that Flowline expands to all matching LCID variants during dependency enrichment.

### Dependency annotation
A developer-authored declaration in a web resource's source that it depends on another web
resource, read by `flowline push` to register the load-order dependency in Dataverse. Recognized
anywhere in the file — not only before other code — because a build tool may inject unrelated
content ahead of it. A RESX file sharing a base name with a script is linked automatically and
needs no annotation; annotations are for everything else (shared libraries, cross-solution
references, explicit overrides when auto-linking is ambiguous).

### Form Library
A form-level reference to a JavaScript web resource, registered so Dataverse loads the file when the
form opens. Matches Dataverse's own Maker Portal terminology (the "Form libraries" panel, and the
"Library" field in the Configure Event dialog) and the `<Library name=... libraryUniqueId=.../>`
element inside a form's `<formLibraries>` section. Flowline derives a Form Library's
`libraryUniqueId` deterministically from its name rather than storing it, so it can recognize its own
prior writes without a separate tracking file.

### Form Event Handler
A function bound to one of a form's `onLoad`/`onSave`/`onChange` events, registered as a
`<Handler functionName=... libraryName=... handlerUniqueId=.../>` element inside the form's
`<events>` section. Named "Form Event Handler" rather than the Maker Portal's own shorter "Event
Handler" label (the "Handlers" list and "+ Event Handler" button under each event in the Configure
Event dialog) because outside that dialog's own form-scoped context, "Event Handler" alone doesn't
convey it's a form-level concept. `onChange` handlers additionally scope to one table attribute (the
`<event name="onchange" attribute="...">` element's `attribute` value) — a single entry covers every
control on the form bound to that attribute, regardless of layout. Every Form Event Handler
references exactly one [[Form Library]] by name — Flowline only ever manages a Form Event Handler
pointing at its own tracked Form Library; handlers pointing elsewhere (added by other solutions or
ISVs) are left untouched. See [[Event annotation]] for how a developer declares one from source.

### Event annotation
A developer-authored declaration in a web resource's source binding one of its functions to a form's
`onLoad`/`onSave`/`onChange` event, read by `flowline push` to register the [[Form Event Handler]] in
the form's `formxml`. Shape: `// flowline:onload <entity> <form> [Function[(params,...)]]` (and
`flowline:onsave`), or, for attribute-level binding, `// flowline:onchange <entity> <form> <attribute>
[Function[(params,...)]]` — same comment styles and whole-file scanning as the dependency annotation.
Function name is optional (defaults to `onLoad`/`onSave`, or `on<Attribute>Change` for `onchange`) and
matched case-insensitively against the file's real exports. Flowline only ever manages a [[Form Event
Handler]] pointing at its own tracked [[Form Library]] — handlers added by other solutions or ISVs are
left untouched. The form name is matched literally; if the form is later renamed, see [[Rename-resilience
signal]] for what happens to the annotation's binding.

### Rename-resilience signal
A confidence-tiered advisory clue offered when an [[Event annotation]]'s form name no longer resolves
to any live form, appended to the push failure message. None of these signals let the push succeed —
a name-lookup miss always fails, so the annotation still must be corrected by hand; the signal only
makes the failure actionable instead of a bare "not found." Three tiers are tried in order of
confidence, strongest first: a **self-tag** match (the annotation's own handler fingerprint, computed
the same way it originally was, is still present on some other live form — proof that form used to be
this one, regardless of its current name), a **rename cache** hit (a prior push's remembered identity
for this exact entity-and-name pair still exists live, just possibly renamed since), and a **sole
survivor** hedge (exactly one form remains on the entity, offered only as a weak "is this what you
meant?" guess). The first tier to produce a candidate wins; lower tiers are never consulted once a
higher one fires.

### Bulk edit form
A Dataverse feature where a user selects multiple grid rows and edits them in one scaled-down "Edit
(N) records" form; a saved change applies to every selected record at once. Form event handlers
(onload, onsave, onchange, business rules) don't fire by default in this mode, since a script written
for one record's context could misbehave applied simultaneously to N records —
`BehaviorInBulkEditForm="Enabled"` is the per-event opt-in for a handler safe to run there anyway.
Dataverse only honors this attribute on a form's `onload` event.

### Form Event Pipeline
Microsoft's term for how Dataverse executes a form event's registered [[Form Event Handler]]s:
sequentially, in the FormXml list order, with a hard cap of 50 handlers per event. Flowline enforces
both: handler write order follows annotation-encounter order by default, with an optional `[order:N]`
annotation modifier for explicit cross-file sequencing; exceeding the 50-handler cap for one event
fails the push before any Dataverse write.

## Flagged ambiguities

- "Orphan" carries two directions and they are not the same thing — an [[Orphan component]] is in the
  environment and missing from source; a [[Global orphan]] is in source and missing from the solution.
  A sweep written for one is not safe for the other.
- An unused connection reference is not an [[Orphan component]]. It is declared in the solution and
  nothing uses it: no cloud flow, canvas app, agent or other component. An orphan is live in the
  environment and missing from source. `pull` proposes removing unused references; orphan cleanup
  flags orphans.
- A [[PAC auth profile]] and the [[PAC token store]] had been treated as one thing. They are distinct:
  the profile says who and where, the store holds the token, and they live in different places with
  different platform rules. Finding a profile does not mean a token is reachable.
