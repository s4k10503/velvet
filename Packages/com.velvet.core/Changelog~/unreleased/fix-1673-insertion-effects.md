### Fixed

- In an update that renders in one pass and mounts no Portal, WorldSpace panel or `z-*` element, the topmost component
  newly mounted into an existing element (no new component, Provider, Suspense or Fragment between it and that element,
  and not a virtualized list's row) has its elements placed there after the insertion effects of the components inside
  it and before its own, as React does.
- Under StrictMode, the second setup of a mounted tree's effects runs once the whole commit's effects have, over each
  newly placed subtree together, and detaches and attaches its refs as well, as React does.
