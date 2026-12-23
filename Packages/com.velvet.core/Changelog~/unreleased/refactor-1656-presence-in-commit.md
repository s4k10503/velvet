### Changed

- AnimatePresence exit and enter starts, and a PopLayout exit's pin and its restore, are now written where the
  render pass applies its child-list writes rather than while it is still rendering: a component rendered later
  in the same pass no longer sees them, and `onEnterComplete` of an enter with nothing to animate runs there.
