### Fixed

- When a read under a `V.Suspense` resolved or suspended, the component that renders the `V.Suspense` rendered
  again, along with what it renders outside it. It no longer renders for that, and a component kept hidden behind
  the fallback that nothing changed for does not render again on reveal.
- A Suspense reveal attached a ref inside a component it did not render again as though the component that owns the
  Suspense had rendered it, so it could run out of order with that component's layout effects and the refs around it.
