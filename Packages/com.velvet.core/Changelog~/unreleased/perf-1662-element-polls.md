### Changed

- The theme-variable poll a mount keeps, and the one that carries a document's stylesheets and classes to its portal
  panels, run from their panel's shared scheduled item and rest while nothing on the panel changes, except for a check
  every 250 ms. A theme stylesheet edited in place on an otherwise still panel is therefore picked up within 250 ms
  rather than 100. The second also stops while the document has no portal panel open.
