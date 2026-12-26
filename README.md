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

Velvet is for you if you are one of these:

- **Web / React developers**: write Unity UI with near-zero learning cost — your React mental model
  (components, hooks, props, context, a Zustand-style store) transfers directly.
- **Anyone tired of state/UI desync**: "UI is a pure function of state" structurally removes a whole
  *class* of bugs, because the reconciler makes the tree match the state.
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

**Unity 6000.3.23f1 (Unity 6.3 LTS) or newer.** Velvet is developed and validated on 6000.3.23f1. The
Unity Package Manager resolves the registry dependencies (`com.unity.addressables` and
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

UI is a tree of `VNode`s built with the type-safe `V.*` factories, and `V.Component(CounterApp.Render)`
places a component in it, as `<CounterApp/>` does. The tree can be regenerated every frame: the reconciler patches only the
differences, scheduling work by lane-based priority.

<a id="store-zustand-style"></a>

| Feature | What it gives you | Guide |
|---|---|---|
| **Hooks** | React's primary hooks in C# PascalCase, plus `UseService<T>()` for DI | [Hooks mapping](Packages/com.velvet.core/Documentation~/react-migration.md#1-hooks-mapping) |
| **Store** | A Zustand-style `Store<T>`; `UseStore` re-renders only when the selected slice changes | [Shared state](Packages/com.velvet.core/Documentation~/react-migration.md#5-2-shared-state--store--usestore-zustand-style) |
| **Data fetching** | `UseQuery`, `UseSuspenseQuery` and `UseMutation`, after react-query | [Async mutations](Packages/com.velvet.core/Documentation~/react-migration.md#1-2a-async-mutations--hooksusemutation), [Cached queries](Packages/com.velvet.core/Documentation~/react-migration.md#1-2b-cached-queries--hooksusequery) |
| **Styling** | Tailwind-style utility classes, with no USS file per component: `w-[120px]`, `hover:`, `dark:`, `md:`, `group-`, `@container` | [Styling](Packages/com.velvet.core/Documentation~/react-migration.md#4-styling-mapping), [variants](Packages/com.velvet.core/Documentation~/styling-variants.md) |
| **Animation** | `V.Motion` and `V.AnimatePresence`, modeled on Framer Motion: enter, exit, gestures and springs | [Motion](Packages/com.velvet.core/Documentation~/motion.md) |
| **Routing** | React Router's data router, with loaders and navigation blocking | [Routing](Packages/com.velvet.core/Documentation~/routing.md) |
| **Memoization** | Each `[Component]` method is memoized automatically at compile time, the way the React Compiler does it | [Memoization](Packages/com.velvet.core/Documentation~/memoization.md) |

Drag and drop, focus, portals, virtual lists, particles and the rest are in the
[documentation index](Packages/com.velvet.core/Documentation~/README.md).

## Developer tooling

Two editor windows work on the live framework: **Preview** (**Window ▸ Velvet ▸ Preview**), the Storybook
equivalent, and **DevTools** (**Window ▸ Velvet ▸ DevTools Inspector**), the React DevTools equivalent
with state-history time travel. See [preview-tooling.md](Packages/com.velvet.core/Documentation~/preview-tooling.md).

## JSX → V.\*

See [react-migration.md §2](Packages/com.velvet.core/Documentation~/react-migration.md#2-dsl-mapping--jsx--v) for the complete mapping
(`Fragment`, `Provider`, `Suspense`, `ErrorBoundary`, and more):

| React (JSX) | Velvet |
|-------------|--------|
| `<div>` / `<button>` / `<input>` | `V.Div(...)` / `V.Button(...)` / `V.TextField(...)` |
| `{cond && <X/>}` | `V.When(cond, () => V.X())` |
| `items.map(x => <X key={x.id}/>)` | `V.List(items, x => x.id, x => V.X(...))` |

## Design philosophy

"Names match but behaviour does not" is treated as a trap to avoid: drift is resolved toward React.
See the [design philosophy guide](Packages/com.velvet.core/Documentation~/design-philosophy.md) for the full rationale,
when Velvet does deviate, and what it intentionally does not do.

## Documentation

The guides ship with the package. Start from the [documentation index](Packages/com.velvet.core/Documentation~/README.md), or from the
[React migration guide](Packages/com.velvet.core/Documentation~/react-migration.md) if you know React.

## Repository layout

This repository is the **development project** for Velvet — a minimal Unity project that embeds the
package so it can be developed and tested in isolation.

<details>
<summary><b>The folders</b></summary>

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

CI publishes the package from here to the **`upm` branch**, without the folders only development needs.
`TestUtilities/` is one of those: test your own app through the public API and the Unity Test Framework.
[CONTRIBUTING.md](CONTRIBUTING.md#local-development) covers how to open the project and run its tests.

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
