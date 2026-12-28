### Fixed

- The components inside a `V.Portal(layer:)` or a `V.WorldSpace` keep their state, refs and effects where the engine
  replaces the host's panel, as when its `UIDocument` is disabled and enabled again, and where a scene unload destroys
  the host and the next patch rebuilds it. They were unmounted and mounted again. The children now sit in an element
  Velvet adds under the root of the host's `UIDocument` rather than in that root itself.
- Patching a layer portal or a `V.WorldSpace` while its host's `UIDocument` is disabled no longer throws.
- The `PanelSettings` of a host a scene unload destroyed are destroyed with the rebuild instead of kept.
- `hover:`, `active:`, `focus:`, `focus-visible:` and `has-[:focus]:`, the `whileHover`, `whileTap` and `whileFocus` classes and
  `UseFocusRing` go off when their element moves to another panel. They stayed on until the next event reached it.
