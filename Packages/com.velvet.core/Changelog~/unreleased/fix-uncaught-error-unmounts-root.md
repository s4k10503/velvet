### Fixed

- An exception a `Hooks.UseImperativeHandle` factory threw was thrown out of the update that committed it instead of
  reaching an error boundary. With no boundary above it the tree stayed mounted, and a factory that queued its
  component's own update before throwing could have the root throw it again on later frames. The nearest error
  boundary now takes it, as React's does for `useImperativeHandle`; with none, the whole tree unmounts and the error
  is reported once to `MountOptions.OnUncaughtError`. A parent's layout effect running later in the same commit reads
  an empty ref.
- A layout effect or a `refCallback:` writing a new value to a `Hooks.UseState` or `Hooks.UseReducer` state on every
  commit had its update dropped at the 51st pass and "Maximum update depth exceeded" thrown out of the update,
  reaching no error boundary and leaving the tree mounted. The setter that passes the limit now throws it where it is
  called, as React's `setState` does, so the nearest error boundary takes it, and with none the whole tree unmounts and
  the error is reported once to `MountOptions.OnUncaughtError`.
