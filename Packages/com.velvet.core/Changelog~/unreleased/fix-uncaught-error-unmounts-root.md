### Fixed

- An exception a `Hooks.UseImperativeHandle` factory threw was thrown out of the update that committed it instead of
  reaching an error boundary. With no boundary above it the tree stayed mounted, and a factory that queued its
  component's own update before throwing could have the root throw it again on later frames. The nearest error
  boundary now takes it, as React's does for `useImperativeHandle`; with none, the whole tree unmounts and the error
  is reported once to `MountOptions.OnUncaughtError`. A parent's layout effect running later in the same commit reads
  an empty ref.
- A layout effect or a `refCallback:` writing a new value on every commit — to a `Hooks.UseState` or `Hooks.UseReducer`
  state, or to a store a `Hooks.UseStore` or `Hooks.UseSyncExternalStore` reads — had its update dropped at the 51st
  pass and "Maximum update depth exceeded" thrown out of the update, reaching no error boundary and leaving the tree
  mounted. The update that passes the limit now throws it where it is made, as React's does, so the nearest error
  boundary takes it, and with none the whole tree unmounts and the error is reported once to
  `MountOptions.OnUncaughtError`. The component the update was for still renders it. The same now holds for a
  `Hooks.UseSyncExternalStore` whose `getSnapshot` returns a new value on every read: the check it runs after each
  commit had thrown the error out of the update at the limit.
