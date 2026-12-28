### Fixed

- `active:`, `whileTapClass`, `group-active:` and `peer-active:` light when a `V.Button`, or anything inside one, is
  pressed. The button's own click handling stops the press, and no state on the button or above it was ever lit.
  Fields such as `V.Toggle`, `V.Slider` and `V.TextField` light their ancestors too.
- A handler that stops a pointer or focus event no longer keeps `hover:`, `active:`, `focus:`, their `group-`, `peer-`
  and `has-` forms or the `while*` classes from lighting or going off, as no listener does in a browser.
- `active:` and `whileTapClass` hold until the pointer is released, wherever that is, as in a browser and in Framer
  Motion. They went off when the pointer was dragged off the element. A touch that starts to scroll ends them.
- `whileTapClass` answers the primary button and the first touch only, and Enter held on the focused element. Space held
  on a focused button or toggle lights its `active:`.
- A `group-active:` or `peer-active:` element that mounts while its source is pressed lights at once.
