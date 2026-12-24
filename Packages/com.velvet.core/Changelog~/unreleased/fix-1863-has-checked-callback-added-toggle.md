### Fixed

- A `has-[:checked]:` element now follows a toggle that a callback of yours adds while Velvet is writing the
  tree, such as one added from `AttachToPanelEvent`. Before, setting that toggle with
  `SetValueWithoutNotify` left the payload as it was until something else re-read the element.
