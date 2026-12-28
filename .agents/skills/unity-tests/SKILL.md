---
name: unity-tests
description: Run Velvet's EditMode or PlayMode suites headlessly and read the results correctly. Use whenever a change needs verifying against the test suite, or when a reported pass/fail count needs to be trusted.
---

# Running the Unity suites

Where a Unity licence is configured, a pull request's CI already runs both suites and runs the cases the branch wrote on the merge base; [CONTRIBUTING.md ▸ Continuous integration](../../../CONTRIBUTING.md#continuous-integration) lists the jobs. What follows is for a local run: that document's base-red section names the cases whose failure CI cannot show, and for the rest a local run is optional.

To read a CI run's results, download that artifact alone, into the worktree's Logs. Without `-n` it takes the coverage HTML too.

```bash
mkdir -p Logs && D=$(mktemp -d "$PWD/Logs/ci.XXXXXX") && gh run download <run> -n "Test results (EditMode)" -D "$D"
```

The editor must be closed — it holds the project lock.

```bash
UNITY=/Applications/Unity/Hub/Editor/6000.3.23f1/Unity.app/Contents/MacOS/Unity
mkdir -p Logs && R=$(mktemp -d "$PWD/Logs/run.XXXXXX") && echo "$R"
"$UNITY" -runTests -batchmode -debugCodeOptimization -projectPath "$PWD" -testPlatform EditMode \
  -testResults "$R/results.xml" -logFile "$R/run.log"
python3 scripts/test_quality/assert_results_from_this_tree.py "$R" --log "$R/run.log"
python3 scripts/test_quality/assert_no_inconclusive.py "$R"
```

`-testPlatform PlayMode` for the other suite. `-testFilter "Velvet.Tests.SomeFixture"` narrows it, and several things about the value decide what actually runs:

- It is matched as a **regex** against a case's full name **and every enclosing suite and assembly name**, so a value naming an assembly selects every case in it.
- **Metacharacters are live, so a value pasted out of the XML's `fullname` is a pattern rather than a name.** Some names carry `(`, `)` and `[` from arguments rendered into them; a nested fixture's node carries `+`. Such a paste selects nothing and the run exits 0.
- **`^…$` selects an ordinary fixture's cases**, and nothing at all for a fixture that declares no cases of its own — NUnit makes nested fixtures siblings of the outer one rather than children of it.
- **Several values separate on `;` and the split does not trim**, so `"A; B"` runs A alone and reports green over the smaller set.
- **An empty value is no filter at all**, nor is one of nothing but `;` — the whole suite runs, so `-testFilter "$filter"` over a `$filter` that came back empty is a full run.
- **A term beginning with `!` excludes**: a case runs only where neither its full name nor any suite's above it matches the rest of the term. Beside terms that select, it takes cases out of what they select; where every term begins with `!`, it takes them out of the whole suite.

A value built from test file names can miss fixtures — one file can declare several, or none named like it — so hand the files to `scripts/test_quality/fixture_filter.py` and take the value it prints.

Read the `fullname` roster in the XML, not only the count, before trusting a filtered run: a filter that took a whole assembly reports a count that looks entirely plausible.

**Write into a directory made for the run, as above — never /tmp/results.xml, and never a fixed name under Logs.** The first is one file for every worktree and every session on the machine, the second one file for every agent working in the checkout, and the compile-error paragraph below is what reading another run's file costs.

## Compiling before a push

A compile error that first shows in CI costs the round that found it, so compile first. `scripts/unity/compile_check.py` runs the editor's own Roslyn with the response file the editor last wrote for each assembly, over the sources its asmdef owns now, with no editor running; its docstring owns which of the editor's lines are reused and which the sources have moved past. An assembly a player gets is compiled a second time with a player's defines, so a read of an `#if UNITY_EDITOR` member outside the `#if` is refused; the docstring says what that pass cannot see. It proves that those sources compile and nothing more: the IL post-processor is not run, no test is, and a source no asmdef owns (`Assets/Editor` holds this project's) is left to CI.

```bash
python3 scripts/unity/compile_check.py                                  # every asmdef assembly
python3 scripts/unity/compile_check.py Velvet Velvet.Tests.Styling.Editor
```

From a worktree whose `Library` holds no response files, name a checkout the editor has compiled with `--project <checkout>`; the sources still come from the worktree. A selection is compiled with everything it references that this project declares, so the second line above compiles `Velvet`, `Velvet.Editor` and `Velvet.TestUtilities` before the test assembly. What reads a changed surface and is not selected is not compiled, so after a change to a surface other assemblies read, compile everything.

## Traps that produce wrong answers

**Never pass `-nographics`.** Any test that mounts a real panel — an `EditorWindow.rootVisualElement`, or anything reading `resolvedStyle` or firing pointer/focus events — fails with "No graphic device is available". Graphics-free tests pass with graphics on, so there is no reason to use the flag.

**Check for a running instance with a pattern that cannot match its own command line.** `pgrep -f "MacOS/Unity -runTests"` matches the waiting shell itself and deadlocks against a machine that is actually idle. Use:

```bash
ps -Ao command= | grep -c '^/Applications/.*/MacOS/Uni[t]y -runTests'
```

The three harnesses the exception below covers — a mutation campaign, a neuter sweep and `base_red_check.py`'s C# lane — hold no editor of their own between their runs, over a campaign's waits, mutations and restores and the lane's whole worktree build, so **a zero from that count is not proof none is in flight**. Nor does a non-zero one say whose editor it is: each harness launches the editor that count matches, so while one of their runs is up, that is what is being counted. What answers it either way is a count of the harness processes themselves:

```bash
ps -Ao command= | grep -E '^[^ ]*[Pp]ython[^ ]* .*[ /](mutation_check|neuter_check|base_red_check)\.py' \
  | grep -vE -- '--lane python|--plan|--list|--refusals|--emit-lines|--collect|--report' \
  | grep -c .
```

It is anchored twice over and needs both: on the interpreter, which is what excludes the `/bin/zsh -c` line carrying this very command and a watcher spelling `pgrep -f neuter_check.py`; and on the separator before the script's name, which excludes a `-m pytest` run over `test_mutation_check.py` — a Python process naming a harness without being one. Between the two it allows a run of flags, because an interpreter flag can sit there, as `-u` did in the campaign this was measured against.

The read-only exclusions are the third anchor, and they answer a narrower question than the other two: those ask whether the line is a harness, these ask whether the harness will start an editor. Every one was read off the source rather than assumed — `base_red_check.py` waits for a quiet machine only where its scope holds a C# case, so `--lane python` never waits and never launches one, and `--plan`, `--list`, `--refusals`, `--emit-lines`, `--collect` and `--report` each read the tree and return before any editor is asked for. All of them match the pattern exactly, and an agent that reads `1` off such a line holds a run against nothing. Measured on a real round: the count flickered 1/0 while a `--plan` came and went, and establishing that a `--lane csharp` was genuinely running in another worktree took ninety seconds of sampling full command lines — which is the reading this recipe exists to save. `BusyWaitScopeTests` fails when a Python-only scope stops leaving that set empty.

What the count still cannot say is whether a harness it *does* report is between editors — a campaign holds none while it mutates, restores or writes a verdict, and that window is where a run of yours is charged without either count seeing it. The pair is what answers that, and neither reading answers it alone.

Measured over one snapshot of this machine's process table, 603 lines with one campaign in flight: this reports 1 where a bare-name count reports 10. Over an eleven-line fixture holding four real invocations, six lines that name a harness without being one, and an editor, it takes 4 of 4 with nothing false, where a pattern demanding the script immediately after the interpreter takes 2 and a bare-name count takes 10. Asking the campaign directly does not answer it: `--carried` reads the record under its `--project`, which is the worktree the campaign runs in rather than yours, and it is present only while a mutant's suite runs — `CONTRIBUTING.md`'s mutation section owns that lifetime — so a campaign waiting for the machine, running its baseline or deciding holds none, and **an absent record is not an idle machine**.

Concurrent instances cost wall clock. Measured on one tree, one EditMode suite, **one run per arm**, sampling the neighbour count every three seconds for each run's whole life and subtracting the run itself: alone — 34 samples, every one zero — 3943 passed / 0 failed / 0 inconclusive / 0 skipped over a reported 81.7 s; beside three other full suites — 48 samples, peak three and never below two — the same four counts over 122.7 s. One run per arm settles the wall clock; it does not settle whether load can redden a timing-sensitive case. So do not wait for a quiet machine for a suite run, and take a single failure to the per-case question below.

**Three harnesses are the exception.** A mutation campaign, a neuter sweep and `base_red_check.py`'s C# lane each wait for the machine to go quiet before starting an editor — a campaign before its baseline, before each launch of its session and again before every mutant it launches on its own, a sweep before every fixture's baseline and again before every cut, the lane once before its first platform — up to `--busy-timeout`, 1800 s by default. All three poll that count every five seconds. **The wait returns at the first sample that finds the count at zero, and nothing afterwards acts on a neighbour.** All three keep sampling for their own run's whole life and record the most other editors they saw at once — `mutation_check.run_suite` into each verdict an own launch takes and `mutation_check.run_session` into each a session takes, `base_red_check.run_unity` into the lane's reading, `neuter_check.run_suite` beside the result — and none of them refuses on it. So the peak is there to be read after the fact, which is how a verdict taken under load is told from one taken alone. So a run of yours that starts after a wait has passed is charged to what the harness was measuring.

Each of the three charges it differently. A campaign is built on every failure in its run being the mutation's — `wait_for_quiet` in `mutation_check.py` says so where it waits — and a case your load reddens reads there as `KILLED`, a survivor recorded as covered, and only the count of other editors in that verdict's detail tells it from a mutant a test really killed. In the base-red lane, which takes up to `--max-rounds` editors per platform on that single wait, the same failure is reported as red on the base — the verdict that harness exists to produce. The sweep's is the quiet one: `report_pair` scores a hole as a scoped case that passed the baseline and did **not** fail under the cut, so a case your load reddens is not one — it reads there as the cut being caught. The sweep then reports coverage it never measured, and a `--report` run over `neuter_holes.txt` records the absence.

The 1800 s abort is the other cost, and it takes more than a single neighbour: the wait expires only after 1800 s in which no sample found the count at zero, against the 122.7 s the loaded arm above took. Several agents each taking a run, back to back, is what closes that gap. What it costs then is the campaign's decision rather than its kills: the decision is taken after the mutant loop and nowhere inside it, so the stopped run reaches none, while each verdict is written before it — a session's once the session ends, an own launch's inside the loop — and a later run over the same `--output` keeps what `mutation_check.read_verdict` returns and measures the rest again. Re-running is how a stopped campaign finishes. **Do not start a suite run while one of the three is in flight**, and read that off the second recipe above rather than off the editor count.

Sample **for the run's whole life and subtract the run itself**, not once at launch: the loaded arm above moved between two and three neighbours while it ran, so one reading names the arm wrong. `neuter_check.run_suite` already carries that loop.

Both arms are EditMode, so what a neighbour costs a **PlayMode** run is unmeasured. **A single failing case you suspect of timing gets re-run alone before you report it** — a question about one case rather than a reason to hold the run. A **player** run is separate again and does need the machine to itself, for the reason its own section gives.

**Compile errors appear only in the log**, never in the XML — and `grep ": error "` over it, not `error CS`. An analyzer under `Generators~` raises its own at error severity, which fails the compile with no `CS` code anywhere in the log; that has happened here, and the run wrote no results. The abort banner is **not** in the log — it goes to the process output, and a failed-compile `-logFile` carries the line "Scripts have compiler errors" instead. A run that will not compile exits 1 and writes **no** XML, so whatever sits at that path is the last run that got there, and reading it gives another tree's counts under a `-testFilter` nobody posed. Measured: one passing case named for a fixture the worktree did not contain, from a filter naming something else. `assert_results_from_this_tree.py` is what refuses this; run it before you read a count, not after you have quoted one.

**Counts come only from the XML**: `grep -o 'passed="[0-9]*"\|failed="[0-9]*"\|inconclusive="[0-9]*"' | head -3`.

**`inconclusive` is not counted as a failure by the runner.** A non-zero count means a test skipped rather than reported — usually an `Assume` gating the behaviour under test. Treat it as a failure and find the test.

## Nine ways a test here has passed while checking nothing

Every one was found by mutating the implementation and confirming a test died — none by reading the test, because each reads as reasonable. The common shape is that **the input's form never reaches the code under test**.

- **Siblings do not nest.** Five `from` clauses, or five `using var` declarations, are siblings at depth 1. A test for "does this construct open a nesting level" must put it *inside* several levels.
- **The depth is the same either way.** A `try` at depth 4 reports nothing whether or not `try` opens a level, so `Assert.Empty` passes on both.
- **The attribute never bound.** A `namespace` written above `[assembly: …]` is invalid C#; the attribute does not bind, so a gate keyed on it returns false regardless of what the gate does.
- **N configurations, one test.** A guard evaluating both `UNITY_EDITOR` and no-symbols needs a case per configuration: each conditional spelling is visible to exactly one, so one case leaves the other deletable with nothing going red.
- **A static field collapses the covering set.** A fixture caching generated output in `static readonly` gets the whole class attributed to whichever test touched it first, so mutation testing runs one test per mutant and whole regions go unasserted.
- **An `Assume` gates the behaviour under test.** The regression reports Inconclusive, which the runner does not count. [AGENTS.md ▸ Tests](../../../AGENTS.md#tests) owns the two forms that replace it, neither of them a tuple.
- **An arbitrary value skips the path.** `rounded-tl-[12px]` is not in the scale, so a fallback under test never fires; `rounded-tl-lg` reaches it.
- **The class under test was inert.** See the stylesheet trap below — the rest of the fixture works, so it looks built.
- **The arranged condition has no term depending on it.** A case named for a clipped opacity group, or for an inline filter, sets that condition up and then asserts only what is true without it — so it passes with the clip or the filter removed, and pins its context in name only. Two instances in one fixture, found in consecutive review rounds — the second was next door to the first and survived the round that fixed it.

Two further reasons a tuple stays out of an NUnit assertion, each of which passes a count check:

- **`Is.EqualTo(tuple)` matches a nested collection by reference.**
- **The tolerance stops applying.** `Assert.That((0.99999f, 0.00001f), Is.EqualTo((1f, 0f)).Within(1e-4f))` fails, and prints the tolerance it did not use, so a passing one looks like proof it applied. `VEL503` reports the shape; it does not see a tuple inside an expected collection, which traps the same way. Keep the compared value a scalar or an array of scalars and let it carry the control as `float.NaN`, the second of AGENTS.md's two forms. Rounding does not rescue it: two values inside the tolerance can round to different buckets.

## Neuter at every layer, not at one

A test whose discriminating term is a **side effect of a different layer than the one under test** survives a neuter of the layer it is aimed at. An expected log line, a suppression flag, a gate read one level up: kill the applier and the parser still says "wants clip", so the warning still fires and the assertion still passes with the feature dead.

Every vacuous test found in three sweeps of one fixture pair was cut-dependent in this direction — green at the applier cut, red at the parser cut — and each sweep at a single cut undercounted. A count of vacuous tests is meaningless without the cut beside it, and the answer changed on every recount taken by reading: three, then four, then five for one half; five, then six for another.

**The harness is committed — do not rebuild it.** `scripts/test_quality/neuter_check.py` applies each cut, runs the fixtures, reverts in a `finally` and diffs the per-test results, and `scripts/test_quality/neuter_cuts.json` holds the cut definitions and the per-fixture cut map. `--validate` checks every anchor without an editor. Three sweeps rebuilt this in a scratchpad and each one independently re-made the same two mistakes, which is why it is in the repository and why a new cut belongs in that file rather than in a session:

- **Ask a cut only of a fixture that exercises that layer.** A parser unit test is not vacuous because the applier died; asking it anyway reported 18 phantom holes on one rebuild and 22 on another. The cut map is what encodes this.
- **Strip comments before deciding which fixture a cut applies to.** A ring test whose comment mentions `clip-path-*` matched as a clip test.

The other instrument is `scripts/test_quality/mutation_check.py`, which mutates the lines a branch changed. The two answer different questions and neither subsumes the other: a mutation lands inside one method, so it cannot ask about a mechanism spread over two files; a cut disables a whole mechanism, so it cannot ask about one boundary condition.

## A test dying under some mutation does not mean it tests what it claims

A mutation that reddens a test proves the test is sensitive to *that mutation*, not that it measures the fact in its name. An assertion whose value is independent of its stated fact is broken even when an unrelated perturbation happens to move it — measured here on a case that survived deleting the very transform it was named for, while a different mutation to the same code path did redden it. Check what the assertion is a function of, not only that something can break it.

## Sweep for the shape, not the instance

Consecutive review rounds on one branch kept finding one more instance of a defect already fixed, each fix right, the class never moving — because each round fixed what it was handed. Three sweeps end that. The two over prose cost minutes; the first costs a suite run for every assertion it asks about, so scope it to the cases the change touches rather than running it over a fixture whole.

- **Every assertion**: remove the condition the case arranges and check that something goes red. If nothing does, the arrangement is decoration.
- **Every sentence containing `every`, `no other`, `always`, `none`, `never`, `only`, `any`, `nothing`, `each`, `both`, `neither` or `cannot`**: check it against the set it quantifies over. Universals written from memory have been false here more often than they have held, including inside the rule that forbids writing an unverified claim, and including in a comment written after that rule landed.
- **Every superlative**: `the slowest`, `the one place`, `the first`. A maximum is a universal over the same set with an ordering on top, and the word list above holds none of those words, so the sweep run exactly as written passes one through.

Report what a sweep found, zero included. One nobody hears about is indistinguishable from one nobody ran.

## A pixel fixture on `RenderTexturePanelHost` mounts without the bundled stylesheet

A class that gets its whole effect from the sheet does nothing there, and what hides that is the classes that do not. Arbitrary values resolve to inline style; `gap-*`, `space-*`, `divide-*`, `ring-*` and the filter families have no rule in any bundled sheet and are realised from C#. `grid` is both — declared at `_layout.uss:13` and driven by `StyleGridClass` — so it half-works, which is the worst case to debug from. Check the class you are relying on rather than reasoning from a category. So a fixture written from `w-[60px] bg-[#0000ff] flex flex-row` looks correctly constructed and is not: the sizes and colours land, the `flex-row` does not, and the container stays UI Toolkit's default `column`.

This has produced a wrong conclusion (a paint was reported as surviving `overflow-hidden` when the clip had never applied) and, separately, two reds that looked like evidence about paint order and were actually a fixture measuring non-overlapping elements. It costs more than either trap above.

- **Attach the sheet** (`VelvetStyleUtilities.AttachTo`) or use inline style deliberately — not a mix you have not checked.
- **Assert the measured geometry before reading a pixel**, and derive every sample coordinate from the measured `layout`/`resolvedStyle` values rather than from expected ones. If the layout assertion fails, that is the finding.
- **Put a control in the frame.** "The paint was clipped" and "the clip never applied" are indistinguishable without one — an overflowing child on the opposite side answers it in the same capture.
- Log more than one axis. An x-only diagnostic read a 20px difference that was really a column layout with a 60px y-shift.

## A player build is not just a slower run

`-testPlatform StandaloneOSX` builds a player and runs the tests inside it. It is the only configuration that catches an asset or a shader missing from a build — and it behaves nothing like an editor run.

- **It writes to tracked files** — `ProjectSettings/ProjectSettings.asset` (`m_ShowUnitySplashScreen`, `m_ShowUnitySplashLogo`, `runInBackground`, `resizableWindow`, `fullscreenMode`), the whole `m_Prefiltering*` shader-stripping block in `Assets/Settings/VelvetURPAsset.asset`, `Assets/UniversalRenderPipelineGlobalSettings.asset`, and `Assets/DefaultVolumeProfile.asset` at +785 lines — plus `Assets/InitTestScene*.unity` and its `.meta` when a run is killed, both of which `.gitignore` covers. None of it is anyone's change; `git restore --` by path clears the four tracked ones. `git add -A` after a player build commits those four, which is one more reason the rule against it exists.
- **Run it detached.** The Bash tool's schema caps a foreground timeout at 600000 ms and a player build outruns that. Reaping the process a foreground call leaves behind takes more than the editor: killing the editor does not kill the player, and the orphan holds the profiler port, so the *next* player run builds, launches, connects and dies with "No activity received from the player in 600 seconds", which reads as contention from somewhere else entirely.
- **Reap the player, and never spell its name bare in the command that counts it.** A pattern aimed at the editor misses the orphan entirely: its command line is `<worktree>/Temp/UnityTempFile-*/PlayerWithTests/…`, carrying neither `Unity` nor `-projectPath`. And the count self-matches — `[P]layer…` stops grep matching its own process, but the `/bin/zsh -c` line carrying the whole command is a process too, so if the name appears unbracketed anywhere on that line the count is inflated. Anchoring at `^/` does **not** fix it, because `/bin/zsh` starts with a slash. Put the pattern in a variable and use it:

```bash
P='[P]layerWithTests'
ps -Ao command= | grep -c "$P"
```

Measured on an idle machine: bare-spelling forms reported 2, this form 0, and no player was running. That counter produced three wrong conclusions in a row here, including a claimed mechanism that did not exist and two attempts to correct it.
- **Player runs need the machine to themselves**, not merely "no other run of mine". The profiler connection binds to the host.
- **Most pixel fixtures cannot pass there at all.** `RenderTexturePanelHost` builds its `PanelSettings` with `ScriptableObject.CreateInstance`, which carries no theme in a player, so anything that renders fails on a null shader. In one measurement 104 of 119 cases failed and the 15 that passed were exactly the ones that never render. Build the player proof out of something other than a pixel read.

## Reading a result you intend to report

- EditMode batchmode does not run layout. A test that reads `resolvedStyle` must force it through the panel's `ApplyStyles`/`UpdateForRepaint`, or it silently measures nothing. Assertions on measured values belong in PlayMode.
- A threshold derived from font metrics or layout lands differently on the CI runner than locally. Assert against declared values where possible.
- Before reporting "no allocations", confirm the instrument works: `GC.GetAllocatedBytesForCurrentThread()` and GC.GetTotalMemory both report 0 under Unity's Mono regardless of what happens. Only the `GC.Alloc` recorder measures it — `Unity.PerformanceTesting`'s `.GC()` and `TestUtilities/GCAllocationProbe` both drive it.
- **Do not use `Is.Not.AllocatingGCMemory()`.** It restores the recorder to every thread before reading its counter, so it charges the delegate for allocations made by every other thread in the process. An empty delegate can therefore fail it — measured at 1 window in 20000 on an idle machine, and 2 in 500 with one background thread allocating, so a contributor who tries it once will see it pass and conclude it is fine. What it cannot do is fail for a reason the delegate owns. `GCAllocationProbe.MedianBlocksDuring` reads while the filter still holds, and takes the middle of three windows, because a filtered window can still read a block the delegate did not allocate — measured on an empty delegate at 12 windows in 30000. Its second overload runs an arrangement outside each window, for a delegate whose run changes what it measures. A zero-allocation guard asserts an absence either way, so pair it with a canary that allocates a known amount and asserts a non-zero count — otherwise an instrument stuck at zero satisfies every guard and nothing notices.
- A benchmark measures only the path its fixture drives. Confirm the code under test actually runs in it before citing it as evidence.

## The generator suite

Separate dotnet solution, no Unity licence needed:

```bash
cd Packages/com.velvet.core/Generators~ && dotnet test Velvet.SourceGenerators.sln -c Release
```

`./build.py` rebuilds and redeploys the committed DLLs and regenerates the derived stylesheet table. Run it after changing generator or stylesheet sources, and commit what it produces.
