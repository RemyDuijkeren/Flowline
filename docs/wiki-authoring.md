# Flowline Wiki — writing instructions

The GitHub Wiki for Flowline is its own repo, checked out in the sibling folder `../Flowline.wiki`.
Everything there is read by **people using Flowline**, not by people working on it.

`AGENTS.md` at the root of this repo is the contributor guide; this file governs the wiki only. It lives
here, not in the wiki repo, because every `.md` file in the wiki repo shows up as a page.

## Audience rule

Write for someone who wants to get work done with the CLI. Before adding a sentence, ask what the
reader does differently for having read it. If the answer is nothing, cut it.

Belongs here:

- What a command does, when to reach for it, what changes after it runs
- Flags, arguments, exit codes
- Concrete examples they can paste
- Manual steps Flowline can't do for them

Does not belong here:

- Internals: class names, service names, file paths in the source, registration order, call flow
- Design rationale, tradeoffs, why an approach was rejected
- Caveats about paths that don't apply to them: what happens when an internal check can't run, what
  Flowline deliberately doesn't write, which cases are unmeasured
- Measurement notes, dates, issue links used as evidence
- Anything phrased as reassurance ("it never blocks", "nothing is written")

Those belong in this repo: `docs/solutions/` for problems and their fixes,
`docs/end-to-end-test-log.md` for live measurements, `CHANGELOG.md` for what shipped.

Length follows the same rule. A behaviour that is automatic and needs no decision from the reader is
usually one or two sentences: what happens, and that there's nothing to pass. Detail earns its place
only where the reader has a choice to make.

## Pages

Files are `NN-Title.md`. The number sets the order in GitHub's page list and is part of the page name,
so it appears in links and URLs. Renaming or renumbering breaks every inbound link and any external
URL, so don't.

The one deliberate exception: `07-Sync.md` was renamed to `07-Pull.md` on 2026-09-09, when `pull`
became the primary command name (`sync` stayed on as an alias until 2026-10-11, then was dropped). Inbound links and prose
across the wiki were updated in the same change.

The second exception: on 2026-10-17 the pages from 09 on were renumbered to insert `09-Settings.md`
after Deploy and move Telemetry from 18 to 13. Links in this wiki and in the source repo (README,
plugin skills, the CLI's telemetry notice) were updated in the same change; URLs in already released
builds and installed plugins still point at the old names.

The third exception: on 2026-12-20 `15-Planned-Features.md` was deleted and the migration pages moved
from 16-19 to 15-18. The PACX page (then 18) was dropped later that day; its overlap is a paragraph in
`Home.md`. Links in this wiki, the README and the migration skill were updated in the same
change. None of these renames is a precedent: the rule above holds for every other change.

Adding a page means: pick the next number, write the file, and add a line to the `## Pages` list in
`Home.md`. A page missing from that list is effectively unpublished.

**There is no `_Sidebar.md`, and don't add one.** Navigation is GitHub's own generated page list,
which sorts by filename — so the number prefix *is* the ordering. A custom sidebar would replace that
list with a hand-maintained one that drifts every time a page is added or renamed. Order a new page
by choosing its number, not by editing a menu.

That list shows every `.md` file in the wiki repo, and GitHub offers no way to exclude one. So the
wiki repo holds pages only: no `AGENTS.md`, `CLAUDE.md`, README or notes. Agent instructions for the
wiki live in this file.

There is no page for planned features. Never document something that isn't released as if it were.

## Page shape

~~~markdown
# Title                          <- H1, once, matches the page name without the number

One or two sentences: what this is and when you'd use it.

```bash
flowline <command> <typical invocation>
```

## Section                       <- H2 for main sections, H3 beneath them
~~~

- Fence shell examples as `bash`, and keep them runnable and copy-pasteable
- Tables for flags, options, exit codes, and comparisons
- `> [!TIP]` and `> [!WARNING]` for things that bite. Sparingly — a page of callouts has none
- Blockquote for a manual procedure the reader has to carry out themselves
- Images go in `images/`

## Links

Wiki links are `[[04-Command-Reference]]`, or `[[08-Deploy#package-assembly-check]]` for a section.

Anchors come from heading text, so **changing a heading breaks every link pointing at it**. Before
editing one, grep the repo for the anchor and update the callers in the same change, or leave the
heading alone.

## Voice

Match the page you're editing. House style across the wiki: second person, present tense,
contractions, short sentences. Say what the tool does, not what it tries to do.

`docs/tone-of-voice.md` defines the voice for CLI output. The same personality applies to
prose here — confident, casual, economical — but the wiki explains, so full sentences and paragraphs
are right where a CLI message would be a fragment.

## Accuracy

Every claim about behaviour is verified against the source in this repo before it's written. Read
the code, don't infer from the command name or from an older wiki page. If you can't confirm
something, leave it out and say so rather than describing what you assume.

When Flowline's user-facing behaviour changes — commands, flags, exit codes, plugin registration, web
resources, project structure — the wiki page changes in the same piece of work, not later.

## Editing

Touch only what the change requires. Don't reflow paragraphs, renumber pages, or restyle sections you
aren't otherwise editing. Prose wraps around 100 characters on newer pages and runs long on older
ones; follow whatever the file you're in already does.

The wiki is its own git repo. Never commit or push to it without being asked.
