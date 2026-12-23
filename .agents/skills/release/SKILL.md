---
name: release
description: Cut a Velvet release — close the CHANGELOG, bump the package version, dispatch the UPM workflow, and verify the published release. Use whenever a release, a version bump, or a tag is asked for, and when a published release needs its notes checked or repaired.
---

# Releasing Velvet

The `UPM` workflow does the tagging, the `upm` branch split and the GitHub release. What it cannot
do is decide what the release contains, so the whole job here is getting `CHANGELOG.md` right and
then dispatching.

`Packages/com.velvet.core/CHANGELOG.md` is the single source of truth for the release note — of the
note, and not of what the release is for. A breaking entry is written for the next major and lives on
its own branch until that branch merges, so the set a major was assembled to carry is only partly in
the file. Before closing a major, list the open pull requests adding to `## [Unreleased — breaking]`
and say in the body which the version carries; `breaking_in_flight_check.py` refuses one that names
none of them.
`scripts/release/release_notes.py` turns one version's section into the published body — Highlights, install
instructions, the long-form entries collapsed, the compare link. Where the long-form entries would take
the body past GitHub's limit they are replaced by a link to the section at the tag; CONTRIBUTING.md's
release section owns that rule. Nothing about a release is written twice, and nothing is written
straight into the GitHub release.

The dispatch also refuses a commit the mutation record does not answer, or whose required CI on
`main` did not pass; CONTRIBUTING.md's release section owns that gate and the way past it. Ask it
before closing the version, from a checkout of the commit, since a record still catching up holds the
merge window below open for as long as it takes:

```bash
GITHUB_REPOSITORY=s4k10503/velvet python3 scripts/release/mutation_gate.py --release "$(git rev-parse HEAD)"
```

Run outside the workflow it reads the record and not the CI, which the dispatch reads; it asks GitHub
who wrote each record commit, so `gh` has to be signed in, and it needs the whole history.

## 1. Close the version in the CHANGELOG

Run `python3 scripts/release/compile_changelog.py` before anything else: a fragment is in the file
only once it has folded it in, and CONTRIBUTING.md's release section owns why it comes first.

Write everything into `## [Unreleased]` while it still carries that name: the `### Highlights`
block above its `### Added` / `### Changed` / `### Fixed` headings, and, for a major, the entries
drained out of `## [Unreleased — breaking]`. Rename it to `## [X.Y.Z] - YYYY-MM-DD` last. The order
is not a preference — `changelog_into_closed_version.py` refuses a write into a dated section, and
the rename is what dates it.

`## [Unreleased — breaking]` decides the version rather than following it: what sits there is to
ship in a major and nowhere else. A major drains it as above and leaves the heading standing with
none; a minor or a patch closes only over a section already empty. `scripts/release/published_check.py`
reads both what the pull request does to that section and what it leaves standing, and refuses a
release that gets either wrong. That heading is
never dated and never deleted; `scripts/release/test_release_notes.py` refuses both.
CONTRIBUTING.md's release section owns which entry goes where.

**Highlights is what the release note leads with, and the release fails without it.** Five to nine
bullets, one short paragraph each, ordered by what a user notices first — a fix for something that
was silently broken outranks a new utility. A major leads its last bullet with `**Breaking:**` and
lists in it every API change a caller has to edit around, the definition of breaking that
CONTRIBUTING.md's release section owns, and `scripts/release/test_release_notes.py` refuses a major without that bullet and
any other release that carries one. Write them fresh: a bullet copied verbatim from a
long-form entry below fails the same script, because the note would then say the same thing twice.

Bump `version` in `Packages/com.velvet.core/package.json` to match. Do not pick the number: run
`python3 scripts/release/next_version.py` before closing the changelog and use the version it
prints, and `published_check.py` refuses a closing change that names another. Then
`python3 scripts/pr/milestone.py release --version X.Y.Z` asks what the dispatch will: that the
version skips none and is the lowest open version milestone, which the release pull request carries,
and that no issue is left open under that milestone.

Give the new version a row in `SECURITY.md`'s supported-versions table, and mark there what happens to
the series it succeeds. `supported_versions_check.py` refuses a release the table does not cover with
one row marked supported, and runs in the same licence-free job as the note builder.

Check the note before opening the pull request:

```bash
python3 scripts/test_quality/run_suite.py scripts/release/test_release_notes.py && python3 scripts/release/release_notes.py --version X.Y.Z --repo s4k10503/velvet
```

## 2. Land it on main

Branch, pull request, squash merge — `main` and `upm` both refuse a direct push, whatever the change
is. A release closes no issue, so its body opens with the line CONTRIBUTING asks of every pull
request that names one nowhere:

```
No issue: the X.Y.Z release.
```

Merging to `main` re-runs the split into the `upm` branch on its own; never edit `upm` by hand,
it is a generated mirror.

From this merge until step 3 runs, `settle.py merge` and `gh pr merge` refuse anything based on the
branch that carries the closed version, and a pull request whose checks run in that window goes red. The edit guard is the one to watch: it fires on any ready
pull request whatever the release is doing, and what the window adds is that the merge it tells you to
run is now declined. That is deliberate; CONTRIBUTING.md's release section says what it is protecting
against and what each of those costs. Do not defer step 3 without reading it.

## 3. Dispatch

```bash
gh workflow run upm.yml -f version=X.Y.Z
```

This is the only step that publishes. It verifies the version against `package.json`, builds the
note, runs the release gate, splits the package to `upm`, tags `vX.Y.Z` on the split commit and `vX.Y.Z-main` on the main
commit, and creates the release.

**Do not run `gh release create` yourself** — the dispatch has already made the tag, so it fails with
`tag already exists`, and the note it would attach is the one the workflow builds anyway.

Two tags exist per release because the `vX.Y.Z` tags are one-off snapshots of an amended split with
no ancestor relation to each other, so they cannot anchor a "since the last release" compare. The
`-main` pair does that.

## 4. Verify

```bash
gh release view vX.Y.Z --json body -q .body | head -20
```

A body of a few dozen characters means only the compare link landed — which is what the release
notes used to be, before this was automated. If a published release needs repairing, rebuild it from
the CHANGELOG rather than writing prose into the release:

```bash
mkdir -p Logs && R=$(mktemp -d "$PWD/Logs/release.XXXXXX") && echo "$R" &&
git show vX.Y.Z:package.json > "$R/manifest.json" &&
python3 scripts/release/release_notes.py --version X.Y.Z --repo s4k10503/velvet \
  --compare-tag vX.Y.Z-main --previous-compare-tag vA.B.C-main \
  --package-json "$R/manifest.json" --output "$R/notes.md"
```

The manifest is the tag's, because the install sentence states the Unity floor of the release being
repaired, where the working tree's manifest states the floor of the release being prepared. The
CHANGELOG deliberately is not: the sections closed before Highlights existed carry none, and the
builder refuses a version without one.

Read `<dir>/notes.md`, `<dir>` being the directory the first line printed, against the published
body before pushing it. The builder writes `--output` only on success, so a failed step leaves no
`<dir>/notes.md` to push; and today's builder writes the install section, so a requirement it
has stopped stating is absent from the repair.

```bash
gh release edit vX.Y.Z --notes-file <dir>/notes.md
```

Omit `--previous-compare-tag` for the first release; the footer then links the whole history instead
of a compare.
