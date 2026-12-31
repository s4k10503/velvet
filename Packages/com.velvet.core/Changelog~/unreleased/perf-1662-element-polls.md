### Changed

- The theme-variable poll a mount keeps, and the one that carries a document's stylesheets and classes to its portal
  panels, run from their panel's shared scheduled item and rest while nothing on the panel changes, except for a check
  every 250 ms. On an otherwise still panel, a theme stylesheet edited in place is therefore picked up within 250 ms
  rather than 100, and an edit in place that changes what a document's stylesheet imports reaches its portal panels
  within 250 ms rather than on the next frame. The second also stops while the document has no portal panel open.
