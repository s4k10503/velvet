### Fixed

- An exception a `Hooks.UseImperativeHandle` factory threw was thrown out of the update that committed it instead of
  reaching an error boundary. With no boundary above it the tree stayed mounted, and a factory that queued its
  component's own update before throwing could have the root throw it again on later frames. The nearest error
  boundary now takes it, as React's does for `useImperativeHandle`; with none, the whole tree unmounts and the error
  is reported once to `MountOptions.OnUncaughtError`. A parent's layout effect running later in the same commit reads
  an empty ref.
