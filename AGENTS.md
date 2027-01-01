# AGENTS.md

This file is the shared repository guidance for Claude Code, Codex, and Cursor.

Harness sources and generated client files are documented in [CONTRIBUTING.md](CONTRIBUTING.md#agent-harness). Edit the owning source; shared content is linked or referenced. Run `python3 scripts/harness/sync.py` only after changing hook registration or agent discovery metadata.

## What this repo is

This is the **development project** for **Velvet**, a React-style declarative UI framework for Unity UI Toolkit. The actual product is the embedded package at `Packages/com.velvet.core/` (the source of truth); the surrounding Unity project exists only to build and test it. The package is published to a separate `upm` branch (package-at-root) by CI — never edit there; edit in place under `Packages/com.velvet.core/`.

Guiding principle (from the README): **reproduce React's semantics as faithfully as possible**, deviating only where a C#/Unity constraint makes the deviation a clear improvement. When unsure whether a behavior is "correct," the answer is "what React does."

- **Unity 6000.3.23f1** (Unity 6.3 LTS) is the editor this project opens in (`ProjectSettings/ProjectVersion.txt`) and the minimum `Packages/com.velvet.core/package.json` declares (`unity` joined to `unityRelease`). Bundled USS uses 6.3-only properties.
- C# root namespace is `Velvet` for the runtime. Namespaces are declared per-file and do NOT track folders — moving a file does not change its namespace.

## Running tests (headless / CLI)

Unity test runs require the editor to be **closed** (it holds the project lock). On macOS the editor binary is `/Applications/Unity/Hub/Editor/6000.3.23f1/Unity.app/Contents/MacOS/Unity`.

```bash
UNITY=/Applications/Unity/Hub/Editor/6000.3.23f1/Unity.app/Contents/MacOS/Unity
mkdir -p Logs && R=$(mktemp -d "$PWD/Logs/run.XXXXXX") && echo "$R"   # a directory per run: Conventions says why
"$UNITY" -runTests -batchmode -debugCodeOptimization -projectPath "$PWD" -testPlatform EditMode \
  -testResults "$R/results.xml" -logFile "$R/run.log"
python3 scripts/test_quality/assert_results_from_this_tree.py "$R" --log "$R/run.log"
python3 scripts/test_quality/assert_no_inconclusive.py "$R"
```

- **Run a subset / single fixture:** add `-testFilter "Velvet.Tests.SomeFixture"`. The value is a regex, matched against a case's full name and every suite and assembly name above it, and the `;` split does not trim — so a filter can select a far larger or far smaller set than it reads as, and the run still reports green. `.agents/skills/unity-tests/SKILL.md` owns what a spelling costs.
- **PlayMode:** `-testPlatform PlayMode`.
- **Seeding `Library` from another checkout** is what makes a `git worktree` run practical, and it is what puts another checkout's compiled test assemblies under `Library/ScriptAssemblies`. Seed from inside the worktree with `python3 scripts/unity/seed_library.py <other>/Library`: it clones every other entry copy-on-write and leaves that directory behind, so nothing another checkout compiled is sitting there to be reported, and the seed shares the other checkout's blocks until one side writes rather than costing a second copy of them. Where the filesystem cannot clone it copies nothing and prints the byte copy to run instead, which `library_seed_without_room.py` refuses when the disk has no room for it.
- **Do NOT pass `-nographics`.** Everything that needs a real panel (an `EditorWindow.rootVisualElement`, or anything reading `resolvedStyle` / firing pointer/focus events) goes through `TestGraphics.IgnoreIfHeadless`, so the flag does not fail those tests — it **skips** them, and the run reports green having exercised none of the panel behavior. Graphics-free tests all pass with graphics on, so the flag buys nothing and costs the half of the suite that is hardest to get right.
- **Pass `-debugCodeOptimization`.** `game-ci/unity-test-runner`, which runs the suites in CI, passes it on every editor launch, so a local run without it is not launched the way CI's are. `mutation_check.py`, `neuter_check.py` and `base_red_check.py` pass it on each test run they start.
- Results land in the JUnit-style XML (`grep -o 'passed="[0-9]*"\|failed="[0-9]*"'`); compile errors appear only in the `-logFile`, and `grep ": error "` rather than `error CS` — an analyzer under `Generators~` raises its own at error severity, which fails the compile with no `CS` code in the log to find it by. A run that will not compile writes no XML at all, so what is left at that path is whatever last wrote there — measured, a filter nobody posed reporting a fixture the tree does not hold. And neither the exit code nor any reporter treats an inconclusive case as a failure. `assert_results_from_this_tree.py` refuses the first, `assert_no_inconclusive.py` the second, and each Unity job in CI runs both.
- Interactively, the same suites run from **Window ▸ General ▸ Test Runner**.

### Source generators (separate .NET solution)

The Roslyn analyzers/generators under `Packages/com.velvet.core/Generators~/` are a standalone dotnet solution (not part of the Unity build), pinned by `Generators~/global.json`. Their compiled DLLs in `Runtime/Plugins/` are **committed**.

```bash
cd Packages/com.velvet.core/Generators~
dotnet test Velvet.SourceGenerators.sln -c Release   # generator unit tests (no Unity license needed)
```

A generator change is complete only once the redeployed DLLs are committed with it; `Generators~/README.md` owns the build and deploy steps.

**Every pull request runs both workflows**, because each carries a `required-checks` aggregate that branch protection requires, and a required check whose workflow a trigger filter stopped from starting stays `Pending` with nothing able to clear it. Pushes to `main` are still split by what a change can affect: `.github/workflows/generators.yml` runs `source-generators` (no license) for `Generators~/**` changes and for `Runtime/**` changes (its drift guards re-derive the hook surface and the generator test stub's signatures from the runtime sources, so a rename there must run the generator suite), and `.github/workflows/test.yml` runs `unity-tests` (EditMode/PlayMode, **skipped unless a `UNITY_LICENSE` secret is set** — see CONTRIBUTING.md) for package/project changes, `scripts/`, and every markdown file in the repository — `assert_results_from_this_tree.py` and `assert_no_inconclusive.py` are what each Unity job runs after its suite. Its licence-free `release-notes` job runs `scripts/release/test_release_notes.py`, which fails when a CHANGELOG version cannot produce a complete release note (`scripts/release/release_notes.py` builds one at release time, from the Highlights block every version carries plus its long-form entries) — the failure lands on the pull request rather than at the dispatch, where no pull request is left to fail. Its licence-free `publication` job runs `scripts/release/published_check.py`, which refuses to let anything merge onto a version the CHANGELOG closed and the `upm` dispatch never published — `scripts/pr/settle.py` and `.harness/hooks/refuse/merge_onto_unpublished_release.py` ask the same module, and CONTRIBUTING.md's release section owns what the window costs. The mutation campaign runs in `.github/workflows/mutation.yml` rather than in either required workflow: nightly, on a push to `main` and on dispatch it keeps the record of verdicts a release is gated on, no pull request starts it, and no merge waits on it ([CONTRIBUTING.md ▸ Checking that the tests can fail](CONTRIBUTING.md#checking-that-the-tests-can-fail)). `WorkflowTriggerCoverageTests` fails when a file `DocumentationDriftTests` scans starts no push run, when either required workflow stops subscribing to `pull_request` or `merge_group`, and when either of those triggers gains a child key whose colon follows its name, and when a suite under `scripts/hooks/` is run by a step naming it rather than by the sweep over the directory. Docs (`docs/`) are DocFX-generated from XML comments via `docs/build.py`.

## Architecture (the parts that span many files)

The render pipeline, in dependency order under `Runtime/`:

1. **`Component/`** — the `V.*` factories build an immutable **`VNode`** tree (`VNodeTypes.cs`); `V.Mount` attaches it. `V.Component(Foo.Render)` wraps the `[Component] static VNode Render()` declared on a static class `Foo`. `V.List` / `V.When` / `V.Fragment` / `V.Provider` are the JSX-construct equivalents. `VNodePool.cs` pools the poolable primitives.
2. **`Core/`** — types moved out of the other areas so that the renderer underneath can be replaced; `NeutralCoreTests` fails when one of them names a UI Toolkit type.
3. **`Reconciler/`** — diffs the new VNode tree against the live fiber tree and patches the underlying `VisualElement`s. Key seams: `FiberRenderer` (mount/flush/dispose), `ChildReconciler` (keyed/positional diff), `GeneralPathReconciler` (inline expansion, where a `null` child is dropped and a `FragmentNode`'s children take its place — so `cond ? node : null` is the idiomatic "render nothing"), `FiberBatchScheduler` (lane-based, coalesced frame-boundary drains), `FiberNodeFactory`/`FiberNodePatcher` (create/patch + attach styling manipulators), `FiberElementCleaner` + `FiberPrimitiveElementPool.cs`/`FiberElementPoolReset` (resource cleanup + reset-before-pool — a recurring bug class is state ghosting across pool reuse, so a reset helper must scrub **every** field a node may have set).
4. **`Hooks/`** — `Hooks.cs` is the public surface (`UseState`/`UseEffect`/`UseStore`/`UseRef`/…). Hook state lives on the `ComponentFiber`; `StateUpdater<T>` (the setter) is reference-stable across renders and supports the functional form `setX.Invoke(prev => next)`.
5. **`Store/`** — `Store<T>` (Zustand-style immutable state + subscribers); `UseStore(store, selector)` subscribes in the commit's passive effects (a render that fails or is discarded subscribes nothing) and unsubscribes on unmount.
6. **`Styling/`** — utility-first className resolution (no per-component USS). `StyleRecipe`/`StyleSlotRecipe` are the cva/tailwind-variants equivalent; `StyleArbitraryValueResolver` handles `w-[120px]`-style JIT values; variant **manipulators** (`StyleVariantManipulator` = `hover:`/`focus:`/`active:`, `StyleConditionalVariantManipulator` = `dark:`/`sm:`…, `StyleContainerVariantManipulator` = `@sm:`…`@7xl:`/`@min-*:`/`@max-*:`, `StyleRelationalVariantManipulator` = `group-`/`peer-`, `StyleGapManipulator`) attach as UI Toolkit `Manipulator`s and are tracked in `ReconcilerContext` so cleanup can remove them.
7. **`Routing/`** — React-Router-style routing: the router, the route matcher and the navigation hooks. The `V.Outlet` factory itself sits with every other factory in `Component/V.cs`.

**Two memoization axes (independent), both `[Component]` knobs in `Component/ComponentAttribute.cs`:**
- `Compiler` (default `true`) = the **React Compiler equivalent**: the ILPP under `CodeGen/` (`CompilerWeaver`, driven by `VelvetCompilerILPostProcessor`) weaves auto-memoization of a component's VNode construction keyed on its hook inputs + props — on its props alone for a body that calls no hook, which it leaves unwoven where `Memoize = true` already bails on those props — and a cache of its own on each VNode-building call, and on each derived value such a call reads whole, that reads only some of those inputs (`ReactiveScopeRegions.cs`), so a change to one input builds again only what reads it; `Documentation~/memoization.md` owns what keeps such a call from being cached, and each method carries what was left out as a `MemoizationReportAttribute`. It processes the `Velvet` assembly and **every assembly that references it**, skipping only the `*.CodeGen.Tests` assemblies and anything handed to it without PE or PDB data, and keys no gate on the body as a whole (no diagnostic) where a memo-unsafe hook is reached. Opt a component out with `[Component(Compiler = false)]`.
- `Memoize` (default `false`) = the **`React.memo` equivalent**: a props-bail at the reconcile boundary (skip a parent-driven re-render when props are shallow-equal). The component's own store/state updates still re-render it. Note auto-memo is keyed on props too, so an unstable callback prop (fresh delegate each render) defeats both axes — stabilize with `UseCallback`.

Do not confuse either axis with the standalone method-level `[MemoizeMethod]` attribute (`Component/MemoizeMethodAttribute.cs`): that is an unrelated source-generator marker that wraps a partial method's body in `V.Memoized(factory, deps)` (see `Documentation~/memoization.md`). Shared name root, independent mechanism.

`Generators~/` (Roslyn) handles the analyzer side (exhaustive-deps, rules-of-hooks); `CodeGen/` (Cecil ILPP) handles the weaving. Both run at compile time.

## Tests

Tests are **colocated** with the code: `Runtime/<Area>/Tests/Editor/` and `.../Tests/PlayMode/`, each its own asmdef (`Velvet.Tests.<Area>.{Editor,PlayMode}`). Editor test asmdefs are Editor-platform and may use `UnityEditor` (e.g. an `EditorWindow` for a real panel). Shared helpers are in `Packages/com.velvet.core/TestUtilities/` (asmdef `Velvet.TestUtilities`, referenced by the test asmdefs):

- `SimulateClick()` / `SimulateChange()` / `SimulateEvent<TEvent>()` — fire events through an element's callback registry without a live panel (the only way to exercise the discrete-event commit path, e.g. `button.SimulateClick()` which runs the handler + a synchronous `FlushImmediate`).
- `DrainImmediateForTest()` / `DrainDelayedForTest()` (`FiberBatchSchedulerTestExtensions`, called as `mounted.GetSchedulerForTest().DrainImmediateForTest()`) and `FlushEffectsForTest()` / `FlushStateForTest()` — the EditMode scheduler/PlayerLoop does not tick, so flush manually. `FlushStateForTest`, and `DrainImmediateForTest` on an empty tier, run pending passive effects first, as React's `act()` does, so a store changed before a mount's effects subscribe still re-renders.
- EditMode batchmode drives neither layout, the panel scheduler, nor animations. `EditorPanelTestHelpers` reaches each of them by reflection — a styles/layout pass so `resolvedStyle` populates, one scheduler tick, one animation tick, and a substitute panel clock — and `PanelTestBase` packages the host window, the headless guard and that layout pass for a fixture that needs a real panel. Read `TestUtilities/` before hand-rolling any of it.

**Test convention for this repo:** Given/When/Then naming (`Given_..._When_..._Then_...`) for method names, with `// Arrange`/`// Act`/`// Assert` sections in the body, **exactly one assert per test**, with no tuple packed into it, and `Assume.That` for preconditions. Verify a regression test is RED without the fix and GREEN with it. On a pull request CI measures most of both, `Test ▸ base-red` on the merge base and `Test ▸ unity-tests` on the branch; [CONTRIBUTING.md ▸ Checking that a new test could have failed](CONTRIBUTING.md#checking-that-a-new-test-could-have-failed) owns the cases whose failure the author shows instead. Test fixtures are `internal sealed class` (the Unity Test Framework discovers internal fixtures; bases are `internal`/`public abstract`). Comments must not carry issue/PR numbers — state the reason in terms of behavior so it is self-contained. Production types under `Runtime/` carry no test-only members: a test that needs private state reflects for it from the test assembly, or from a shared helper in `TestUtilities/` once a second fixture needs the same reach. `TestOnlyMemberConventionTests` fails when such a member reappears. Templates: `ButtonChildPoolReuseTests.cs`, `ClickDrivenHookLifecycleTests.cs`.

Four ways a green test has lied here:

- An `Assume` that gates the behavior under test turns its regression into an Inconclusive, which the runner does not count. Do not fold it into a tuple comparison; take one of two forms instead: (a) arrange the case so that the precondition cannot be false; or (b) make the asserted value itself carry the precondition, so that where it fails the value is one the expected value can never equal — a fresh `object()` sentinel in Python, a distinct sentinel, `null`, `float.NaN` under `Is.EqualTo` or `float.PositiveInfinity` under `Is.LessThan` in C#, or `printed if code == 1 else ""` under an `assertIn` whose expected text is not empty. Deleting the `Assume` is correct only when the assertion alone would still fail on the broken behavior. `scripts/test_quality/assume_gate_check.py` finds two sub-shapes of this that the Arrange/Act/Assert sections make decidable, against `scripts/test_quality/assume_gate_baseline.txt`; CONTRIBUTING.md owns what it reads and what it declines to judge. For Python suites, `scripts/test_quality/tuple_assert_check.py` reports a tuple or list packed into an assertion, directly or through a local it was bound to, against a record of the ones written before the rule.
- A threshold compared against a measured value is platform-dependent, since font metrics and layout land differently on a CI runner than on a developer machine: assert declared values, and where a measured one must take part, let the floating-point margin separate the right outcome from the wrong one rather than a hand-picked pixel budget.
- `GC.GetAllocatedBytesForCurrentThread()` and GC.GetTotalMemory() both report 0 under Unity's Mono while allocation is happening, so "no allocations" holds only after a canary that allocates a known amount moves the instrument. What measures it is Unity's GC.Alloc recorder, reached through `Unity.PerformanceTesting`'s `.GC()` or through `TestUtilities/GCAllocationProbe`. Unity's own no-allocation constraint reads that same counter after widening it back to every thread, so it cannot fail for a reason the delegate owns — do not use it.
- A benchmark is evidence only for the code its fixture drives — a paint change measured free on the manipulator-reconcile fixture, whose class strings never take the paint path it changed — so confirm the code under test runs in a fixture before citing its numbers. A PlayMode benchmark takes one iteration unless the editor is given `-velvetBenchmarkFull`, so a number needs it but is not made trustworthy by it ([CONTRIBUTING.md ▸ Benchmarks](CONTRIBUTING.md#benchmarks)).

## Conventions

- Commits use Conventional Commits with the `velvet` scope (e.g. `fix(velvet): …`, `feat(velvet): …`, `refactor(velvet): …`).
- A file you write for yourself — a script to run, its input, its output, a message you hand to git or `gh` — goes in a directory `mktemp -d` makes under the Logs directory of the worktree it is for, which git ignores, the way the headless recipe above makes one per run; for a commit message or a pull request body, that is the worktree the change is in. Make it from inside that worktree or with the worktree's path spelled out, since a shell need not start there, and name it afterwards by the path `mktemp` printed. Logs itself is not yours alone, since more than one agent can work in one checkout; the session scratchpad a Claude Code system prompt names is one directory for the whole session, and `/tmp` one for the whole machine. Under a name another agent also picks, what you run or read back is whichever of you wrote it last.
- Everything in this repo is written in English: code, comments, commit messages, and PR titles/bodies. PR descriptions state what changed and why — never the local workflow that produced the change (audit/review process, agent tooling, session details).
- A PR that adds, changes, or removes a feature updates the corresponding `Documentation~` guide (and the `Documentation~/README.md` index table) in the same PR. If the change has no doc impact, say so explicitly in the PR body. `DocumentationDriftTests` (EditMode) and the Generators~ diagnostic-table tests catch API references, file paths and diagnostic IDs that no longer exist — across the repository's markdown, including the type, member and file names this file itself carries — but only as far as the token no longer occurring in any source: a deleted name a rename left behind in a sibling's declaration still resolves, and comments are stripped from every scanned format that has them, and C# and Python lose their strings besides, C# its `#region` labels too (so a name whose only source is a Python string resolves nowhere) — a string in USS, YAML, JSON or an asmdef is the content rather than a label for it and stays. And they cannot verify that a behavior description is still accurate — that stays the PR author's responsibility.
- A fact the bundled stylesheets own — the longhands a utility writes, where it sits in the cascade — is derived from them rather than restated in C#: `Generators~/src/Velvet.StyleTable` reads `Runtime/Styles/*.uss` and emits `Runtime/Styling/StyleUtilityProperties.g.cs`. Where a mirror is genuinely unavoidable it is pinned by a test that fails when the stylesheet moves, because an unpinned one drifts silently — a guard that unioned property sets where the cascade takes only the last declaration suspended the transitions it existed to protect.
- Documentation is single-source-of-truth: a given fact (the hooks table, the factory list, the diagnostic-ID table, a feature's behavior description) lives in exactly one owning document. Other documents link to it and add at most a one-line summary instead of restating it. Duplicated statements are how docs drift — when the fact changes, only one copy gets updated. This holds for comments too: name a sibling's mechanism ("same ownership rule as `StyleGapManipulator`"), never re-explain it.

## Comments

### Not at all, first

The cheapest comment is the one the code makes unnecessary, and that question comes before every rule below it: can this be carried by the code instead — a name, a type split, a method that serves one caller rather than three? A comment that is hard to write is evidence about the code, not about the comment.

The most expensive comments here have been the ones covering for a shape. A method reached from three paths with different meanings needed a sentence saying which one it was written for, and that sentence was false at two of them — and at one, the behaviour was wrong too, which the comment's confidence hid. A three-valued reading whose members are reachable under different conditions per call site took three corrections, each moving the falsity rather than removing it. In both the sentence sat where the code had stopped explaining itself, and rewriting it was never going to work.

So the first move is to try the code. The three kinds under *Then short* are what survives that attempt, not a licence to skip it.

### True first

A comment states why — never what, and once. Before any question of economy, it has to be **true**. The commonest failure is a comment naming a *mechanism* the author never verified, in the shape "X because Y" with X observed and Y assumed; a second one is rarer and worse, calling a true statement false because it named a term that was not the operative one. Five of the six that shipped in one session are below. The sixth is not, and its absence is the entry: a single sentence about which transform a reading carries was corrected four times, each correction wrong in a new way, and the fifth attempt is this paragraph declining to make it. **When a sentence has been corrected twice and is still wrong, delete it — and ask what about the code made it hard to state.** Twice is where the evidence stops being about the sentence: a third attempt has never worked here, and the two that took four rounds each were describing a method or a reading that meant different things to different callers. Nothing in the code needed the sentence; four rounds of review went into prose that was load-bearing for nobody.

- "the uniform-frame check catches an unstyled capture" — it does not; a backdrop and a font leave the frame varied
- "without the stylesheet this class is inert, so the control holds" — that class has no USS rule at all and is written from C#
- "the halo lies wholly outside the box, so the clip removes the paint" — the interior survives untouched
- "without the sheet a panel resolves none of the utility classes" — the families Velvet realises from C# resolve, and every attempt to enumerate them has come up short: first four were named, then at least eleven more were found. The list belongs in a guard derived from the sheets, not in a sentence
- "the tolerance propagates into a tuple comparison" — it does not, and this one sat in a skill

A reader who trusts a wrong reason is worse off than one who finds no reason and goes to look. So **an unverified mechanism is not written down** — not hedged, not softened, not marked "probably". Write what was measured, or write nothing and let the code speak. If the reason is worth having, it is worth the measurement that earns it; a reason nobody could be bothered to check is a reason nobody should be asked to trust.

The same holds for `Documentation~` prose, a PR description, and a commit message. `DocumentationDriftTests` pins names and paths, never claims.

### Then short

Length is not capped, but every sentence must survive the **deletion test**: delete it; if a competent reader of the surrounding code plus the remaining sentences would still get it right, the sentence was carrying nothing. Delete it for real.

Four things reliably fail the test and should not be written:

- a restatement of the declaration below the comment — its name, signature, or next lines;
- a consequence that follows from a constraint already stated above it;
- an argument that a non-problem is not a problem;
- a sibling file's mechanism re-explained instead of named.

Three things pass, and stay however long they need to be:

- an ordering constraint between passes, writes, or events;
- an invariant a future edit could silently break;
- a rejected alternative and the one reason it was rejected.

Each is a statement about a decision made here. That is what makes it safe to write: the author owns it, and nothing outside this repository can turn it false.

**A fact about the engine is not one of them, and that is where every false comment came from.** Of the six that shipped in one session, four described UI Toolkit rather than a decision — which transform a reading carries, whether a tolerance reaches a tuple's members, what a check catches, what a build embeds. A measured engine fact is a claim about somebody else's code, held by nothing here, and it goes stale when they change it or when the measurement was subtly of something else. So it does not go in a comment on its own. It goes where the stylesheet mirrors go — into a **test that fails when it stops being true** — and the comment names that test instead of restating the fact. This is the same rule as `Generators~/src/Velvet.StyleTable`, one level out: an unpinned mirror drifts silently, and a sentence is a mirror.

Where no test can hold it, it does not get written. A dated observation is the same hedge as "probably" with a timestamp on it: nothing updates it, nothing fails when it rots, and the reader is still left deciding whether it holds. Keep the decision and drop the mechanism — "do not fold a scalar comparison into a tuple" is the part a reader acts on, and how NUnit reaches that outcome is what goes stale.

Two checks that need no judgement:

- A comment's first sentence may not open by restating the identifier it sits above. `// Resolves the direction:` over `ResolveDirection()` is dead text — open with the constraint.
- A block over 12 lines is a review trigger, not an error: the PR states what its load-bearing facts are. Long is fine; unexamined-long is not.

Prose in `Documentation~` is held to the same test. A guide for a polyfill tends to justify the polyfill at length; state what the behavior is and where it deviates, not why the deviation is defensible.