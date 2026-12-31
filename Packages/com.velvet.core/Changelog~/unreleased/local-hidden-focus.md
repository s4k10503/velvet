### Fixed

- A focused element inside the children a `V.Suspense` hides blurs at the panel's next layout pass, as in a browser,
  rather than inside the commit that hides them: its `focusout` and `blur` handlers run once, after the commit, and
  children revealed before that pass keep the focus.
