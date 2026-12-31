### Fixed

- A focused element inside the children a `V.Suspense` hides blurs at the panel's next layout pass, as in a browser,
  rather than inside the commit that hides them: its `focusout` and `blur` handlers run once, after the commit, and
  children revealed before that pass keep the focus, `UseFocusRing` included.
- A contained focus scope that a `V.Suspense` hides no longer pulls the focus back to its hidden elements on each
  frame, and a scope still shown gives the focus to a member that is shown rather than to one a `V.Suspense` hides.
  Once revealed, the scope pulls the next focus that lands outside it back in, in a panel its own mounted tree
  renders into, and one that lost its focus to the hide and closes with nothing focused gives the focus back under
  `restoreFocus`.
- Tab moves on past what a `V.Suspense` hides instead of losing the focus to it.
- `UseFocusRing` clears its state when the focused element unmounts inside a `ListView`, whose panel names the list as
  its focused element.
