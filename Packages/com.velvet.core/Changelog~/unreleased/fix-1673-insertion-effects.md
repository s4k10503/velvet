### Fixed

- A component mounted into an existing element has its elements placed there before its own insertion effects run,
  and after those of the components inside it, as React does.
- Under StrictMode, the second setup of a mounted tree's effects runs once the whole commit's effects have, over each
  newly placed subtree together, and detaches and attaches its refs as well, as React does.
