# Velvet

**A React-style declarative UI framework for Unity UI Toolkit.**

Velvet ports a React-style, utility-first styling development experience onto Unity UI Toolkit. It ships with a Virtual DOM, Reconciler, Hooks, and utility-first styling so that the UI Toolkit primitives can be driven entirely from C#. The [repository README](https://github.com/s4k10503/velvet#readme) shows one screen written directly against UI Toolkit and again in Velvet.

---

## Getting started

The repository README covers [installation](https://github.com/s4k10503/velvet#installation) and a
[first component](https://github.com/s4k10503/velvet#getting-started).
[setup.md](./Documentation~/setup.md) covers the stylesheet each panel needs.

---

## Design philosophy

### Match React's behaviour; deviate only where deviation is a clear improvement

Velvet's first principle is **"reproduce React's semantics as faithfully as possible."** Naming, hook behaviour, Context propagation, Suspense, Error Boundary, Lane priority, and so on are designed to align with React's behaviour by default.

Velvet intentionally diverges from React only when **the improvement is clearly justified**, for example:

- **C# language constraints**: PascalCase identifiers, JSX-less factory style, etc.
- **Unity environment constraints**: `refCallback` for direct `VisualElement` access, bridging the UI Toolkit event model
- **Type safety / GC-allocation reductions**: stricter constraints than React's spec when warranted, plus compile-time code generation (a Source Generator and ILPP weaving)

"Names match but behaviour does not" is treated as **a trap to avoid**: any drift discovered is resolved in the direction of React's behaviour.

### The three pillars

#### 1. Declarative UI (React)

The UI is described as the pure-function output of state. The VNode tree may be regenerated every frame; the Reconciler diffs and applies only the changes to the VisualElement tree.

The [React migration guide](./Documentation~/react-migration.md) maps React's hooks and JSX to Velvet,
[motion.md](./Documentation~/motion.md) covers animation, and
[memoization.md](./Documentation~/memoization.md) covers the compile-time memoization.

#### 2. Utility-first styling

Styling is composed entirely from **utility classes**. Per-component CSS files are not used.

The [styling mapping](./Documentation~/react-migration.md#4-styling-mapping) covers how classes are composed.

#### 3. Unity UI Toolkit (UIToolkit)

The runtime substrate is UI Toolkit itself. Velvet does not replace UI Toolkit — it is a thin abstraction that swaps the authoring layer. `VisualElement` / `Button` / `Label` / `TextField` and friends are the targets of Velvet's factory functions.

---

## Things Velvet intentionally does NOT do

### No new UXML authoring

UI structure is described **exclusively in C# VNode trees**. The UI Builder + UXML editing workflow is not adopted.

**Why:**

- JSX-equivalent constructs (conditionals, loops, variable references) collapse when expressed in UXML
- Avoids data binding + event handlers being scattered across both C# and UXML (double-bookkeeping)
- Static checking and type safety from the Source Generator take precedence

### No new USS authoring

Styling is **expressed only through the utility classes passed to `className`**. Creating new `.uss` files in the project is forbidden by convention.

**Why:**

- Aligning with utility-first philosophy ("don't write CSS") eliminates the naming, scoping, and decay problems wholesale
- Styling that utility classes cannot express is consolidated as token extensions on the package side
- Component-local CSS clashes with the utility-first philosophy and is therefore not adopted

[Styling conventions](./Documentation~/react-migration.md#4-2-styling-conventions-important) lists what
to use instead, in order.

### No runtime-object control

Velvet is dedicated to the UI layer. Avatar control, camera, physics, and input processing belong to separate architectures and do not flow through Velvet's VNode / Reconciler.

---

## Documentation

See the [documentation index](./Documentation~/README.md) for every guide.

---

## License

[MIT](LICENSE.md) © s4k10503
