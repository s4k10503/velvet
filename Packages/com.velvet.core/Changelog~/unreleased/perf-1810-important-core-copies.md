### Changed

- A patch of an element with important classes (`!shadow-md`, `gap-2!`, `hover:!p-2`) no longer copies a string to
  drop the marker each time it reads one of them. The marker-free form is kept after the first read.
