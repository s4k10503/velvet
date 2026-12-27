### Fixed

- A row a commit moves, and a new element with no component of its own, goes into its container at its own turn, as React
  places it. The insertion effects and layout cleanups of the component a move takes along, and the ref cleanup of an
  element, run with that row in place, and those of a component behind a new element find the element. Before, moved rows
  and such elements went in behind every turn of their container.
- The insertion effects of the components in a new Fragment, Provider or Suspense run before any of its rows is in the
  tree, as React places such a construct whole. Before, the rows of a new Fragment or Suspense went in one by one.
- When one parent, or one removed Portal, deletes several rows, each is out of the tree before the cleanups of the next
  one run. Before, the cleanups of all of them ran first.
- A deleted row with a `z-*` or `order-*` class leaves the panel in tree order with its deleted siblings, as React removes
  them. Before, it left behind them.
- An element whose `z-*` or `order-*` class reads a custom property restacks where the property is declared by another
  root around its own and changes in that root's render. Before, it kept its old place until its own root next rendered.
