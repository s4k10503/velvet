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

Against the elements, every change to the data needs code that updates the screen to match:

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

In Velvet the screen is one function, and changing the store is all an update takes:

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

Part of the code in these patterns carries state to a screen that exists separately from it. A
component's output is computed from the state, so that part goes away. Rules that are not about the
screen still belong in plain C# classes and stores.

<details>
<summary><b>What each part becomes</b></summary>

| Today | In Velvet |
|---|---|
| **MVP** — a Presenter writes each change into the View | The component returns what the View should be |
| **MVVM** — bindings, change notification and value converters | The component reads the state, and a C# expression formats it |
| **Rx, in either one** — the UI subscribes to values and disposes of the subscriptions | `UseState` and `UseStore`, which unsubscribes when the component unmounts |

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
- **Anyone assembling the rest by hand**: routing, enter and exit animation, cached queries and
  preview tooling are included.

Velvet mounts onto any `VisualElement`, so you can adopt it one screen at a time.

[Installation](#installation) · [Getting started](#getting-started) · [Core concepts](#core-concepts) ·
[Developer tooling](#developer-tooling) · [JSX → V.\*](#jsx--v) ·
[Design philosophy](#design-philosophy) · [Documentation](#documentation) ·
[Repository layout](#repository-layout)

## Requirements

**Unity 6000.3.23f1 (Unity 6.3 LTS) or newer**, the version Velvet is developed and validated on. The
Unity Package Manager resolves the package's own dependencies (`com.unity.addressables` and
`com.unity.nuget.mono-cecil`).

## Installation

Add Velvet to `Packages/manifest.json`:

```jsonc
{
  "dependencies": {
    "com.velvet.core": "https://github.com/s4k10503/velvet.git#upm"
  }
}
```

`#upm` follows the latest merge to `main`. For reproducible installs, replace it with a
[release](https://github.com/s4k10503/velvet/releases) tag — `...velvet.git#vX.Y.Z`.

Then attach the bundled utility stylesheet to the panel you mount onto. Without it, the classes the
sheet declares do nothing, and `V.Mount` logs a warning. See [setup.md](Packages/com.velvet.core/Documentation~/setup.md) for the
one-line call and the scene-reference alternative.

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

UI is a tree of `VNode`s built with the type-safe `V.*` factories, and `V.Component(() => ...)` mirrors
React Function Components. The tree can be regenerated every frame: the reconciler patches only the
differences, scheduling work by lane-based priority.

### Hooks

React's primary hooks, exposed in C# PascalCase. See
[react-migration.md §1](Packages/com.velvet.core/Documentation~/react-migration.md#1-hooks-mapping) for the complete mapping and the
semantic differences.

<details>
<summary><b>A sample of the hooks, and the ones React itself does not have</b></summary>

| React | Velvet |
|-------|--------|
| `useState` | `UseState` |
| `useEffect` (post-paint async) | `UseEffect` |
| `useContext` | `UseContext` |
| `useRef` | `Hooks.UseRef<T>()` (in component) / `new Ref<T>()` (outside) |

`UseReducer`, `UseLayoutEffect`, `UseInsertionEffect`, `UseMemo`, `UseTransition`, `UseDeferredValue`,
`UseOptimistic`, `UseId`, `UseImperativeHandle` and `UseSyncExternalStore` are there too.

Velvet also covers what the React ecosystem usually leaves to third-party libraries: `UseService<T>()`
(DI resolution), `UseStore` (Zustand-style, see [Store](#store-zustand-style)), `UseBlocker`
(React-Router-style navigation blocking), and `UseMutation`, `UseQuery` and `UseSuspenseQuery`
(react-query-style).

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

- **Conditional classes and variants** — `StyleClassNames.Class`, `StyleRecipe` and `StyleSlotRecipe`.
- **Arbitrary values** — `w-[120px]`, `scale-[1.4]`, `rotate-[45deg]`.
- **Prefixes** — state (`hover:` / `focus:` / `active:` / `checked:`), theme (`dark:`), responsive
  (`sm:` … `2xl:`), relational (`group-` / `peer-`), and stacked (`dark:hover:`, in any order).
- **Container queries** — `@container` and `@sm:` … `@7xl:`, `@min-*:` and `@max-*:`, as in Tailwind v4.
  Both are covered in [styling-variants.md](Packages/com.velvet.core/Documentation~/styling-variants.md).
- **Transforms and transitions** — `scale-*` / `translate-*` / `rotate-*`, `transition-*` / `duration-*` /
  `ease-*`. [motion.md](Packages/com.velvet.core/Documentation~/motion.md#discrete-properties-transition-discrete) covers properties that
  can only switch.

</details>

### Animation (Framer Motion)

Mount / unmount and gesture animations, modeled on Framer Motion: **`V.Motion`** for an animated
element (`StyleTransition` presets, Framer-style `variants`, `whileHoverClass` / `whileTapClass`
gestures) and **`V.AnimatePresence`** for keyed enter/exit (DOM-less, with a `PopLayout` exit
mode). See [motion.md](Packages/com.velvet.core/Documentation~/motion.md) for the full guide —
variants, orchestration, springs, and the per-pose transition semantics.

### Compile-time memoization

Components are memoized automatically at compile time, as the React Compiler does.
`[Component(Memoize = true)]` adds the equivalent of `React.memo`, and `[MemoizeMethod]` memoizes a
single method. See [memoization.md](Packages/com.velvet.core/Documentation~/memoization.md).

## Developer tooling

Editor windows that work on the live framework:

- **Preview** (**Window ▸ Velvet ▸ Preview**) — the Storybook equivalent, with Controls / Viewport /
  Theme / Backgrounds / Zoom / Outline / Measure addons.
- **DevTools** (**Window ▸ Velvet ▸ DevTools Inspector**) — the React DevTools equivalent, with
  state-history time travel.

See [preview-tooling.md](Packages/com.velvet.core/Documentation~/preview-tooling.md), which also covers headless screenshots for visual
regression.

## JSX → V.\*

See [react-migration.md §2](Packages/com.velvet.core/Documentation~/react-migration.md#2-dsl-mapping--jsx--v) for the complete mapping
(`Fragment`, `Provider`, `Suspense`, `ErrorBoundary`, and more):

| React (JSX) | Velvet |
|-------------|--------|
| `<div>` / `<button>` / `<input>` | `V.Div(...)` / `V.Button(...)` / `V.TextField(...)` |
| `{cond && <X/>}` | `V.When(cond, () => V.X())` |
| `items.map(x => <X key={x.id}/>)` | `V.List(items, x => x.id, x => V.X(...))` |

## Design philosophy

"Names match but behaviour does not" is treated as a trap to avoid: any drift from React is resolved
toward React, unless a C# or Unity constraint, type safety or GC allocation clearly justifies it. See
the [package README](Packages/com.velvet.core/README.md#design-philosophy) for the full rationale and
what Velvet intentionally does not do.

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

The guides ship with the package. Start from the [documentation index](Packages/com.velvet.core/Documentation~/README.md), or from the
[React migration guide](Packages/com.velvet.core/Documentation~/react-migration.md) if you know React.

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
│       ├── TestUtilities/          # shared test helpers (dev-only; not shipped)
│       ├── Generators~/            # Roslyn source-generator source (built to Runtime/Plugins)
│       ├── Samples~/               # importable samples (mirrors of the copies under Assets/)
│       └── Documentation~/         # framework documentation
└── ProjectSettings/                # Unity project settings (Unity 6000.3.23f1)
```

CI publishes the package to the **`upm` branch**, with its contents at the repository root, and strips
what only development needs: every `Tests/` folder, `TestUtilities/`, and `Generators~/` (the generators
ship as prebuilt DLLs under `Runtime/Plugins/`). Test your own app through the public API (`V.Mount`,
hooks) and the Unity Test Framework.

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
