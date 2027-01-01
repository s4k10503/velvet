### Fixed

- A transition render of a component that is a direct child of a `V.Portal` now completes when it takes more than two
  slices. It stopped after the second one, with the rest of its output missing.
