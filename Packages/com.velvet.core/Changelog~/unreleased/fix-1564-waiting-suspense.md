### Fixed

- A parent render that hands back the `V.Suspense` it last rendered, from the compiler's cache or a memo, leaves the children
  it is showing its fallback for alone, as in React. It rendered them again, up to the read that was still waiting.
