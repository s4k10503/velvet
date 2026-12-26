# Velvet

[![license](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![CI](https://github.com/s4k10503/velvet/actions/workflows/test.yml/badge.svg)](https://github.com/s4k10503/velvet/actions)
[![docs](https://img.shields.io/badge/docs-API%20reference-1f6feb.svg)](https://s4k10503.github.io/velvet/)
[![Releases](https://img.shields.io/github/release/s4k10503/velvet.svg)](https://github.com/s4k10503/velvet/releases)

**A React-style declarative UI framework for Unity UI Toolkit.**

Velvet brings React's authoring model to Unity UI Toolkit. You describe UI as the pure-function
output of state; a Virtual DOM and reconciler diff that description and apply only the changes to
the underlying `VisualElement` tree. Hooks, a Zustand-style store, utility-first styling, and
compile-time memoization round out the experience — all from C#, with no UXML or USS
authoring required.

Velvet's guiding principle is **"reproduce React's semantics as faithfully as possible,"**
deviating only where a C# / Unity constraint makes a deviation a clear improvement.

### Start from the state, not from the elements

UI Toolkit builds the UI from `VisualElement`s instead of GameObjects. The code around it still tends
to start from the elements: find one, change it, and remember every other place that has to change
with it. React turned that around on the web, and Velvet does the same here: start from the state.

<details>
<summary><b>The same screen, written both ways</b></summary>

Written against the elements, every change to the data needs code that updates the screen to match:

```csharp
void OnItemAdded(Item item)
{
    var row = new Label(item.Name);
    _rows.Add(item.Id, row);
    _list.Add(row);
    _empty.style.display = DisplayStyle.None;
}

void OnItemRemoved(string id)
{
    _rows[id].RemoveFromHierarchy();
    _rows.Remove(id);
    _empty.style.display = _rows.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
}
```

In Velvet the same screen is one function of the state. Adding, removing and reordering items still
change the store, but need no screen code of their own:

```csharp
[Component]
public static VNode Render()
{
    var items = UseStore(s_store, s => s.Items);
    return items.Count == 0
        ? V.Label(text: "Empty")
        : V.Div("flex flex-col gap-2", V.List(items, i => i.Id, i => V.Label(text: i.Name)));
}
```

</details>

### Coming from MVP or MVVM

MVP and MVVM divide the code around a screen that exists separately from its state, so part of that
code carries the state across. A component's output is computed from the state, so that part goes
away. The rest of what they are good at still applies.

<details>
<summary><b>What each part becomes, what to keep, and where Rx fits</b></summary>

| Today | In Velvet |
|---|---|
| **MVP** — a Presenter writes each change into the View | The component returns what the View should be |
| **MVVM** — bindings, change notification and value converters connect the View to a ViewModel | The component reads the state, and a C# expression formats it |

The separation is still worth having. Keep rules that are not about the screen in plain C# classes and
stores, where they can be tested without a UI.

**Rx is a library rather than a pattern**, and it can do the carrying in both MVP and MVVM: the UI
subscribes to a value and disposes of the subscription later. `UseState` and `UseStore` cover that
use, and `UseStore` unsubscribes when the component unmounts. Rx still fits where timing is the
problem, such as combining or throttling events. Bring its result back on the main thread, then write
it to a store, or keep the latest value and read that with `UseSyncExternalStore`
([External stores](Packages/com.velvet.core/Documentation~/react-migration.md#external-stores)).

</details>

### Why Velvet — who it's for

If building Unity UI by imperatively wiring up `VisualElement`s feels like fighting state/UI
desync bugs, Velvet is for you:

- **Web / React developers**: write Unity UI with near-zero learning cost — your React mental model
  (components, hooks, props, context, a Zustand-style store) transfers directly.
- **Anyone tired of state/UI desync**: "UI is a pure function of state" structurally removes a whole
  *class* of bugs — you describe the target UI for a given state and the reconciler makes the tree
  match, instead of hand-patching elements on every change.
- **Anyone burned by CSS rot**: utility-first styling means no USS to author — no class-name,
  scoping, or specificity-cascade problems to manage.
- **Anyone assembling the rest by hand**: routing, enter and exit animation, cached queries, and editor
  windows for previewing and inspecting components come with Velvet.

Velvet mounts onto any `VisualElement`, so you can adopt it one screen at a time.

## Table of contents

- [Requirements](#requirements)
- [Installation](#installation)
- [Getting started](#getting-started)
- [Core concepts](#core-concepts)
  - [Declarative UI](#declarative-ui)
  - [Hooks](#hooks)
  - [Store (Zustand-style)](#store-zustand-style)
  - [Utility-first styling](#utility-first-styling)
  - [Animation (Framer Motion)](#animation-framer-motion)
  - [Compile-time memoization](#compile-time-memoization)
- [Developer tooling](#developer-tooling)
- [JSX → V.\*](#jsx--v)
- [Design philosophy](#design-philosophy)
- [Documentation](#documentation)
- [Repository layout](#repository-layout)
- [License](#license)

## Requirements

- **Unity 6000.3.23f1 (Unity 6.3 LTS) or newer** — the release `package.json` declares as the lowest
  one Velvet is compatible with, and the one Velvet is developed and validated on.
- `com.unity.addressables` and `com.unity.nuget.mono-cecil` — resolved automatically by the Unity
  Package Manager from the package's declared dependencies.

## Installation

> Distribution is a dedicated `upm` branch (package-at-root), published automatically by CI on
> every merge to `main`. Tagged releases (`vX.Y.Z`) mark stable snapshots on that branch — pin
> one for reproducible installs, or track the branch head for the latest.

Add Velvet to `Packages/manifest.json`:

```jsonc
{
  "dependencies": {
    "com.velvet.core": "https://github.com/s4k10503/velvet.git#upm"
  }
}
```

The URL above is not pinned. Replace `#upm` with a
[release](https://github.com/s4k10503/velvet/releases) tag — `...velvet.git#vX.Y.Z`. Velvet's
remaining dependencies (`com.unity.addressables`, `com.unity.nuget.mono-cecil`) are on the Unity
registry and resolve automatically.

One more step before anything renders styled: attach the bundled utility stylesheet to the panel you
mount onto. Most utility classes are USS rules, and a panel without the sheet resolves every class the
sheet declares to nothing — while arbitrary values and the many families Velvet resolves itself rather
than declaring keep working, so `V.Mount` logs a warning when its panel lacks the sheet. See
[setup.md](Packages/com.velvet.core/Documentation~/setup.md) for the one-line call and the
scene-reference alternative.

To skip the wiring entirely, import the **Starter App** sample from the package's Samples section in
Package Manager and press Play on the scene it brings: a `UIDocument` host with that call, a router, a
store and hooks already assembled.

## Getting started

A counter built from a functional component and the `UseState` hook:

```csharp
using Velvet;
using static Velvet.Hooks;

public static class CounterApp
{
    [Component]
    public static VNode Render()
    {
        var (count, setCount) = UseState(0);
        return V.Div(
            className: "flex flex-col items-center gap-4 p-4",
            children: new[]
            {
                V.Label(className: "text-2xl font-bold", text: $"Count: {count}"),
                V.Button(
                    className: StyleClassNames.Class(
                        "px-4 py-2 rounded bg-primary text-white",
                        count >= 10 ? "opacity-50" : null),
                    text: "Increment",
                    onClick: () => setCount.Invoke(count + 1)),
            });
    }
}

// Attach the utilities the classes above are declared in, then mount onto any VisualElement
// (for example a UIDocument root).
VelvetStyleUtilities.AttachTo(rootElement);
V.Mount(rootElement, V.Component(CounterApp.Render));
```

## Core concepts

### Declarative UI

UI is described as a tree of `VNode`s built with the type-safe `V.*` factories. The tree can be
regenerated every frame; the reconciler diffs it against the previous tree and patches only the
differences, scheduling work by lane-based priority.

- **VNode construction** — type-safe trees via the `V.*` factories.
- **Functional components** — `V.Component(() => ...)` mirrors React Function Components.
- **Reconciler** — diff patching plus lane-based priority scheduling.

### Hooks

React's primary hooks, exposed in C# PascalCase. A representative sample — see
[react-migration.md §1](Packages/com.velvet.core/Documentation~/react-migration.md#1-hooks-mapping)
for the complete hook-by-hook mapping (all of `UseReducer` / `UseLayoutEffect` /
`UseInsertionEffect` / `UseMemo` / `UseTransition` / `UseDeferredValue` / `UseOptimistic` /
`UseId` / `UseImperativeHandle` / `UseSyncExternalStore`, plus semantic-difference notes):

<details>
<summary><b>A sample of the hooks, and the ones React itself does not have</b></summary>

| React | Velvet |
|-------|--------|
| `useState` | `UseState` |
| `useEffect` (post-paint async) | `UseEffect` |
| `useContext` | `UseContext` |
| `useRef` | `Hooks.UseRef<T>()` (in component) / `new Ref<T>()` (outside) |

Velvet also ships hooks with no direct React-core equivalent, covering Unity / DI / routing /
data-fetching cases the React ecosystem usually hands to third-party libraries —
`UseService<T>()` (DI resolution), `UseStore` (Zustand-style store subscription, see
[Store](#store-zustand-style) below), `UseBlocker` (React-Router-style navigation blocking),
`UseMutation` (react-query-style async-mutation lifecycle), and `UseQuery` / `UseSuspenseQuery` (react-query-style cached
queries over a `QueryClient`).

</details>

### Store (Zustand-style)

A `Store<T>` holds immutable state and notifies subscribers on change. `UseStore` binds a component
to a selected slice, re-rendering only when that slice changes:

<details>
<summary><b>A counter store and a component that reads it</b></summary>

```csharp
public sealed record CounterState(int Count);

public sealed class CounterStore : Store<CounterState>
{
    public CounterStore() : base(new CounterState(Count: 0)) { }
    public void Increment() => SetState(s => s with { Count = s.Count + 1 });
    protected override void ResetCore() => SetState(_ => new CounterState(Count: 0));
}

VNode CounterApp(CounterStore store) =>
    V.Component(() =>
    {
        var count = UseStore(store, s => s.Count);
        return V.Button(text: $"Count: {count}", onClick: store.Increment);
    });
```

</details>

### Utility-first styling

Styling is composed entirely from utility classes — no per-component USS files.

<details>
<summary><b>What the styling covers: variants, container queries, transforms and transitions</b></summary>

- **StyleUtilities** — utility classes shipped with the package.
- **`StyleClassNames.Class`** — conditional class composition.
- **`StyleRecipe` / `StyleSlotRecipe`** — variants and the slot API.
- **`StyleArbitraryValueResolver`** — arbitrary-value JIT syntax (`w-[120px]`, `scale-[1.4]`, `rotate-[45deg]`, etc.).
- **Variants** — Tailwind-style prefixes: state (`hover:` / `focus:` / `active:` / `checked:`), theme (`dark:`), responsive (`sm:` / `md:` / `lg:` / `xl:` / `2xl:`), relational (`group-` / `peer-`), and stacked (`dark:hover:`, order-independent). See [styling-variants.md](Packages/com.velvet.core/Documentation~/styling-variants.md).
- **Container queries** — `@container` (apply via `VelvetResponsive.ContainerClass`; `@container/name` to name it) marks an element a query container, and its descendants' `@sm:` … `@7xl:`, `@min-*:` and `@max-*:` variants (`@md/name:` for a named one) evaluate against **that** element's width, as in Tailwind v4. `sm:` … `2xl:` always measure the viewport. Toggling the marker in a `className` re-points descendants that are already attached.
- **Transforms & transitions** — `scale-*` / `translate-*` / `rotate-*`, `transition-*` / `duration-*` / `ease-*`. The transform utilities write the `translate` / `scale` / `rotate` properties, and `transition-transform` transitions all three together, as CSS's `transition-property: transform` does. UI Toolkit's transition of a property it can only switch, such as `flex-direction`, on an element Velvet renders is cancelled at the panel's next animation update unless `transition-discrete` applies ([motion.md](Packages/com.velvet.core/Documentation~/motion.md#discrete-properties-transition-discrete)).

</details>

### Animation (Framer Motion)

Mount / unmount and gesture animations, modeled on Framer Motion: **`V.Motion`** for an animated
element (`StyleTransition` presets, Framer-style `variants`, `whileHoverClass` / `whileTapClass`
gestures) and **`V.AnimatePresence`** for keyed enter/exit (DOM-less, with a `PopLayout` exit
mode). See [motion.md](Packages/com.velvet.core/Documentation~/motion.md) for the full guide —
variants, orchestration, springs, and the per-pose transition semantics.

### Compile-time memoization

Velvet pushes memoization to compile time rather than leaving it a runtime mechanism the way React
does:

- `[MemoizeMethod]` — partial-method-level memoization, generated by a Roslyn source generator.
- `[Component(Memoize = true)]` — whole-component caching equivalent to `React.memo`; the flag is
  woven in by the same ILPP pass that drives `[Component(Compiler = true)]`'s auto-memoization, and
  checked by the reconciler at the props-bail boundary.

See [memoization.md](Packages/com.velvet.core/Documentation~/memoization.md).

## Developer tooling

Velvet reproduces the React-ecosystem editor tooling as Unity editor windows that drive off the
live framework: a **Preview window** (**Window ▸ Velvet ▸ Preview**, the Storybook equivalent,
with Controls / Viewport / Theme / Backgrounds / Zoom / Outline / Measure addons) and **DevTools**
(**Window ▸ Velvet ▸ DevTools Inspector**, the React DevTools equivalent, with state-history time
travel). See [preview-tooling.md](Packages/com.velvet.core/Documentation~/preview-tooling.md) for
the full guide, including the headless screenshot-capture pattern for visual regression.

## JSX → V.\*

A representative sample — see
[react-migration.md §2](Packages/com.velvet.core/Documentation~/react-migration.md#2-dsl-mapping--jsx--v)
for the complete DSL mapping (`Fragment`, `Provider`, `Suspense`, `ErrorBoundary`, and more):

| React (JSX) | Velvet |
|-------------|--------|
| `<div>` / `<button>` / `<input>` | `V.Div(...)` / `V.Button(...)` / `V.TextField(...)` |
| `{cond && <X/>}` | `V.When(cond, () => V.X())` |
| `items.map(x => <X key={x.id}/>)` | `V.List(items, x => x.id, x => V.X(...))` |

## Design philosophy

Velvet's first principle is to **reproduce React's semantics as faithfully as possible**,
deviating only where a C# language constraint, a Unity environment constraint, or a clear
type-safety / GC-allocation improvement justifies it — "names match but behaviour does not" is
treated as a trap to avoid, and any drift discovered is resolved toward React.
[Compile-time memoization](#compile-time-memoization) above is where this goes furthest: React's
runtime `React.memo` / Compiler mechanism becomes ILPP weaving plus a Source Generator.

See [Packages/com.velvet.core/README.md](Packages/com.velvet.core/README.md#design-philosophy) for
the full rationale — the three pillars, and what Velvet intentionally does not do (no new UXML/USS
authoring, no runtime-object control).

<details>
<summary><b>Writing children without JSX</b></summary>

A child list is a C# array, so a long-form factory takes
`children: new VNode?[] { ... }`. The shorthand overloads take their children as `params` arguments
instead, with no array written out: `V.Div`, `V.Button`, `V.ScrollView` and `V.Custom<T>` after a
class string, and `V.Fragment(a, b)` for `<>{a}{b}</>`. Deep nesting is split the way it is in React:
extract each section into its own `[Component]` (or a private `static VNode` helper) so the entry
render lists sections instead of nesting them.

</details>

## Documentation

Framework documentation ships with the package under
[`Packages/com.velvet.core/Documentation~/`](Packages/com.velvet.core/Documentation~/):

- [Documentation index](Packages/com.velvet.core/Documentation~/README.md)
- [React migration guide](Packages/com.velvet.core/Documentation~/react-migration.md) — in-depth guide for developers coming from React
- [Styling variants & container queries](Packages/com.velvet.core/Documentation~/styling-variants.md) — the variant set (state / `dark:` / responsive / container / `group-`·`peer-` / stacked) and `@container`
- [Preview tooling](Packages/com.velvet.core/Documentation~/preview-tooling.md) — the Storybook-equivalent preview window, its addons, and screenshot capture
- [Memoization](Packages/com.velvet.core/Documentation~/memoization.md) — `[MemoizeMethod]` and component-level caching

## Repository layout

This repository is the **development project** for Velvet — a minimal Unity project that embeds the
package so it can be developed and tested in isolation.

<details>
<summary><b>The folders, what is published, and how to develop</b></summary>

```
.
├── Assets/                         # Unity project shell (URP setup, the starter sample + its tests)
├── Packages/
│   └── com.velvet.core/            # ← the Velvet package (source of truth)
│       ├── Runtime/                # framework runtime (+ colocated tests)
│       ├── Editor/                 # editor-only code
│       ├── CodeGen/                # IL post-processor (ILPP)
│       ├── TestUtilities/          # shared test helpers (dev-only; not shipped — see below)
│       ├── Generators~/            # Roslyn source-generator source (built to Runtime/Plugins)
│       ├── Samples~/               # importable samples (mirrors of the copies under Assets/)
│       └── Documentation~/         # framework documentation
└── ProjectSettings/                # Unity project settings (Unity 6000.3.23f1)
```

The package is distributed from a dedicated **`upm` branch** where its contents are placed at the
repository root (package-at-root), generated automatically by CI. Consumers install from that
branch; the `main` branch you are looking at is the full development project.

The published artifact contains only what a consumer compiles: CI strips the **developer-only**
sources during the split — every `Tests/` folder, the `TestUtilities/` assembly, and `Generators~/`
(the source generators ship as prebuilt DLLs under `Runtime/Plugins/`). `TestUtilities` is therefore
**dev-only by design**: it carries Velvet's own reconciler-level test scaffolding (NUnit-bound,
backed by internal reconciler types) and is not part of the consumer API surface. A consumer tests
its own app through the public API (`V.Mount`, hooks) and standard Unity Test Framework helpers; the
framework's internal test harness is not a shipped deliverable.

To develop: install Unity 6000.3.23f1, open this repository as a Unity project, and edit the
embedded package in place under `Packages/com.velvet.core/`. Run the test suites from
**Window ▸ General ▸ Test Runner**.

</details>

## Status & contributing

Velvet is a personal, single-maintainer project. Contributions are welcome on a best-effort
basis — see [CONTRIBUTING.md](CONTRIBUTING.md). If you need it to move faster than one
maintainer can keep up with, forking is encouraged (it's MIT).

The benchmark trend on `main` is charted at <https://s4k10503.github.io/velvet/dev/bench/>. It is for
spotting a regression between commits, not for absolute numbers;
[CONTRIBUTING.md ▸ Benchmarks](CONTRIBUTING.md#benchmarks) says how it is measured.

## License

[MIT](LICENSE) © s4k10503
