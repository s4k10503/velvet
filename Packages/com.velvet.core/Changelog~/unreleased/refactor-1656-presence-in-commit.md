### Changed

- AnimatePresence exit starts, the enters it starts itself, and a PopLayout exit's pin and its restore are now
  applied with the render pass's child-list writes rather than while the pass is still rendering, so the
  `onEnterComplete` of such an enter with nothing to animate runs there too.
