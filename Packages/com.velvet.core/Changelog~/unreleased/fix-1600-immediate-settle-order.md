### Fixed

- A deletion whose subtree holds content that mounts through a wrapper, such as a row of a virtual list, was
  taken down as the render reached it, ahead of the update effects of a sibling the same render had already
  updated. It now waits for the commit like other deletions, so the sibling's insertion effects run first and
  the deleted subtree's insertion and layout cleanups follow, in the order React commits them.
