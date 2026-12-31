### Changed

- The stylesheet, scale and default-family polls a mount keeps on its panel share one scheduled item, and the
  stylesheet and default-family ones rest while nothing on the panel changes, except for a check every 250 ms. A
  stylesheet edited in place on an otherwise still panel is therefore picked up within 250 ms rather than on the next
  poll. The stylesheet poll also stops once a disposal leaves nothing Velvet renders into on the panel.
