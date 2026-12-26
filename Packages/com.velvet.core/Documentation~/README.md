# Velvet documentation

Design and usage guides for **Velvet**, a React-style declarative UI framework for Unity UI Toolkit.
For the package overview and installation instructions, see the repository root README.

## Start here

Import the **Starter App** sample from the package's Samples section in Package Manager, open
`StarterApp.unity` and press Play. It is the shortest path to a running screen: a `UIDocument`, a
`PanelSettings`, the stylesheet call and `V.Mount`, already assembled, over a two-route app with a
store, hooks, hover variants and transitions. Its own `README.md` maps each file to the part it plays.
The guides below go deeper on one subject each; [setup.md](setup.md) is the one to read next.

## Guides

| File | Contents |
|------|----------|
| [design-philosophy.md](design-philosophy.md) | When Velvet deviates from React, what it is built on, and what it leaves out |
| [setup.md](setup.md) | Attaching the bundled utility stylesheet to a panel, and what works without it |
| [react-migration.md](react-migration.md) | React, Zustand and TanStack Query APIs mapped to Velvet: hooks, stores, queries, mutations, JSX, events, lifecycle and styling |
| [async.md](async.md) | `VelvetTask`: awaiting, continuations and threads |
| [memoization.md](memoization.md) | `[MemoizeMethod]`, and the automatic memoization of `[Component]` bodies |
| [routing.md](routing.md) | React Router parity: routes, loaders, actions, navigation and pending UI |
| [styling-flexbox-and-gap.md](styling-flexbox-and-gap.md) | Flexbox direction, gap, `order-*` and the spacing between children |
| [styling-pointer-events.md](styling-pointer-events.md) | `pointer-events-none` / `pointer-events-auto` and click-through subtrees |
| [styling-z-index.md](styling-z-index.md) | Paint order among siblings: `z-*` |
| [styling-variants.md](styling-variants.md) | Variant prefixes (`hover:`, `dark:`, `md:`, `group-`, …), their precedence, and container queries |
| [styling-colors.md](styling-colors.md) | Theme tokens and the colour grammar |
| [styling-arbitrary-lengths.md](styling-arbitrary-lengths.md) | Bracketed lengths, their units and math functions, and which of two classes wins |
| [styling-custom-properties.md](styling-custom-properties.md) | CSS custom properties, `var()` and arbitrary properties |
| [styling-gradients.md](styling-gradients.md) | Linear, radial and conic gradients |
| [styling-backgrounds.md](styling-backgrounds.md) | Background image repeat, position and nine-slice, and `StyleOverrides` |
| [styling-shadows.md](styling-shadows.md) | Box shadows |
| [styling-filters.md](styling-filters.md) | Filters, backdrop filters and custom filters |
| [drag-and-drop.md](drag-and-drop.md) | dnd-kit parity: draggables, droppables and sortable lists |
| [focus.md](focus.md) | React Aria parity: focus scopes, focus rings and focus order |
| [scene-view.md](scene-view.md) | `V.SceneView`: a camera's output as an element |
| [routing-blockers.md](routing-blockers.md) | Blocking a navigation with `Hooks.UseBlocker` |
| [virtual-list.md](virtual-list.md) | react-window parity: `V.VirtualList` |
| [portals.md](portals.md) | Portals, screen-space layers, world-space panels and anchored elements |
| [particles.md](particles.md) | `V.Particles`: particle systems and VFX Graph effects inside the UI, and the `UseFrame` hook |
| [motion.md](motion.md) | Framer Motion parity: variants, enter and exit, orchestration, springs and gestures |
| [preview-tooling.md](preview-tooling.md) | The Preview window (Storybook), DevTools, and screenshot capture |
| [player-builds.md](player-builds.md) | What the package adds to a built player |
| [fonts.md](fonts.md) | Font utilities, the font registry and text utilities |
