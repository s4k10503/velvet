### Fixed

- On an element Velvet renders, a transition of a property UI Toolkit can only switch that only an application
  stylesheet, or an application's own inline `transition-property`, gave the element sends it no transition event, as
  CSS sends none under `transition-behavior: normal`, and an application handler that stops `TransitionRunEvent` no
  longer leaves such a transition switching partway through.
