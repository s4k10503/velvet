### Fixed

- On an element Velvet creates, or the input box of a field it creates, that only a stylesheet of the application's
  gives a transition, the first transition of a property UI Toolkit can only switch, such as `justify-content`, is
  cancelled in the style pass that starts it, as later ones are. The element's listeners hear no transition event for
  it, a handler of the element's that stops `TransitionRunEvent` no longer keeps the old value on screen, and the next
  element rendered from the pool hears no cancel event of it.
