---
title: Settings File Follows PAC - Plan
type: feat
date: 2026-12-14
topic: settings-file-follows-pac
artifact_contract: ce-unified-plan/v1
product_contract_source: session-decision
execution: code
---

# Settings File Follows PAC - Plan

## Goal Capsule

- **Objective:** A settings file means the same thing to `flowline settings apply` as it does to `pac solution import --settings-file`. A file that apply accepts, pac accepts, and the reverse except for a component not in the solution (R5), for files without `${NAME}` references or `null` values. pac reads `${NAME}` as literal text (c06) and rejects `null` (c15), so such a file goes to pac only through deploy, which resolves `${NAME}` and leaves `null` entries out of pac's copy first. `${NAME}` and `null` are the only Flowline-only values in the PAC-native sections.
- **Product authority:** This document, for how the PAC-native sections (`EnvironmentVariables`, `ConnectionReferences`) are read, validated and written. Flowline-owned sections (state maps, `ProcessOwner`) are unchanged.
- **Unblocks:** [`2026-09-06-1512-feat-deploy-settings-file-plan.md`](2026-09-06-1512-feat-deploy-settings-file-plan.md). With this in place deploy passes the file to pac with `${NAME}` resolved and `null` entries left out (R12), and nothing else filtered.
- **Open blockers:** None. One deferred question (Dataverse-stored secrets) is in Scope Boundaries.

---

## Product Contract

### Summary

**Product Contract preservation.** Changed 2026-12-16 by session decision of the user: R2 narrowed to a missing key, R7 extended (capture and pull drop entries that left the solution), R12 added (`null` clears a value); AE8 and AE9 added.

Make `settings apply` read the PAC-native sections the way pac does, accept comments the way pac does, and stop `capture` writing anything pac would misread. Where pac's own behaviour is a side effect nobody wants (it creates a stray connection reference for a name not in the solution), Flowline fails instead, before any write.

### Problem Frame

Apply was designed so a file full of blanks is inert: it skips an empty `Value` and an empty `ConnectionId` (`src/Flowline.Core/Configure/ConfigureApplyService.cs:85`, `:100`), and capture writes a `<set-this-secret>` placeholder for a secret it refuses to read (`src/Flowline.Core/Configure/ConfigurePullService.cs:128-135`). pac does neither. Live tests on automatevalue-test with pac 2.12.2 (session 2026-12-13/14) showed:

- pac refuses the file outright when any environment variable has `"Value": ""`, including pac's own `create-settings` output unedited, and including a variable that has a `DefaultValue` (cases c08, c14).
- pac imports `<set-this-secret>` as the real value, silently.
- The same file therefore succeeds with `flowline settings apply` and fails with `pac solution import`. The user's rule: **no surprises between the two.**

### Key Decisions

- **For anything both tools understand, apply behaves like pac.** Session decision by the user. Governs R1-R4.
- **Deviation only where pac's behaviour is an unwanted side effect, and only toward failing earlier.** A connection reference not in the solution makes pac create a stray connection reference outside the solution (c04). Flowline fails instead. Neither deviation changes what lands in Dataverse on a successful run. Governs R5.
- **One addition pac lacks: clearing a value.** `"Value": null` removes the variable's current value so its default applies again. pac has no way to do this and rejects `null` loudly (c15), which is safer than `${NAME}`, which pac stores as literal text. Deploy handles it the way it handles `${NAME}`: pac's copy leaves the entry out, and the apply after the import clears it. Session decision by the user, 2026-12-16. Governs R2, R12.
- **Capture follows pac's `create-settings`: every entry, always.** No Flowline judgement about which entries a user wants. Removing or filling an entry is the user's decision, made in the file and visible in git. Session decision by the user. Governs R7.
- **Comments are allowed, like pac.** Writers rewrite the whole file and say so; git diff shows what was lost. Session decision by the user. Governs R8, R9.

### Requirements

- R1. An environment variable entry with `"Value": ""` is an error in `settings apply`, named per entry, raised before connecting and before any write. Matches pac (c08, c14).
- R2. An environment variable entry with no `Value` key is an error (`ConfigInvalid`, 11). Matches pac (c11). `"Value": null` is not an error: see R12.
- R3. A whitespace-only `Value` such as `" "` is written as given. Matches pac (c16: pac stored a single space). Apply stops treating whitespace as blank.
- R4. A connection reference with `"ConnectionId": ""` is left untouched, as pac does (c09, c19), and apply prints a warning naming it: its current binding is kept, and if it has none it still needs a connection. A warning, not a failure: the exit code is unaffected.
- R5. A declared environment variable or connection reference that isn't in the target's copy of the solution is an error, named per entry, raised before any write. pac rejects the import for a variable (c03) and creates a stray reference for a connection reference (c04); Flowline fails for both.
- R6. The `<set-this-secret>` placeholder is removed. Capture writes `""` for a secret it won't read, as `create-settings` does: it writes `"Value": ""` with `TypeId` `100000005` for every Secret variable, Key Vault or Dataverse-stored (c28). R1 then makes that entry an error until the user fills it (with a `${NAME}` reference) or deletes it. A Dataverse-stored secret can only be deleted, since apply won't write one (Scope Boundaries).
- R7. Capture keeps writing every environment variable and connection reference in the solution, including pac's `DefaultValue`, `Name`, `TypeId`, `Description` and `IsRequired` fields. Existing values in the file still win. An entry whose variable or connection reference is no longer in the solution is dropped, as `create-settings` would not list it; capture and pull name each dropped entry. This replaces today's "kept in the file, not applied" (`src/Flowline/Commands/SettingsCaptureCommand.cs:365`), which R5 would turn into a file apply refuses.
- R8. The settings file reader accepts `//` and `/* */` comments, as pac does (c13). Commented-out entries are ignored.
- R9. Every command that rewrites the file (`capture`, `settings set`, `pull`, and connection reference removal) prints one line saying comments were removed when the file it replaced had comments. They do not refuse.
- R10. Each validation pass lists every offending entry it finds in one message, not the first one only, and names the settings file. The offline pass (R1, R2) runs before connecting, so a file with both kinds of error first reports the R1/R2 entries; the R5 entries show once those are fixed.
- R11. `--dry-run` raises the same errors as a real run.
- R12. `"Value": null` clears the variable: apply deletes its value record in the target, so the default applies. No value record means no change, so a second apply reports nothing. Capture and pull keep a `null` in the file; they never replace it with the live value or `""`. `--dry-run` reports the clear without deleting.

### Acceptance Examples

- AE1. The unedited output of `pac solution create-settings` for a solution with one variable that has a default: `settings apply test` fails before connecting, naming that variable and the file; nothing is written. Covers R1.
- AE2. Same file with the variable's entry deleted: apply succeeds, the variable is untouched and its default stays in effect. Covers R1.
- AE3. A file with `"Value": " "`: apply writes a single space, and a second apply reports no change. Covers R3.
- AE4. A file with an empty `ConnectionId`: apply leaves the binding as it is and prints a warning naming the reference that says the binding is kept, or that it still needs a connection when unbound; exit code is not a failure. Covers R4.
- AE5. A file declaring `flcr_Nope`, which isn't in the solution, plus a valid variable: apply fails before writing anything, naming `flcr_Nope`; the valid variable is not written. Covers R5, R10.
- AE6. A file with a commented-out entry for a variable not in the solution: apply succeeds and ignores it. `capture` on that file rewrites it without the comment and prints that comments were removed. Covers R8, R9.
- AE7. Capture against an environment where a Dataverse-stored secret exists: the entry is written with `"Value": ""`, the existing warning prints, no placeholder appears. Covers R6.
- AE8. A file with an entry for `flcr_Gone`, removed from the solution: capture and pull write the file without it and name `flcr_Gone` as dropped; apply on the result succeeds. Covers R7.
- AE9. A file with `"Value": null` for a variable that has a current value: apply deletes the value, the default applies, a second apply reports no change, and capture afterwards leaves `null` in the file. Covers R12.

### Scope Boundaries

- **Clearing a value is Flowline's, not pac's (R12).** pac has no way to remove an environment variable's current value: `""` is refused, `null` is refused, `" "` stores a space, and a missing entry leaves the value untouched. The only route is deleting the value record (maker portal "Remove from this environment", or a delete on `environmentvariablevalue`), which is what apply does for `null`. A file with `null` given to plain pac fails (c15); through deploy it works.
- **Dataverse-stored secrets stay as they are.** Apply refuses to write a secret whose store isn't Key Vault (`src/Flowline.Core/Configure/ComponentValueWriter.cs:51`). Capture writes them `""` like any secret (R6), so R1 rejects such an entry until the user deletes it, and the next capture adds it back, as `create-settings` would. Whether pac import writes one is not verified. Deferred to [`2026-09-05-1406-feat-configure-secret-resolution-plan.md`](2026-09-05-1406-feat-configure-secret-resolution-plan.md). Until then such an entry with a value is reported skipped, as today.
- **Flowline-owned sections are unchanged.** State maps and `ProcessOwner` keep their current rules.
- **No comment-preserving writer.** Revisit only if users ask. Checked 2026-12-16: `pac solution create-settings` over an existing file drops its comments and its values too. Newtonsoft with comment loading keeps only comments between array entries and loses those inside objects (entry fields, state maps), so it is no fix; the only full one is editing the original text in place. User decision: keep this boundary.
- **No migration for old placeholders.** A file that already holds `<set-this-secret>` keeps it: capture keeps existing values, and nothing rewrites or tests it. Session decision by the user, 2026-12-16. No validation check for the literal text either: deploy passes it to pac, which stores it. Accepted risk, user decision 2026-12-16.

### Dependencies / Assumptions

- Verified on pac 2.12.2 against automatevalue-test, cases c01-c27, plus c28 offline (scratch findings, summarised in Sources). A later pac may change any of these. The plan's tests pin Flowline's behaviour, not pac's.
- `create-settings` works offline from the zip or folder and writes `Value` and `ConnectionId` empty for a solution without current values (c28). A value set through import settings never becomes part of the solution, so pac has nothing to read.
- `create-settings` writes `"Value": ""` and `TypeId` `100000005` for a Secret variable, for both secret stores (c28).
- `DefaultValue` in the file is ignored: pac applies `Value` only and the stored default stays the solution's (c29), and capture and pull reset it from pac's template (`ConfigurePullService.cs:111-114`, `SettingsTemplateService.cs:74-78`). Change a default in the solution, not in the file.
- Not verified: what `create-settings` writes for Data Source variables, and whether a zip that contains a current value gives a filled `Value`.

### Sources / Research

| Case | Input | pac result |
|---|---|---|
| c01/c02 | Value set / changed | exit 0, value written |
| c03 | Variable not in solution | exit 1, whole import rejected |
| c04 | Connection reference not in solution | exit 0, stray connection reference created |
| c05 | ConnectionId a made-up GUID | exit 1, only "An unexpected error occurred."; whole import rejected; the import job data holds ConnectionNotFound naming the id |
| c06 | ConnectionId the literal text `${SVC_CONN}` | exit 1, same as c05, ConnectionNotFound naming `${SVC_CONN}` |
| c08 | `"Value": ""` | exit 1 before import: "Environment variable value can't be an empty string." |
| c09 | Empty ConnectionId, wrong ConnectorId | exit 0, ignored |
| c10 | Empty arrays / missing entry | exit 0, value untouched |
| c11 | `Value` key missing | exit 1, deserialize error |
| c13 | `//` and `/* */` comments | exit 0, commented entries ignored |
| c14 | pac's own `create-settings` output, unedited (has DefaultValue) | exit 1, same as c08 |
| c15 | `"Value": null` | exit 1, deserialize error |
| c16 | `"Value": " "` | exit 0, a single space stored |
| c18 | Valid ConnectionId for an unbound reference, flows off | exit 0, reference bound; existing flows stay off |
| c19 | `"ConnectionId": ""` on a bound reference | exit 0, binding kept |
| c20 | No settings file on a bound reference | exit 0, binding kept |
| c21 | `--async --activate-plugins` with a settings file | exit 0, import ID printed |
| c22 | New flow (deleted beforehand), reference already bound, with settings file, deploy args | exit 0, new flow on |
| c23 | Same as c22 without a settings file | exit 0, new flow on |
| c28 | `create-settings` offline on a zip with a Key Vault and a Dataverse-stored Secret variable | `"Value": ""`, `TypeId` `100000005` for both; `DefaultValue` copied |
| c29 | `DefaultValue` changed in the file, on a new and on an existing definition | exit 0, `Value` applied, stored default unchanged |
| c24-c27 | Never-bound reference, flow on a webhook trigger, import with and without the file | exit 0, flow flagged on in every case; no run fired, so "on" in c22-c27 is the Dataverse flag, not proof the flow runs |

Community reports match c08/c14: [Rajeev Pentyala](https://rajeevpentyala.com/2023/01/05/dataverse-solution-import-error-environment-variable-value-cannot-be-an-empty-string/), [Reshmee Auckloo](https://reshmeeauckloo.com/posts/azuredevops-powerplatform-deployment-alm-settingsfile/). Their fix is to fill every `Value` or set the value in the target's maker portal. Microsoft documents that a default applies only when no current value exists ([environment variables overview](https://learn.microsoft.com/power-apps/maker/data-platform/environmentvariables)) and that a current value left in the solution can stop the settings file from overwriting it ([KA-24298](https://community.powerplatform.com/article/KA-24298)). No documented pac or pipeline step clears a value.

---

## Planning Contract

### Key Technical Decisions

- **KTD1. Validation finishes before the first write.** Offline checks (R1, R2) run where `${NAME}` resolution already runs, before connecting. Inventory checks (R5) run after the inventory is read and before tier 1. Each pass collects every finding, then throws once (R10). Partial writes are what pac avoids by rejecting the whole import, so apply does the same.
- **KTD2. Exit codes.** R1, R2: `ConfigInvalid` (11), the file is wrong. R5: `ValidationFailed` (15), the file doesn't fit this target. Matches how the reader and the reference resolver already split the two (`src/Flowline.Core/Configure/SettingsValueReferences.cs:74-96`).
- **KTD3. Blank means `""`, not whitespace.** Every `IsNullOrWhiteSpace(value)` test on a PAC-native value becomes an empty-string test: tier 1 (`ConfigureApplyService.cs:85`, `:100`), `WouldOverride` (`:252`), gap finding, and the merges that keep an existing file value over the live value or template (`ConfigurePullService.cs:112`, `:166`, `SettingsTemplateService.cs:75`), so a `" "` value survives capture and pull. An explicit `null` counts as a file value in those merges and is kept (R12); today the merge reads it as blank (`ConfigurePullService.cs:111-112`). Names keep their whitespace test.
- **KTD4. Comments via the parser option, detection via a strict re-parse.** The reader parses with comments skipped. A writer that needs to know whether comments were present re-parses the original text with comments disallowed; failure means there were comments. No hand-written comment scanner.
- **KTD5. Secret entries are recognised from the file.** pac's template carries `TypeId`; `100000005` is Secret (c28). Guided fill skips a secret today only because the placeholder is a non-blank value (`src/Flowline.Core/Configure/SettingsFileGaps.cs:56`, remark at `:40-45`). Once capture writes `""`, U3 adds an explicit skip for `TypeId` `100000005` in that loop. A hand-added secret entry with no `TypeId` is still prompted for; accepted.
- **KTD6. A `Value` is read three ways, by one helper.** Missing key, JSON `null`, and a string are different outcomes (R2, R12, R1/R3), but today two readers collapse them: apply's reader turns missing and `null` into `""` (`ConfigureApplyService.cs:294`) and the merge lookup turns both into `null` (`SettingsSectionEntries.cs:42-50`). One shared read in `SettingsSectionEntries` returns which of the three it found; apply, the capture and template merges, guided fill and `WouldOverride` all use it.
- **KTD7. A clear is a value write with no value.** It goes through `ComponentValueWriter` beside update and create, so it keeps the same refusals: a secret Flowline won't write is skipped with the existing message, and the old placeholder check stays until U3 removes it. A value row present: delete it, outcome Applied with detail "cleared". No row: Unchanged. Dry run: Applied "would clear", nothing deleted.
- **KTD8. `null` only means clear on a variable's `Value`.** `"ConnectionId": null` is `ConfigInvalid` (11), named per entry: unbinding a connection reference is not part of R12.

### Risks

- **Breaking change for existing files.** Any committed file with an empty `Value` that applied fine yesterday now fails. That includes the SpotlerAutomate shared `deploymentSettings.json`. Mitigation: R10's message names every entry and the two fixes (fill it, or delete the entry). CHANGELOG under Changed, flagged as breaking.
- **The configure plan's AE1** ("a file pulled and applied straight back changes nothing") no longer holds for a file with empty values: it now fails. This plan supersedes that example for PAC-native sections.

## Implementation Units

Order: U1, then U2 (it adds the KTD6 read the rest use), then U3, U3b and U4 in any order, then U5.

### U1. Reader accepts comments

- **Files:** `src/Flowline.Core/Configure/SettingsFileReader.cs`, `tests/Flowline.Core.Tests/Configure/SettingsFileReaderTests.cs`.
- **Change:** parse with comment skipping (KTD4). Add a has-comments check for writers.
- **Tests:** line and block comments parse; a commented-out entry is absent from the document; a file without comments reports none.

### U2. Strict value validation in apply

- **Files:** `src/Flowline.Core/Configure/ConfigureApplyService.cs`, `src/Flowline/Commands/SettingsApplyCommand.cs`, tests in `tests/Flowline.Core.Tests/Configure/`.
- **Change:** R1, R2, R5, R10, R11, R12 per KTD1-KTD3 and KTD6-KTD8. Add the three-way read to `src/Flowline.Core/Configure/SettingsSectionEntries.cs` and use it in apply's reader (`ConfigureApplyService.cs:279-298`) and in `WouldOverride` (`:242-253`), so `settings set` on a variable the file clears warns that the file would clear it. Empty `ConnectionId` stays a skip, with a warning (R4). Whitespace values are written (R3). `null` deletes the value record through `src/Flowline.Core/Configure/ComponentValueWriter.cs`, which today only updates (`:67`) or creates (`:81`) it.
- **Tests:** AE1, AE2, AE3, AE4, AE5, AE9; dry run raises the same errors and reports "would clear" without deleting; one message lists several entries; a missing `Value` key is 11; `null` with no value row is Unchanged; `null` on a secret Flowline won't write is Skipped; `null` on a variable not in the solution is 15 (R5); `"ConnectionId": null` is 11 (KTD8); `WouldOverride` reports a `null` entry against any written value.

### U3. Remove the placeholder; capture writes pac's shape

- **Files:** `src/Flowline.Core/Configure/ConfigurePullService.cs`, `SettingsTemplateService.cs`, `ComponentValueWriter.cs`, `SettingsFileGaps.cs`, `src/Flowline/Commands/SettingsCaptureCommand.cs`, and the four test files that reference the placeholder.
- **Change:** R6, R7, KTD5. Secret entries written `""`; the capture warning text drops the placeholder mention. Remove the placeholder checks in the writer. Guided fill (`SettingsFileGaps.cs:51-58`) skips a `null` entry: a declared clear is not a gap (R12, KTD6). Change the merges at `ConfigurePullService.cs:112`, `:166` and `SettingsTemplateService.cs:75` to keep a whitespace or `null` file value (KTD3, KTD6); U4 only tests them.
- **Tests:** AE7; a capture merge over pac's template keeps `DefaultValue`, `TypeId`, `IsRequired`; guided fill does not prompt for a Secret entry or a `null` entry.

### U3b. Capture and pull drop entries that left the solution

- **Files:** `src/Flowline.Core/Configure/SettingsSectionEntries.cs` (the carry at `:83`), its callers `ConfigurePullService.cs:89-90` and `SettingsTemplateService.cs:59-60`, `src/Flowline/Commands/SettingsCaptureCommand.cs:364-365`, `src/Flowline/Commands/PullCommand.cs:338`, and the tests that assert the carry (`ConfigurePullServiceTests.cs`, `SettingsTemplateServiceTests.cs`, `SettingsFileMergerTests.cs`, `tests/Flowline.Tests/SettingsTemplateRefreshTests.cs`).
- **Change:** R7. Stop carrying vanished entries and reverse the carry's "Reported, never dropped" remark (`SettingsSectionEntries.cs:77`); keep reporting their names, now as dropped. Capture's warning becomes an info line saying the entry was removed from the file. The vanished list also holds state-section names, which stay carried (`ConfigurePullService.cs:270`), so report the dropped environment variables and connection references separately and keep the "kept in the file, not applied" warning for state entries.
- **Tests:** AE8; a vanished cloud flow entry is still kept and reported as kept.

### U4. Writers report removed comments

- **Files:** `src/Flowline.Core/Configure/SettingsFileReader.cs` (the shared save), its five callers (`SettingsCaptureCommand.cs:317`, `:383`, `SettingsComponentCommands.cs:466`, `PullCommand.cs:305`, `src/Flowline.Core/ConnectionReferences/SettingsEntryRemover.cs:39`), tests.
- **Change:** R9. The shared save detects comments in the file it replaces (KTD4 strict re-parse) and reports it; each caller prints the one info line.
- **Tests:** AE6 writer half; a `" "` value and a `null` value survive a capture merge and a template merge (KTD3, R12).

### U5. Documentation

- **Files:** `../Flowline.wiki/09-Settings.md` (line 42 "An empty `Value` or `ConnectionId` is skipped" and the secrets section), `CHANGELOG.md` (Changed, breaking), `plugin/skills/` sweep for "set-this-secret" and "skipped".
- **Change:** document the rules table below, comments, how to keep a default (delete the entry), and that `DefaultValue` in the file is ignored (change it in the solution). Document `${NAME}` and `null` together as the two Flowline-only values that plain pac misreads, and move the `null` half of the wiki's Planned Features entry "Settings file on deploy, and clearing a value" into `09-Settings.md`.

| Entry | apply / deploy |
|---|---|
| Variable with a value (including `" "`) | Written |
| Variable `""` | Error, file named |
| Variable `Value` missing | Error |
| Variable `null` | Value removed, default applies (deploy leaves it out of pac's copy) |
| Variable not in the file | Untouched |
| Connection reference with an id | Bound |
| Connection reference `""` | Untouched, warning |
| Either kind not in the solution | Error, before any write |
| Commented out | Ignored |

## Verification Contract

- `dotnet test Flowline.slnx`, full suite.
- Release build, live on automatevalue-test only: apply the unedited `create-settings` output (expect exit 11 naming the variable), then the same file with the entry deleted (expect success, no change), then with a comment (expect success), then with `"Value": null` on a variable that has a value (expect the value gone and the default in effect).
- One manual check that `pac solution import --settings-file` accepts every file apply accepts in those runs, except the `null` file, which only deploy passes to pac.

## Definition of Done

- R1-R12 covered by tests; AE1-AE9 pass.
- Wiki, CHANGELOG and plugin skills updated; a literal search for `set-this-secret` over `src/`, `tests/`, `plugin/skills/` and the wiki returns nothing, and the CHANGELOG entry names the removed placeholder.
- CLI messages reviewed against `docs/tone-of-voice.md`.

## Deferred / Open Questions

Review items left for the author. They do not block implementation.

### From 2026-12-16 review

- **R7 says file values win, but DefaultValue never survives capture** — R7 (P2, coherence, confidence 75)

  A reader of R7 expects an edited `DefaultValue` to survive capture, but capture and pull take it from pac's template every time (c29).
  Change: add to R7 that `DefaultValue` always comes from pac's template and an edited one is overwritten.
