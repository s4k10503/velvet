### Fixed

- On an element Velvet renders, a transition of a font follows CSS. A change of family or of italic, and of the legacy
  `-unity-font`, shows at once unless `transition-discrete` applies, and a change of weight or width changes face
  where the interpolated value starts matching it, passing through any registered face between the two. UI Toolkit
  switched each of them partway through the transition.
