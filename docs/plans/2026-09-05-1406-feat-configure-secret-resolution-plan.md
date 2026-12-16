---
title: Settings Value Injection - Plan
type: feat
date: 2026-09-05
topic: configure-secret-resolution
artifact_contract: ce-unified-plan/v1
artifact_readiness: implementation-ready
product_contract_source: ce-brainstorm
execution: code
---

# Settings Value Injection - Plan

## Goal Capsule

- **Objective:** A team commits an environment's settings file without the secrets it needs, and `settings apply` still applies those values, in CI and on a developer's laptop.
- **Means:** A `${NAME}` reference in an environment variable value or connection id, resolved from the process environment, then from a masked prompt at a terminal, before anything is written.
- **Product authority:** This document, for injecting values into the settings file. The settings commands, the file's shape, apply ordering and reporting belong to [`2026-09-05-1332-feat-environment-configure-command-plan.md`](2026-09-05-1332-feat-environment-configure-command-plan.md), shipped as `flowline settings`.
- **Next consumer:** [`2026-09-06-1512-feat-deploy-settings-file-plan.md`](2026-09-06-1512-feat-deploy-settings-file-plan.md) reuses the resolution defined here, and owns the temp file pac needs. pac's output is not masked (deploy plan R8, dropped).
- **Stop conditions:** Stop and ask if resolution would need to write a resolved value to any file.

---

## Product Contract

### Summary

Let an environment variable value or a connection id in the settings file be written as `${NAME}`. `settings apply` resolves every reference before its first write: from the process environment, then, at a terminal, from a masked prompt. A missing value stops the run with exit 15 and writes nothing. `settings capture` and `settings set` never replace a reference with the value it stands for.

### Problem Frame

The settings file holds literal values and is meant to be committed. That is fine for flow state and for most environment variables, and not for the values that carry credentials. Small teams keep secrets in plain-string environment variables because Key Vault setup is disproportionate for them, and that is an accepted practice here. Today the only way to keep such a value out of git is to leave it empty in the file and set it by hand after every apply.

Every CI system and secret manager hands secrets to a process as environment variables: GitHub secrets, Azure DevOps variable groups, the Azure Key Vault pipeline task, `op run`, direnv. Resolving from the environment composes with all of them. The prompt covers the one case the environment does not: a solo developer running `settings apply` from a laptop without exporting anything first.

Flowline already resolves one secret this way: the client secret comes from a flag, then `AZURE_CLIENT_SECRET`, then a masked prompt, and fails with a typed exit code otherwise (`src/Flowline.Core/Dataverse/SecretResolver.cs:19-36`).

<!-- ce-section: work-relationships -->
### How This Work Fits Together

- **The settings commands** (configure plan) — *Depends on* them. This plan changes how a value is supplied, not how it is applied.
- **Deploy with a settings file** ([`2026-09-06-1512`](2026-09-06-1512-feat-deploy-settings-file-plan.md)) — *Depends on* this plan. Deploy hands the PAC-native half to `pac solution import --settings-file`, which reads a file, so it writes resolved values to an owner-only temp file. That belongs to that plan; it does not mask pac's output.

### Key Decisions

- **A reference syntax in the file, not a naming convention.** (session-settled: user-directed — chosen over an ALM4Dataverse-style prefix convention such as `DataverseEnvVar_<schema>`: a syntax lets the file name any variable, and the convention's only gain, a file edit can't redirect which variable is read, matters little to a 1-3 person team.) Governs R1.
- **Any variable name may be referenced.** (session-settled: user-directed — chosen over refusing Flowline's own auth variables and over a required prefix: repository review is the control.) Accepted risk: an edit to the committed file can copy the pipeline's own credential into a Dataverse environment variable. Governs R2.
- **Environment variable first, then a masked prompt at a terminal.** (session-settled: user-directed — chosen over environment variables only and over adding `dotnet user-secrets`: works for CI and for local runs, and stores nothing. User-secrets is plaintext in the user profile and adds storage without adding security; add it later if prompting proves annoying.) Governs R3.
- **The syntax is `${NAME}`, and every other `${...}` is reserved.** (session-settled: user-directed — chosen over `${OS.NAME}` as `pac pages` writes it and over Replace Tokens' `#{NAME}#`: widest familiarity across GitHub and Azure DevOps, a pipeline `envsubst` that runs first gives the same result, and Replace Tokens can turn a missing secret into an empty string that apply then skips silently.) Rejecting unrecognised `${...}` forms now is what lets `${OS.NAME}` or a namespaced source such as `${kv:...}` be added later without changing what an existing file applies. Governs R1, R10.
- **A missing value is exit 15, dry run included.** (session-settled: user-directed — chosen over 11 ConfigInvalid, whose contract sends people to edit the file, and over previewing the rest: a dry run in CI then works as a preflight for missing secrets.) Governs R4, R5.
- **`pull` skips referenced connection ids.** (session-settled: user-directed — chosen over resolving them from the environment without a prompt: pull never touches injected values.) Governs R11.
- **`settings set` warns instead of offering to rewrite a referenced entry.** (session-settled: user-directed — chosen over offering only remove/leave: the file keeps the reference and the operator learns which variable to change.) Governs R8.

### Requirements

**Referencing a value**

- R1. In the settings file, an `EnvironmentVariables[].Value` or `ConnectionReferences[].ConnectionId` may contain one or more `${NAME}` references, alone or inside other text. NAME is a letter or underscore followed by letters, digits or underscores. Nothing else in the file is resolved, and there is no escape for a literal `${`.
- R2. Any variable name resolves; there is no allowlist.
- R10. Any other `${...}` in those two fields, such as `${OS.KEY}`, `${kv:x}` or `${}`, fails the command with exit 11 (ConfigInvalid) naming the entry, before anything is written. A `$` not followed by `{` is literal text.

**Resolving**

- R3. Each NAME resolves from the process environment; if unset or empty and the run is interactive, Flowline asks once with masked input and reuses the answer for every reference to that NAME in the run.
- R4. Every reference resolves before the first write. If any stays unresolved (unset or empty and not interactive, or an empty answer), the command exits 15, names every missing variable and the entry that uses it, and writes nothing.
- R5. `settings apply --dry-run` resolves the same way, prompting included, and fails the same way.

**Keeping values contained**

- R6. A resolved value never reaches an output surface: console, log, dry-run preview, failure messages, verbose output or telemetry. This extends the configure plan's rule that values are reported as changed or unchanged, never by content.
- R7. A resolved value is never written to any file, including the settings file it came from.

**Rewriting the file**

- R8. After `settings set` changes a value whose file entry holds a reference: when the referenced variable is set to the written value, say nothing; otherwise warn that the file reads it from `${NAME}` and the next apply puts it back unless that variable changes. Never offer to replace the reference. `settings set` never prompts for a reference.
- R9. `settings capture` keeps an entry that holds a reference exactly as written.
- R11. `pull`'s connection reference cleanup treats a `ConnectionId` holding a reference as unknown: the file is read as not saying which connection that role binds. It never looks up or prompts for the variable.

### Acceptance Examples

- AE1. A file declares `"Value": "${CRM_API_KEY}"` and `CRM_API_KEY` is set. `settings apply test` sets the variable to that value and prints only that it changed. Covers R1, R3, R6.
- AE2. `"Value": "https://${API_HOST}/v2"` with `API_HOST=api.contoso.com` applies `https://api.contoso.com/v2`. Covers R1.
- AE3. Two references are unset in a CI run. Apply exits 15, names both variables and their entries, and changes nothing, including components whose values resolved. Covers R4.
- AE4. The same file at a terminal prompts once per missing variable, masked, then applies. An empty answer exits 15 with nothing written. Covers R3, R4.
- AE5. `settings capture test` over a file holding `${CRM_API_KEY}` writes the file back with the reference unchanged. Covers R9.
- AE7. A value `${OS.CRM_KEY}` fails with exit 11 naming its entry; nothing is applied. Covers R10.
- AE6. `settings set test cr123_ApiKey --value other` with the file holding `${CRM_API_KEY}` and the variable unset warns about `${CRM_API_KEY}`, offers nothing, and leaves the file untouched. Covers R8.

### Scope Boundaries

Deferred for later:

- `dotnet user-secrets` as a resolution source, if prompting proves annoying in practice.
- Plugin step secure configuration as a settings-file component: written from the file, never read back, because Dataverse never returns it (`CONCEPTS.md:120-121`).
- Native Azure Key Vault resolution. The pipeline Key Vault task and Secret-type Dataverse environment variables already cover it.

Outside this work:

- A `--secret NAME=value` flag: leaks into shell history and the process list.
- A `.env` file: puts the secret inside the working tree.
- Telling a secret apart from an ordinary plain-string value on capture. `settings capture` writes plain-string values verbatim; the operator replaces a secret with a reference before committing.
- The deploy route and its temp file (deploy plan). pac output is not masked.

---

## Planning Contract

Product Contract preservation: changed: narrowed. R1 and R3-R7 keep their intent with resolution narrowed to environment then prompt; old R5 (allowlist) dropped by decision; old R8-R9 (secure configuration) deferred; old R7's temp-file clause moved to the deploy plan; R8-R11 are new (rewrite behaviour, reserved forms, pull evidence). Both former blockers are resolved: capture keeps writing values verbatim (R9 and Scope), and no restriction on readable variables (R2). All user-directed in the 2026-12-12 session.

### Key Technical Decisions

- KTD1. **Resolution runs on a copy of the document, between reading and applying.** The command reads the file, resolves into a copy, and hands the copy to the apply service. The file document is never mutated, so no code path that saves the document can write a resolved value (R7). The apply service, writers and reports stay unchanged and already report values only as changed or unchanged (`src/Flowline/Commands/SettingsApplyCommand.cs:58-61`, R6).
- KTD2. **The resolver is pure and lives in Core.** It takes the document, a variable lookup and an optional prompt callback, and returns the resolved copy or throws exit 15 naming every unresolved variable at once. The command supplies the process environment and, when interactive, a masked prompt, following the shape of the client-secret lookup (`src/Flowline.Core/Dataverse/SecretResolver.cs:19-36`). Core keeps no process launch and no console dependency for this. The deploy plan calls the same resolver.
- KTD3. **The prompt is gathered before any write.** The resolver first collects every distinct unresolved NAME in file order, asks once per name, then substitutes. An empty answer is unresolved. This is what makes R4 hold at a terminal.
- KTD4. **Only the two value fields are scanned.** References are found with one pattern over `Value` and `ConnectionId` of the PAC-native sections, read through the existing pass-through projection (`src/Flowline.Core/Configure/ConfigureApplyService.cs:265`). State sections are booleans and pass-through sections Flowline does not read are copied untouched.
- KTD5. **`settings set` compares against the resolved variable, environment only.** The override check today compares the file's raw text with the written value (`src/Flowline.Core/Configure/ConfigureApplyService.cs:228-255`), so a reference always looks different and the command offers to overwrite it (`src/Flowline/Commands/SettingsComponentCommands.cs:364-389`). For a referenced entry the command resolves from the environment only, with no prompt; equal means silent, anything else is the R8 warning and no offer.
- KTD6. **Capture needs no change, only a pinning test.** Capture and template refresh already keep any non-empty declared value (`src/Flowline.Core/Configure/ConfigurePullService.cs:109-113`, `src/Flowline.Core/Configure/SettingsTemplateService.cs:72`), and a reference is non-empty. A test pins it so a later change can't regress R9.

### High-Level Technical Design

Directional only.

```text
settings apply <env> [--dry-run]
  read file ──> document (as on disk, never mutated)
       │
       ▼
  resolver(document, env lookup, prompt?)          Core, pure
    1. scan EnvironmentVariables[].Value, ConnectionReferences[].ConnectionId for ${NAME}
    2. names = distinct, file order
    3. for each name: env var (non-empty) ─else─> prompt (interactive) ─else─> unresolved
    4. any unresolved ─> exit 15, list names + entries, nothing written
    5. return copy with values substituted
       │
       ▼
  apply service(copy) ──> Dataverse        unchanged; reports changed/unchanged only
```

### Risks

- **A file edit can redirect a value to any variable,** including the pipeline's own client secret (accepted, Key Decisions). The wiki says to review settings-file changes like production config.
- **A pasted secret can land in scrollback or clipboard history** at the prompt; outside Flowline's control.
- **A literal value containing `${X}`** fails as an unset variable. The error names the variable, so nothing is written wrongly.

---

## Implementation Units

### U1. Reference resolver

- **Goal:** Resolve every `${NAME}` in the two value fields into a copy of the document, or fail with exit 15 naming all unresolved variables. Covers R1-R5, R7, R10; KTD2-KTD4.
- **Files:** `src/Flowline.Core/Configure/SettingsValueReferences.cs` (new), `tests/Flowline.Core.Tests/Configure/SettingsValueReferencesTests.cs` (new).
- **Approach:** Pure function over the document with a lookup and an optional prompt callback. Collect distinct names in file order, resolve each once, substitute into a deep copy of the pass-through sections. Unset and empty are both unresolved. The error lists variable and entry (`EnvironmentVariables: cr123_ApiKey`), never a value.
- **Test scenarios:**
  - One reference as the whole value resolves; the original document is unchanged.
  - A reference inside text (`https://${API_HOST}/v2`) and two references in one value resolve.
  - A connection id reference resolves.
  - A value without references, and a value with a bare `$` (`price $5`), pass through unchanged.
  - `${OS.KEY}`, `${kv:x}`, `${}` and an unclosed `${KEY`: exit 11 naming the entry, checked before any variable lookup or prompt.
  - Unset and empty variables: exception with exit 15 listing every missing name and its entries; no value text in the message.
  - Prompt callback: asked once for a name used in two entries; an empty answer is unresolved; not asked for names the environment has.
  - No prompt callback (non-interactive) with an unset name: exit 15.
  - State sections and unknown pass-through sections are copied untouched.

### U2. Apply resolves before writing

- **Goal:** `settings apply`, real and dry run, applies the resolved copy. Covers R3-R7, AE1-AE4; KTD1, KTD3.
- **Files:** `src/Flowline/Commands/SettingsApplyCommand.cs`, `tests/Flowline.Tests/SettingsCommandTests.cs`.
- **Approach:** Move locating, reading and resolving the settings file up to right after role and environment resolution, ahead of the solution-name lookup, the Dataverse connection and the inventory read; today all three run first (`src/Flowline/Commands/SettingsApplyCommand.cs:40-59`). Locating the file needs only the role and the flag, not the solution name. Keep the existing not-found check. The resolver gets the process environment and, only when interactive, a masked prompt naming the variable and the entry that needs it. The apply service then receives the resolved copy, so a missing or malformed reference costs no Dataverse round trip.
- **Test scenarios:**
  - Non-interactive, variable unset: exit 15, no Dataverse call made.
  - Dry run, variable unset, non-interactive: exit 15.
  - Variable set: the apply service receives the resolved value; console output contains no resolved value.
- **Verification:** live `settings apply` on automatevalue-test with one referenced environment variable, once from the environment and once from the prompt.

### U3. `settings set` keeps references

- **Goal:** Never offer to overwrite a reference; warn when the variable doesn't match. Covers R8, AE6; KTD5.
- **Files:** `src/Flowline/Commands/SettingsComponentCommands.cs`, `tests/Flowline.Tests/SettingsComponentCommandTests.cs`.
- **Approach:** Before the override check, if the file's entry for this component contains a reference, resolve it from the environment only. Equal to the written value: return silently. Otherwise print the R8 warning naming `${NAME}` and return without an offer, interactive or not.
- **Test scenarios:**
  - Referenced entry, variable equal to written value: no warning, no offer, file unchanged.
  - Referenced entry, variable unset or different: one warning naming the variable, no prompt, file unchanged.
  - Referenced entry, variable equal to written value, file otherwise silent: the "doesn't mention ... Add it?" offer does not appear either.
  - Literal entry: today's offer behaviour unchanged.

### U4. Capture keeps references

- **Goal:** Pin that capture and template refresh keep a referenced entry byte-for-byte. Covers R9, AE5; KTD6.
- **Files:** `tests/Flowline.Core.Tests/Configure/ConfigurePullServiceTests.cs`, `tests/Flowline.Core.Tests/Configure/SettingsTemplateServiceTests.cs`.
- **Approach:** Tests only, unless one fails.
- **Test scenarios:**
  - Existing file with `${CRM_API_KEY}` on a variable and `${CONN_DV}` on a connection reference: captured file keeps both.

### U6. Pull skips referenced connection ids

- **Goal:** Cleanup never compares a reference as a connection id. Covers R11.
- **Files:** `src/Flowline.Core/ConnectionReferences/SettingsEvidence.cs`, its tests under `tests/Flowline.Core.Tests/`.
- **Approach:** When reading a role file's connection references, skip an entry whose `ConnectionId` contains `${`, the same as a blank id. Reuse U1's reference pattern rather than a second copy.
- **Test scenarios:**
  - A role file with one literal id and one `${CONN_DV}`: evidence holds the literal binding only.

### U5. Documentation

- **Goal:** Users know how to keep secrets out of the file. Test expectation: none -- docs only.
- **Files:** `CHANGELOG.md` (Unreleased, Added), wiki `09-Settings.md` (replace the "Secrets are never read" warning's advice with `${NAME}`, how values are found, exit 15, a GitHub Actions and a local example, the review-the-file note), `04-Command-Reference.md` (exit 15 for `settings apply`), `12-AI-Agents.md` (exit 15 meaning, if not already covered), `plugin/skills/flowline/SKILL.md` if it describes the settings file.
- **Approach:** Read wiki `AGENTS.md` first. Wording per `docs/tone-of-voice.md`.

---

## Verification Contract

- `dotnet build Flowline.slnx`
- `dotnet test tests/Flowline.Core.Tests --filter "FullyQualifiedName~Configure"` and `dotnet test tests/Flowline.Tests --filter "FullyQualifiedName~Settings"` while iterating; full `dotnet test Flowline.slnx` before finishing.
- Release build for user-facing output and exit codes (`-c Release`).
- Live check on automatevalue-test only: apply a file with one referenced environment variable from the environment and from the prompt; confirm with `settings apply --dry-run` that a rerun reports no change.

## Definition of Done

- U1-U5 done with their test scenarios passing.
- No resolved value appears in any test's captured console output.
- Every user-facing message reviewed against `docs/tone-of-voice.md`.
- CHANGELOG and wiki updated.

## Sources / Research

- `src/Flowline.Core/Dataverse/SecretResolver.cs:19-36` — flag, environment, prompt precedent.
- ALM4Dataverse (commit 3b3438a): values only in CI variables and secrets, injected by prefix-named environment variables (`pipelines/scripts/deploy.ps1:175-188`), imported through the SDK with no file.
- [Manage environment-specific values in Power Pages ALM](https://learn.microsoft.com/power-platform/alm/power-pages/environment-specific-values) — `pac pages` deployment profiles use `${OS.Name}`; Microsoft advises keeping secrets out of committed deployment settings files.
- [Terraform CLI environment variables](https://developer.hashicorp.com/terraform/cli/config/environment-variables) — `TF_VAR_name`, prompt for unset variables unless `-input=false`.
- [Docker Compose interpolation](https://docs.docker.com/reference/compose-file/interpolation.md) — `${VAR:?msg}` fails on unset or empty.
- [Safe storage of app secrets in development](https://learn.microsoft.com/aspnet/core/security/app-secrets) — user-secrets unencrypted, development only.
- [1Password secret references](https://developer.1password.com/docs/cli/secret-references) — `op run` resolves into environment variables.
