### Fixed

- A `V.VirtualList` row that stayed in view through a range change — a scroll, a resize or a render of the list's
  host — was taken off the panel and put back: its element and everything under it received `DetachFromPanelEvent`
  and then `AttachToPanelEvent`, and a throw from its detach callbacks escaped a scroll. A row the range keeps
  now stays where it is, as React leaves a keyed child that keeps its place, and only a row new to the range, or one
  a reorder of the items moves, is put at its slot.
