### Fixed

- `mbs-*`, `mbe-*`, `pbs-*`, `pbe-*`, `inset-s-*`, `inset-e-*`, `inset-bs-*` and `inset-be-*` follow a project's
  `--spacing` and `--spacing-<name>`, negative margins and insets included, as `ms-*` and `start-*` do. They kept the
  default 4px scale, and a named step such as `pbs-gutter` did nothing.
- `pbs-*` and `pbe-*` on a text or dropdown field pad its input box, as `ps-*` and `pt-*` do, rather than the outer
  control.
