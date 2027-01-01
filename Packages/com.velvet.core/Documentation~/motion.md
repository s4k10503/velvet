# Motion & AnimatePresence: the Framer Motion parity guide

`V.Motion` and `V.AnimatePresence` model [Framer Motion](https://www.framer.com/motion/)'s
declarative animation API on Unity UI Toolkit. This guide covers the variant-driven feature set:
labels and inheritance, mount enters, exits and `PopLayout`, orchestration
(`staggerChildren` / `delayChildren` / `when`), per-property transition overrides, spring physics,
exact cubic-bezier easing and repeating a play — plus the transition semantics that tie them together: **the node's
own config as the default a pose overrides** (and the instant opt-out; see the last section).

The `StyleTransition` presets (`Fade`, `SlideUp`, `SlideDown`, `SlideLeft`, `SlideRight`, `ScaleIn`,
`FadeSlideUp`) are passed as `V.Motion`'s `transition:`; a Motion with no variants takes `Fade` when it is omitted.
`whileHoverClass` / `whileTapClass` name the classes a gesture applies. Everything below uses **variants**. The classes a play applies while it runs apply every utility a className does — see
[styling-variants.md](styling-variants.md#payloads-velvet-realises-itself). While a play shows its classes,
on any driver, they outrank the element's own utilities, bracket values and `StyleOverrides`, a divider's or
space margin's value on the same edge and variant payloads, as a CSS animation's declarations do, and lose
to an important utility, behind a variant or not. A gesture channel (`whileHoverClass`, `whileTapClass`,
`whileFocusClass`, `whileDraggingClass`) outranks them but an exit's, as Framer Motion's `variantPriorityOrder`
ranks gesture states above `animate` and below `exit`: a property such a class sets stays where it puts it while
the state is on, on every driver, a play other than an exit starting during the state leaves it out, and a
Spring or Bezier play still running as the state ends moves it on from where the state left it, and a value no driver
reads back to the pose once, in one pass of the play;
styling-variants.md's *Class channels that are not variants* owns the ranking. A variant's classes go on outranking the Motion's own `className` once its play ends, its `hover:` and other variants
and the `[&>*]:` classes of its container included, as the style Framer Motion writes a value to outranks a class: `opacity-50` in
the `className` shows only in a pose that gives no opacity, whatever the `className` turns to meanwhile. An important
utility of the Motion's own still wins. A pose's own `hover:` shows over the pose's plain class. A class of your own
stylesheet takes the same rank in each of these places, value by value: the order is one among the classes the element
carries and its inline values, and a rule that names none of those classes stays outside it. A rule for
`.card:hover` or `.dark .card` shows while it matches, and leaves the value to the next rank while it does not.

## Variants & labels

A variant map names poses; `initial` / `animate` / `exit` select them by label, exactly like Framer's
`variants` / `initial` / `animate` / `exit`. Each entry is a `MotionVariant` — a utility-class string
plus an optional transition of its own — and a bare `string` converts implicitly, so a pose that
takes the Motion's `transition:` is written as the class string alone:

```csharp
static readonly Dictionary<string, MotionVariant> s_fade = new()
{
    ["hidden"]  = "opacity-0 translate-y-8",
    ["visible"] = "opacity-100",
};

V.Motion(key: "card", className: "w-24 h-24 rounded-xl bg-sky-500",
    variants: s_fade, initial: "hidden", animate: "visible",
    transition: new StyleTransitionConfig { DurationSec = 0.4f });
```

A pose is a *class delta*: classes present in the resting variant and absent from another are
removed/added on swap, and anything not mentioned falls back to the element's base `className`.

A tween temporarily replaces the element's inline transition duration and easing, and its transition
delay only where that tween sets one. When it finishes or is interrupted, it restores the element's
own lists, including a `duration-[...]` value; an exit interrupted on a panel hands its timing on to
the reversal that plays it back, and the restore waits until that reversal ends. When Velvet next writes or
releases a tween's timing, a slot whose keyword or list entries differ from the value the tween timing
last wrote there is taken as code's: it becomes the element's own, and the tweens already playing stop
supplying that slot until one of them writes it again. An identical reassignment, or a change undone
before that observation, is not taken. If tween plays overlap on one element, each slot holds the value
of the latest one still playing that wrote it, and the end of the last restores the element's own
lists.

**Label inheritance (Framer's variant propagation):** a Motion naming none of `animate`, `initial` and
`exit` follows the nearest ancestor Motion's active label and takes that ancestor's `initial` label with
it. A Motion naming any of the three takes neither, as Framer treats a Motion naming any variant label
as controlling its own; one naming only an `initial` rests at that pose. A coordinator can therefore
flip one label and drive a whole subtree of inheriting children — that is also what orchestration
staggers (below), as the coordinator mounts as well as on a change, whether or not it has a pose of its own for the label.

## Enter on mount (`initial` → `animate`)

Any Motion that declares its own `animate` plus a resolvable `initial` label plays a mount
enter — **standalone, no `AnimatePresence` required** (Framer parity: `initial` / `animate` work
on any `motion.*` element). The element mounts showing `variants[initial]`, then transitions to
`variants[animate]` and rests there.

- An inherited label drives the enter too, a presence's keyed child included: an inheriting Motion mounts
  at its own pose for the inherited `initial` label and enters to its pose for the inherited `animate` one. One
  mounting with an entering parent enters in the slot the parent's transition orchestrates for it (see
  *Orchestration*); one mounting under a parent already mounted enters on its own.
- An `initial` pose applying no class starts the enter from the Motion's own classes, the way a
  Framer `initial` naming no value starts each value from the one it already has.
- A Motion that resolves no `initial` label, its own or inherited, enters from the same place: the look it has
  without its variant classes. Its `animate` pose applying no class leaves nothing to enter to. `enterOnMount:
  false` mounts a Motion, and the Motions below it across a presence, at their resting pose with no enter, as
  Framer's `initial={false}` does; `transition: StyleTransitionConfig.None` does the same for a single Motion.
- A `Tween` enter swaps to its `animate` pose, once any stagger has passed, at the first scheduler update after the
  panel has styled the element at its `initial` pose; a `Tween` exit of an element not yet styled waits the same way
  for the pose it starts from. On an element styled before, an enter's `initial` pose takes effect with no transition,
  as a CSS from-class does, and the transition starts from it. A `Tween` exit under a preset or a variant, a swap
  between `animate` labels, the enter replayed for a child re-added mid-exit, and a `Tween` exit replacing an enter
  that has not finished start from the pose the element shows, on a driven clock too; a preset's exit-from classes
  are not applied. An exit replacing an unfinished enter holds the opacity, translate, scale, rotation, size, color,
  filter and backdrop it names where the enter had brought them until its stagger and delay have passed, and exits
  from there on its own timing, one it leaves where the enter was taking it included; what it does not name runs on to
  where the enter was taking it, whichever transition type either has: on the enter's own timing, a paint layer and a skew
  among it, and the slot the enter still waits for. That
  holds value by value, so an exit that changes the left padding of a `p-16` leaves the other three sides to go on, one
  that moves a translate or a scale along x leaves it to go on along y, and an application's class counts for what its
  stylesheet rules write. An exit to a translate an application's class writes takes both axes of it from the enter.
  A label change, or the enter replayed for a child re-added mid-exit, holds the opacity, translate, scale,
  rotation, size, color, filter and backdrop it changes the same way, and leaves a value neither of its poses names, one
  axis of a translate or a scale among them, and a value both of them give, to run on; a label change made before an earlier one's swap ran waits at the pose that one was leaving. An exit cancelled
  before it starts leaves the values it held to go on from there to rest. A panel that updates its
  scheduler without styling the element has it styled 16 ms of the panel's clock after the stagger, ahead of the swap.
  A play on an element with a transition still running goes on from the value it has reached. One that takes a
  value back to where that transition started takes its own whole duration, as in Framer.
- Inside `AnimatePresence`, the presence can withhold enters: `V.AnimatePresence(initial: false, …)`
  suppresses them for the children its first render mounts, like Framer's `<AnimatePresence initial={false}>`
  (see *Exits* below).

## Exits (`AnimatePresence`)

`V.AnimatePresence` keeps a removed keyed child mounted as a *ghost* until its exits finish,
then removes it and fires `onExitComplete` (once, cancelled exits excluded):

```csharp
V.Div(name: "row", className: "flex flex-row gap-x-2", children: new VNode[]
{
    V.AnimatePresence(key: "presence", onExitComplete: OnRowSettled, children: items),
});
```

- An exit's start, and the enter `AnimatePresence` itself starts, are recorded with the render pass's
  child-list writes and applied with them, not written as the render reaches them. A transition that parks
  starts none until the whole of it commits.
- A removed child leaves on a render after the one that removed it, never in that render, as Framer's
  `AnimatePresence` drops a child only on the render its exit's completion asks for. A child with nothing to
  animate — no `V.Motion`, or a `StyleTransitionConfig.None` or zero-duration exit with no delay to wait,
  or an `exit` pose whose values the child already rests at — stays for the commit that
  removed it, and its exit completes in the passive-effect flush after that render, which runs after the layout
  effects of its commit: Framer completes a child holding no motion component from `PresenceChild`'s effect, and
  a motion component's exit with nothing to animate from that exit's promise. A removal that render never
  committed completes nothing, and the next render that still removes the child completes it after its commit.
- Under `AnimatePresenceMode.Wait`, while any removed child is exiting, the presence renders the exiting children
  alone, as Framer's `mode="wait"` does: a present child is not rendered until the render that drops them, one
  already mounted unmounting with no exit of its own and mounting again with its enter. A child with nothing to
  animate holds them back for that one render.
- `onExitComplete` runs when the last removed child's exit completes, ahead of the render that drops it: the
  passive-effect flush above, or the end of the last exit's animation. An error it throws goes to the nearest
  error boundary at or above the component rendering the presence, except where an exit played or the child
  whose exit completed last holds a `V.Motion`: Framer calls it from that exit's promise, so no boundary takes it
  and it is logged. The exits one render leaves with nothing to animate complete in Framer's order: a Motion whose
  exit names no target, or one an exit of no duration and no delay reaches at once, completes
  from its promise, and a child holding no Motion from its effect. A removal from a discrete event (the Urgent
  lane) settles the effects first, as React flushes the passive effects of a synchronous commit before any promise
  reaction runs; any other removal settles the promises first. Tree order within each. Disposing the mounted tree
  first completes an exit still waiting on the passive-effect flush, as React flushes a root's pending passive
  effects before the render that unmounts it. A presence that leaves the tree while exits play, disposed with it
  or no longer rendered by its parent, completes those exits as it goes and its `onExitComplete` runs once, as
  Framer lets them play out and then calls it. An exit also waiting on a `layoutId` landing stays owed: Framer
  removes a relegated node only through its lead's layout animation, which no longer reaches it once it unmounts.
  An error from
  a Motion's `onEnterComplete` reaches no boundary and is logged, as Framer's `onAnimationComplete` runs in a
  promise.
- **DOM-less:** the presence emits no wrapper element — children expand directly into the
  parent, so put `flex` / `gap-*` / wrapping on the parent.
- Two children given the same key both render, under a warning. A later render in which the repeats keep
  their relative order keeps each of them. When fewer children with that key remain, the surplus repeats leave
  at once without playing an exit, and the earlier ones keep their instances.
- **Framer's splice semantics:** while a ghost exits, surviving siblings keep their positions;
  the ghost holds its slot until the exit completes (the default `Sync` mode).
- Re-adding a key mid-exit, with the same node or a new one, cancels the exit and plays the `animate` pose from what the element shows, as Framer does
  once `exit` lets go of the values it moved: on that pose's own transition and delay, its children again in the
  stagger it gives them, with `onEnterComplete` once it is back. This leaves out the children of a `V.Suspense` that waits in that
  render. A Motion of
  the key whose own exit had ended while the key waited for another comes back the same way. Inline geometry the exit pose had overwritten comes
  back with it.
- A key whose Motion is created again while the key stays, as an `elementType` change does, enters
  again, unless `initial: false` still withholds that key's enter (below).
- **What an exit animates:** under the default Tween driver, any USS-transitionable property the
  pose swap changed animates — `transition-property: all` picks up the whole class delta, not a
  fixed channel set; *Discrete properties* below says which of those properties land instead.
  Spring and cubic-bezier exits drive the channels they can resolve a number
  for out of the class strings; *Driven channels* below is the single list of what that covers and
  what it deliberately leaves out. A `skew-x-*` / `skew-y-*` angle animates on every driver. UI Toolkit's
  transition cannot draw one, so the Bezier driver does under a `Tween`: it draws the scale, the rotation and the
  paint layers with the angle, and the transition moves the rest of the pose.
- **A removed child's exits play however deep their Motion sits** — behind a component,
  `V.Memoized` or `V.Suspense`, or inside another element or Motion: a Motion plays the `exit` it
  declares, or one it inherits from the Motion above it the way an `animate` label is inherited, and
  the child stays mounted until the last of those exits completes. A coordinator's exit pose staggers
  its inheriting children's exits with its `StaggerChildrenSec`, `DelayChildrenSec` and `When`,
  numbered as *Orchestration* below numbers a label change. The children of an inner
  `V.AnimatePresence` are that presence's, as in Framer without `propagate`; see *Propagating a removal
  to an inner presence* below for `propagate: true`. `initial: false`
  suppresses the mount enter of every Motion that mounts under a child the presence's first render
  created, a `V.Portal`'s and a later render's included, for as long as that child stays, as Framer's
  `PresenceChild` keeps the `initial` it was created with; an inner presence's children answer to that
  presence.
- The presence's own enter, and the classic exit a Motion with no `exit` label plays from its
  `transition:`, belong to the child's *anchor*: the child itself when it is a Motion, else the first
  Motion found through the `V.Provider`s, `V.Fragment`s and z-managed elements it wraps. A keyed
  `V.Fragment` child holds every element it places until its Motions' exits finish.
- An `exit` pose moves the values it names. One it omits stays where the `animate` pose has it until the child is
  unmounted, as in Framer, where `animate` stays active under `exit`: a width beside an exit's opacity, the right
  padding of a `p-4` beside an exit's `pl-0`, a translate along x beside an exit's along y, the letter spacing of a class
  of your own beside an exit's class that writes the opacity alone. A filter is one value. An `exit`
  pose with no class animates nothing, so the child is unmounted at once, unless a Motion below it plays an exit of its
  own. An `exit` label naming no pose plays the classic exit instead.
- An `exit` on a Motion outside every `V.AnimatePresence` plays nothing, as in Framer.
- A `mode:` naming no `AnimatePresenceMode` member is refused at construction: `V.AnimatePresence`
  throws `ArgumentOutOfRangeException`, naming the parameter.

### Propagating a removal to an inner presence

`propagate: true` on an inner `V.AnimatePresence` follows Framer's `propagate`. While the keyed child of the
enclosing presence that holds it is leaving, the inner presence treats every one of its own children as not
present and exits them through its own exit path, and the enclosing child stays mounted until those exits have
completed.

- Each presence owns its own exits. The inner presence's `onExitComplete` runs once, when its own exits have
  finished, whatever else the enclosing child still waits on. When those were the last thing the enclosing child
  waited for, the enclosing presence's `onExitComplete` runs first and the inner presence's second, as in Framer,
  where the inner presence's `safeToRemove()` completes the enclosing child before its own callback runs.
- A child the inner presence was already exiting is waited for and not exited again. One it removes in the same
  render keeps the one exit.
- The nearest enclosing presence decides: a presence between the two that does not propagate stops it, and the
  enclosing child leaves without waiting. Without `propagate` on the inner presence its children are left as they
  are when the enclosing child is removed.
- If the enclosing key returns before the exits end, the inner presence's present children come back, as they do
  for a cancelled exit. A child the inner presence removed itself stays exiting.
- An inner presence that stops propagating, or is no longer rendered, while the enclosing child waits on it stops
  holding that child.
- A key added to the inner presence while the enclosing child is leaving mounts already leaving, as Framer's
  `PresenceChild` mounts it with `isPresent=false`: its Motions start at their `initial` pose, with no enter, and
  play their `exit` from there. The key counts in the enclosing child's wait while the inner presence's exits
  are running, and the inner presence's `onExitComplete` runs again when it finishes, once the others have. A key
  that places nothing mounts as well, its effects with it, and its exit completes as one with nothing to animate
  does.
- The inner presence is found wherever it sits under the enclosing child: written inline under elements, rendered
  by a component, at the top of the child, or inside a `V.Portal`, and whether it mounted with the child or in a
  later render of its own component. When it mounts that way, the nearest enclosing child is the one that
  counts: the child of the nearest presence its host element or its component sits inside.

```csharp
V.AnimatePresence(key: "pages", children: new VNode[]
{
    V.Div(key: "settings", children: new VNode[]
    {
        V.AnimatePresence(key: "tabs", propagate: true, onExitComplete: OnTabsGone, children: tabs),
    }),
}),
```

### `PopLayout` mode

```csharp
V.AnimatePresence(mode: AnimatePresenceMode.PopLayout, children: items);
```

Framer's `mode="popLayout"`: the exiting child is pinned **out of flow** (absolute, at its last
laid-out rect, margins accounted for) so surviving siblings reflow *immediately* while the ghost
plays its exit in place. The pin, and the restore that returns the child to its slot if its key
comes back, are applied where those starts are. The pin holds the child's place and size over an `exit` pose that names
either, as Framer's does. The `gap-*` / `grid-cols-*` /
`divide-*` emulations skip pinned ghosts in their index math, so spacing recomputes as if the child were already gone. A keyed `V.Fragment` is not
pinned and exits in flow, as under Framer's `popLayout`. A pinned ghost paints over the survivors that reflow into
its rect, as a positioned element paints over in-flow ones: it moves into its parent's front layer
([styling-z-index.md](styling-z-index.md)) for the length of its exit, leaving a placeholder at its slot, and returns to
the slot if its key comes back. A ghost that carries a `z-*` of its own stays where that puts it. Exits inside a pinned
ghost run on the driver rather than UI Toolkit's transition, so they carry on through that move.

A positive `StyleTransitionConfig.DelaySec` holds the pose a play starts from until the first of its values starts, which
is once the delay has passed or, where a `PropertyOverrides` entry names a shorter one, once that has. As in Framer
Motion, a keyword (`absolute`, `justify-end`, `overflow-hidden`, `italic`), a `z-*` and a `bg-[url]` are set as the play
starts, ahead of the delay, and the play completes after it; one held back by a `BeforeChildren` or `AfterChildren`
wait starts when that ends. A class of your own gives
its keywords then, and the values it animates once the delay has passed. `hidden` and `invisible`, and a class of your own that gives `display: none` or `visibility: hidden`, take
the child away as the play ends, so that it animates out of sight, and a pose without them shows it as the play starts;
an entry of `PropertyOverrides` for `display` or `visibility` times that on its own. A class a pose shares with the Motion's own
`className` stays on the element when that pose is left, unless the next pose writes the same property.

A negative `StyleTransitionConfig.DelaySec` starts the animation partway through its run. For
example, `DurationSec = 1f` and `DelaySec = -0.5f` start a linear tween halfway to its target.
Spring and bezier plays advance before their first scheduled tick and complete immediately if that
offset reaches their end. A property's `StylePropertyTransition.DelaySec` overrides the tween's
delay for that property. Additional orchestration delay combines with the configured delay: a
negative total starts partway through the animation; a positive total postpones its start.

## Inside a `V.Activity`

As in Framer Motion 12.31.3 inside React's `<Activity>`:

- A Motion mounted while the Activity is hidden plays its enter when it is shown.
- A play under way when the Activity hides stops there, and its `onEnterComplete` does not run.
- At each show, a Motion that names an `initial` beside its own `animate` enters again from it, to the pose its label
  names by then, and so does a `V.AnimatePresence` child that entered by its preset. Any other goes on from what it
  showed to that pose, and its `onEnterComplete` runs at the end. The `staggerChildren`, `delayChildren` and `when` of
  the Motions above apply to both, a Motion around the Activity among them where its label changes in the update that
  shows it.
- A `layoutId` belongs to no hidden Motion: preparing a tab leaves the shared element with the tab on screen, and
  switching tabs moves it between them.
- An exit under way when the Activity hides completes there, with its `onExitComplete`.

A Motion mounted hidden whose label changes before the first show enters to the new one, where Framer's stays at its
`initial`. A child removed from an `AnimatePresence` while hidden plays no exit and leaves with that render. Framer keeps
it, and it enters again at the show and stays. One removed in the update that shows it plays no exit either, as in Framer.

## Orchestration (`staggerChildren` / `delayChildren` / `when`)

A parent Motion whose transition declares orchestration knobs staggers its **inheriting**
children (children naming none of `animate`, `initial` and `exit`) whenever its propagated label changes or its
mount enter plays — no `AnimatePresence` boundary required. "Its transition" is the one resolved for the pose it is
swapping into (see *Transition semantics* below):

```csharp
V.Motion(key: "list", animate: label, variants: s_fade, className: "flex flex-col gap-2",
    transition: new StyleTransitionConfig
    {
        DurationSec = 0.2f,          // the parent's own swap
        StaggerChildrenSec = 0.25f,  // +0.25s per child, in tree order
        DelayChildrenSec = 0.1f,     // base offset for every child
        When = TransitionWhen.BeforeChildren,
    },
    children: cards);
```

- `When = Together` (default): children start at `DelayChildrenSec` + their stagger slot.
- `When = BeforeChildren`: children additionally wait out the parent's own delay and play: its
  `DurationSec` for a tween or a bezier, the time its slowest channel takes to rest for a spring
  (measured as *Repeating a play* gives), and every repeat of either (see *Repeating a play*), or, for a value a
  `PropertyOverrides` entry names, the time that entry gives it. A
  pose that only hides the parent (`hidden`, `invisible`, or a class of your own that does) counts for its whole duration. A
  play with no channel to animate, as when an important utility of the element's own keeps the only one
  out, holds them for its delay, and a parent with no pose for the label does not hold them at all. A
  spring's wait is measured from the pose classes at rest, so a spring that interrupts a running
  one, starting where that one stood and with its velocity, can end before or after its children
  start, where Framer's children wait for the animation itself.
- `When = AfterChildren`: the children start as under `Together`, and the parent's own play starts once the
  latest play below it has ended, then waits out its own `DelaySec`. A child's play is measured as
  `BeforeChildren` measures the parent's, its slot included, and the end of a child that has children of its own
  includes theirs. The parent's swap, mount enter and exit, and the enter of a presence child naming its own
  `animate`, all wait. A child repeating without end holds the parent for good, as in Framer.
- `StaggerDirection = -1` starts the last child first, as Framer's `staggerDirection: -1` does, and so does any
  value but 1: the children are numbered back from the count of those that are there, whether the Motion's node
  declares them or a component below it renders them.
- Each Motion numbers its own inheriting children, as Framer numbers each variant parent's: a child
  with variants of its own starts its children with it and numbers them from zero, while a Motion
  with neither variants nor a label of its own passes its parent's numbering through to the
  children below it. Every inheriting child with variants takes a slot, whether or not the label
  changes its pose, and one naming a label of its own takes none. A `V.VirtualList` row, which mounts
  after the pass that rendered the list, takes no slot.
- `V.AnimatePresence(staggerSec: …, delayChildrenSec: …, staggerDirection: …)` provides the
  presence-side equivalent for enter/exit plays — the same stagger/delay knobs, scoped to a
  list of children entering or exiting under one presence boundary.
- A **staggered animated list** is that composition and nothing more: a keyed `V.List` inside
  `V.AnimatePresence(staggerSec: …)`, with each item rendered as a `V.Motion` carrying its own
  `variants` / `initial` / `animate` / `exit`. Velvet ships no single `AnimatedList` factory
  wrapping the three, matching Framer, whose canonical animated-list recipe is likewise
  `AnimatePresence` + a mapped list + `motion.li`. Because `V.AnimatePresence` renders no element
  of its own, the `flex` / `flex-col` / `gap-*` classes belong on the surrounding parent, not on
  the presence.

Orchestration delays each child's **swap itself**: once a child's slot elapses, the swap fires
and tweens (or springs) on the config resolved for the child's own destination pose. What an exit
replacing an unfinished enter shows until its slot is under *Enter on mount* above.

## Per-property transition overrides

`PropertyOverrides` gives individual USS properties their own timing inside one variant
transition, like Framer's per-value `transition` maps:

```csharp
new StyleTransitionConfig
{
    DurationSec = 0.3f,   // the default for every animated property
    PropertyOverrides = new[]
    {
        new StylePropertyTransition("opacity",   durationSec: 0.15f),
        new StylePropertyTransition("translate", durationSec: 0.5f, easing: EasingMode.EaseOutBounce),
    },
}
```

Property names are UI Toolkit `transition-property` spellings (`"opacity"`, `"translate"`,
`"scale"`, `"rotate"`, `"background-color"`, …). An entry replaces the enclosing config for its property,
as Framer's `getValueTransition` hands a value its own transition whole: a null `DelaySec` starts the value with
the play rather than after the enclosing config's `DelaySec`, a stagger the play waits still counting, as Framer's
`animateTarget` hands it only the orchestration delay, which a named `DelaySec` replaces, a `BeforeChildren` or
`AfterChildren` wait still counting since Framer sequences it ahead of the play; and a null `DurationSec` or
`Easing` takes 0.3 s, the duration Framer's keyframes generator defaults to, and an ease-out, the easing Framer's
`animateMotionValue` gives a value before its transition, not the enclosing config's. An entry naming neither is no
transition, as `isTransitionDefined` reads one, so its value takes the default Framer picks for it (*Transition semantics*), after
the entry's delay and once whatever the play repeats. A `Tween` holding such an entry, or a play whose own
`DurationSec` is 0 holding an entry that animates, plays on the per-frame driver a `Bezier` plays on, the play's own
curve landing at once. Where an entry's delay is shorter than the play's, the entry's value starts then and the rest
wait out the play's own. A property no override names animates on the
enclosing config's timing.
Completion is sized off the **slowest** of those, so a long override finishes instead
of being snapped when the top-level duration elapses. A `Tween`, a `Bezier` and a `Spring` read them on every variant swap:
mount enters, label changes and exits.

## Springs

```csharp
new StyleTransitionConfig
{
    Type = TransitionType.Spring,
    Stiffness = 170f,   // default 100
    Damping   = 10f,    // default 10 — this pair overshoots visibly
    Mass      = 1f,     // default 1
}
```

- Springs drive the channels of a variant delta (see *Driven channels* below), each sampled from
  Framer Motion's spring by the time since the play started. **Interrupting a running spring — a
  label change mid-spring, or an exit cancelled mid-flight — releases a new one from the current
  value *and velocity***, as Framer starts an interrupted value's next animation. A spring that
  interrupts a running `Bezier` play (or a driven `Tween`) starts with the velocity of the
  curve at that moment. A spring that interrupts a native CSS transition starts with the
  transition's rate at that moment, read off the panel's style animation system. When the interrupted `Bezier` play is on
  a `MotionPlayback`, the velocity is scaled by that playback's rate, and a paused playback hands on none,
  whatever the spring is on. A native transition's velocity is handed on only where its unit is the spring
  channel's. An exit whose delta resolves no channel at all completes after the commit of the render that removed its child, as an exit with nothing to animate does.
- A spring its `DurationSec` describes (below) released with a velocity solves its stiffness and
  damping for that velocity, channel by channel, as Framer's `findSpring` does for each value.
- A spring setting none of `Stiffness`, `Damping` and `Mass` can be described by `DurationSec` and
  `Bounce` instead, as Framer's spring `duration` and `bounce` describe one: `Bounce` is how far it
  overshoots (0 not at all, 0.3 when left null), and the stiffness and damping are the ones Framer's
  `findSpring` solves for, `DurationSec` held between 0.01 and 10 seconds (0.8 when only `Bounce` is
  set). Its play lands on its target once `DurationSec` has passed (see *Repeating a play* for the
  pass), a `layoutId` move on it included. Any of the three physics knobs takes precedence over both.
- A `DurationSec` of exactly 0 makes any spring instant, physics knobs or not, as Framer makes a
  transition with a zero duration and no `repeatDelay` instant: it lands on its pose once its
  `DelaySec` and the stagger its play is given (`StaggerChildrenSec` / `DelayChildrenSec`, or
  `V.AnimatePresence`'s) have run, at once where both are none. A presence keeps a child whose exit is
  such a spring until that exit has landed and removes it on the render after; Framer's
  `animateMotionValue` (motion-dom) resolves the exit of one with no delay in a microtask, without
  waiting for a frame, and of one with a delay once that delay has run. It repeats nothing. A `RepeatDelaySec` above 0 keeps it a spring, as Framer's
  does. A `Tween` or a `Bezier` with a `DurationSec` of 0, `StyleTransitionConfig.None` among them, holds the pose it
  starts from through the same delays and then lands, on every play: an enter, a label change, an exit and a `layoutId` move.
  With a `Repeat` and a `RepeatDelaySec` above 0 it plays its passes too, each landing as it starts.
  A `PropertyOverrides` entry of no duration waits the delay it names. Outside these two cases a spring's play ends when its slowest channel's spring has run the
  duration Framer measures for it (see *Repeating a play*), so a frame that arrives late moves the
  spring as far as the time it covers.
- Springs drive mount enters, presence exits, and runtime `animate` label swaps alike.
- `ExitSpring` (`new SpringPhysics(stiffness, damping, mass)`) gives an exit physics of its own, and
  `PropertyOverrides` gives the channels it names each entry's timing in place of the spring (*Per-property
  transition overrides*), which that channel plays once whatever the play repeats.
- Non-finite / non-positive `Stiffness` / `Damping` / `Mass` log a warning and complete
  immediately rather than freezing the element mid-pose.

## Driven channels (Spring and Bezier)

Both non-CSS drivers write inline styles every tick. A play reads its targets from the swapped-in
classes and the element's classes left in place. A slot that a running Spring or Bezier play (a driven
Tween, *Clocks*, counting as a Bezier), or a native transition, is moving
starts from the value on screen: that play's current frame, or the transition's displayed value sampled
before cancellation or the class swap. On an element that is off its panel, where the screen cannot be
read, an enter or label change on a Spring or a Bezier that interrupts such a play starts each channel the
two share from the value that play has reached, as Framer animates every value from the one it has; a length the two hold in
different units keeps the start below. A slot a `controls.Cancel()`
hold has taken starts from the held value on the channels both name (see *Timelines*). Any other slot
starts from the swapped-out value when the swapped-out classes name one. Otherwise, on a mounted element,
the start is the current inline value, or the resolved value when no inline value is set. A transition
on another property does not change this slot's starting value. If the native activity lookup is
missing or cannot be invoked, the play uses the ordinary inline or resolved start described above.

- **The transform quartet.** `opacity` and the `translate` / `scale` / `rotate` trio the transform
  utilities write. Naming one on one side of the delta is enough. When only the from-side names
  it and no resting class supplies a target, the target is its identity value (opacity 1, scale 1,
  translate 0, rotate 0deg). When only the to-side names it, the play samples the current value;
  on an off-panel element it starts at identity. A both-axis `translate-8` or `translate-[10px]` drives the
  x and y channels with its one value.
- **Skew angles.** `skew-x-*`, `skew-y-*` and `skew-*` (a bracket angle included) animate as degrees, on the
  spring Framer Motion gives a transform value by default (500 stiffness, 25 damping). The angle is written into the
  element's rotate and scale slots with the rest of its transform, so an element that rests unskewed is skewed for the
  length of a play that starts or ends on an angle. A pose that names no angle on an axis leaves it where the classes rest.
- **Colors.** `background-color`, `color` and `border-color`, from palette utilities
  (`bg-red-500`), the alpha modifier (`bg-red-500/50`) and the bracket forms (`bg-[#1e293b]`).
  Interpolation is straight RGBA, the same path UI Toolkit's own color transition takes, so
  switching a config between `Tween` and `Spring` never changes which colors the element passes
  through. `border-color` fans out to all four sides, each its own channel, as do the per-side
  forms (`border-t-red-500`, `border-x-[#f00]`, `border-s-red-500`), a logical side driving the
  physical side it resolves to.
- **`border-radius`,** from the `rounded-*` scale and the bracket forms, including the per-side and
  per-corner spellings.
- **Spacing-scale lengths:** width / height / min / max / `size-*`, padding, margin, inset (`top-*`
  … `inset-y-*`) and `basis-*`, from the spacing scale (`p-4`, `w-64`, `-mt-2`, `p-13`; [styling-arbitrary-lengths.md](styling-arbitrary-lengths.md#bare-spacing-steps)), the sizing
  and position fractions (`w-1/2`, `left-1/2`), and the bracket forms. These dirty Yoga layout on
  every tick — the whole subtree relayouts each frame for the length of the play — so reach for a
  transform channel first and animate a length only where the reflow is the point.
- **`-full` lengths and `rounded-full`.** `w-full`, `min-h-full`, `size-full`, `left-full`, `inset-x-full` and
  the rest of the sizing, position and `basis-` families read as 100%, in the unit the fractions use.
  `rounded-full` reads as the stylesheet's `--radius-full`, 9999px, so a radius animates toward it and the
  corner clamps at half the box as it does at rest.
- **Border widths,** from the `border-*` width utilities (`border`, `border-2`, `border-t-4`) and
  the bracket forms. These read a **separate literal scale mirroring the stylesheet's own
  declarations**, not the spacing scale — `border-2` is 2px, not `--space-2`. Same per-tick layout
  cost as the lengths above.
- **Font size and letter spacing:** `text-[20px]` and `tracking-[2px]`, and the named font sizes, which read the
  bundled scale (`text-xs` … `text-9xl` from `_tokens.uss`), so a `text-sm` → `text-2xl` delta animates. `tracking-normal`
  is a pixel length of zero. The other tracking presets are em lengths measured on the element, as `tracking-[0.025em]`
  is, which the driver does not read (*What a driver does not read* below).
- **A project's theme variables.** A class whose value a project's sheet declares (`--spacing`, `--spacing-gutter`,
  `--text-lg`, …) is read as the value it resolves to on the element, so `p-4` and `p-gutter` animate to what they show
  at rest. The value is read when the play starts: a theme changed during the play leaves its target alone, and the
  element shows the new value once the play ends, as in Framer Motion. A sheet that changes what a class of a pose writes,
  as `border-2` is a width until a sheet declares `--color-2`, changes it at once in a pose that waits its delay. A `Tween`
  past its delay goes to the new value from the one shown, on its own transition, as CSS transitions a value whose rule
  changes. A driver goes on with what it was already moving until its play ends, and a play a playback has cancelled goes on
  holding that at its start.
- **The to-side must name a color or length.** A swapped-out value supplies
  the start unless a running Spring or Bezier play, or a native transition, is moving the slot; otherwise a mounted
  element supplies its current inline or displayed value. Width and height (min/max forms included), the
  `top`/`right`/`bottom`/`left` offsets, padding and margin can convert between pixels and percentages through
  the parent's content box, and a play between the two moves in pixels (see *Percentage translate* below). Other
  mixed-unit pairs land instantly. A color or length with no
  compatible effective to-side target lands instantly; classes left in place can provide that target when
  the swap removes a from-side class.
  A slot only the from-side names, or one the to-side leaves to a `-auto` length, heads for what the element shows on
  it when the play starts if the element already carries the pose it plays into (a mount enter, whose resting
  classes are applied) and that differs from the from-side's value; otherwise it lands with the swap.
- **Classes on one side that write the same slot resolve as the cascade resolves them.** A shorthand
  is read slot by slot — `p-8` as four edges, `size-*` as a width and a height, `rounded-*` as four
  corners, `border-*` as four widths — and each slot animates toward whichever class holds it at
  rest. Important declarations take priority for each longhand they write, including across a shorthand
  and its longhand. Within one importance band a spacing, inset, size, radius or border longhand holds its slot whichever is
  written first. [styling-arbitrary-lengths.md](styling-arbitrary-lengths.md) owns that order
  ([a shorthand and its longhand](styling-arbitrary-lengths.md#a-shorthand-and-its-longhand),
  [two utilities of one property](styling-arbitrary-lengths.md#two-inline-utilities-of-one-property)).
  Classes left in place participate in the cascade of the slots named by the delta: those of the pose by the order below,
  while the Motion's own `className`, important utilities aside, holds no slot a pose names. A resting inline
  value of the pose keeps its slot over a plain stylesheet utility, so `pt-[2px]` beside a `p-0` → `p-8` swap keeps its top edge. Running
  custom frames and native targets supply current values instead of ordinary resting holders, and
  so do a `space-*` margin, a `divide-*` color or width that is not important, and a dashed divider's masked edge, each of
  which gives way to the element's own classes. Resting
  important holders keep their priority, while an important inline holder the swap replaces can change.
  Inline values hold their slots over surviving stylesheet utilities; between two stylesheet utilities
  the one the stylesheet declares later holds it, wherever the two sit in the class string. So `p-8 pt-2` animates the top edge toward `pt-2` and the
  other three toward `p-8`, and `opacity-50 opacity-20` animates toward `opacity-50`. A slot held by a
  class no number is read from (`w-auto`) lands with the swap, and the classes it
  outranks do not drive it. A `scale-[…]` of the per-axis utilities' importance or above holds both scale
  axes, as the element draws it alone, so `scale-x-[.5] scale-[1.4]` animates toward 1.4. A resting class or value of the pose in force under a variant
  (`hover:scale-x-[.5]`, `focus:scale-50`, `focus:translate-8`, `focus:opacity-50`, `focus:bg-red-500`,
  `focus:w-[60px]`) ranks above the swap's classes, so the slots it holds land with the swap, the element drawing
  the resting value. A resting `translate-x-*` or `translate-y-*`, important or not, keeps its
  axis beside a `translate-<n>` the swap adds, and the other axis animates, as the element draws them. A translate holding
  a value the browser rejects (`translate-x-[10]`), on the target or resting beside it, lands both translate axes
  with the swap, the element drawing no translation, and a resting rejected `scale-x-*` or `scale-y-*` lands the
  scale the same way ([styling-arbitrary-lengths.md](styling-arbitrary-lengths.md#a-rejected-value)).
- **A driven value stands over the element's own utilities, short of an important one.** While a driver
  writes a length or a color, the value it writes holds its slot against the element's variant layers
  (`dark:`, `sm:`, `hover:` and the rest), a `space-*` margin, a `divide-*` color or width and the column
  width a grid gives a child, as an animation's declarations outrank them in CSS, and the element's own
  value comes back when the play releases the slot. An important declaration of the element's own
  (`!w-[80px]`, an important `divide-*`) keeps what it wins, as `!important` outranks an animation; one the
  play's own pose carries does not, since that pose's end value is what the play drives toward, and neither does
  one of the pose an interrupted exit reverses to. A gap, a grid's included, adds to a driven margin, and to an
  important margin of the element's own that outranks the play
  ([styling-flexbox-and-gap.md](styling-flexbox-and-gap.md)). This holds for a play that is planned; a swap whose
  target a resting holder of the pose's under a variant outranks plans none for that slot (*Classes on one side* above), as a
  class change that leaves the computed value alone starts no transition.
- **Semantic colours** (`bg-primary`, `text-subtle`, `border-default`, the rest of the sheet's role tokens) are read
  from the live element's `--color-*` custom property when the play starts, so a dark theme or a theme override
  moves the colour the play runs between. An element off its panel has no resolved properties, and the swap lands
  its semantic colour instantly.
- **`aspect-[…]`, `aspect-square` and `aspect-video`** are length channels carrying the ratio.
- **Paint layers** (`shadow-*`, `skew-*`, `bg-gradient-*`, `z-*`) are drawn by the play along one progress of its
  own, under the Spring and Bezier drivers alike. The play holds the layers from its start: the class pass that
  names the pose it ends on records that pose instead of applying it, and the last play to let go of a layer applies it,
  so a layer stays attached afterwards only where the final class list names it. A layer a pose lacks is attached for
  the play. A shadow interpolates layer by layer, a layer the other pose lacks being the same layer transparent at
  zero offset, blur and spread; an inset layer against an outer one, or a colour read from the parent or the text
  against a fixed one, steps at one half. A skew interpolates per axis. A gradient interpolates stop by stop when
  both poses share shape, interpolation space and stop count, and steps at one half otherwise, a gradient against
  none included. The gradient texture drawn along the way is the play's own and is destroyed when it ends. `z-*`
  does not interpolate: the element stays at its start z for the play and takes the end z when the last play lets
  go.
- **Not driven,** each because the class alone yields no number to interpolate or because another
  subsystem owns the slot: `-auto` lengths (`w-auto`, `top-auto`) are modes, not magnitudes (a `-auto` start
  reads from the layout and animates, and a `-auto` target is read as above).
- **What a driver does not read** (`blur-*` and the other filters, `backdrop-*`, `grow`, an em letter spacing, a class only
  a project's sheet declares) moves on UI Toolkit's transition beside the driver, along the play's own curve: the
  cubic-bezier for its duration, or the spring as Framer Motion runs one on a value it cannot count, from 0 to 100 percent
  of the way. It goes back as the play repeats in reverse, and stops, seeks and changes pace with the play's playback or
  clock (*Clocks* below).
- A target-only uniform scale lands instantly when the sampled x and y scale values differ. The edge
  a `divide-dashed` or `divide-dotted` divider draws is sampled as the color its dash takes.
- **Percentage translate** (`translate-x-1/2`, `translate-x-full`, `translate-1/2`, `translate-full`, `translate-x-[50%]`)
  is a translate channel in percent of the element's own box, so `-translate-x-full` → `translate-x-0` slides
  an element in by its own width whether or not it has been laid out yet. A zero end takes the unit of the
  other end. Two nonzero ends in different units (`translate-x-1/2` → `translate-x-[20px]`) both turn into pixels as the
  play starts, by the element's size then, so an element resized while it plays goes on to where it was heading and takes
  the target's own unit at the end. A width, a height, an inset, a padding or a margin does the same by its parent's size,
  under a `Tween` too.
- **A translate that depends on the element** (`translate-x-[calc(100%+16px)]`, `translate-y-[2em]`) is a translate channel
  in the pixels it comes to as the play starts. A child that has no size yet is measured in its first layout, ahead of its
  first frame.
- **Per-axis scale.** `scale-x-*` and `scale-y-*` (presets and brackets) are scale channels of their own, the
  scale being read per axis as the element draws it: an axis layer takes its axis over the sheet's `scale-<n>`,
  which the other axis falls back on (`scale-50 scale-x-75` is 0.75 by 0.5), and a `scale-[…]` at or above every
  axis layer is drawn alone. A scale whose two axes agree at both ends stays one channel.
- **A play takes what it drives out of the element's own USS transitions when they cover it.** A driver
  writes the exact value the curve or the physics calls for on that frame, so a transition utility
  naming that same property restarts a native transition on every one of those writes and leaves
  the painted value trailing for the whole play, easing in at the end instead of landing. Whether
  that applies is decided from the element's **class list**, resolved the way the cascade resolves
  it: `transition-property` holds one value, so the utilities that set it do not combine — the
  **last-declared** one present on the element wins outright and the rest contribute nothing. The
  bundled order is Tailwind's: `transition-all`, `transition-colors`, `transition-colors-scale`,
  `transition-colors-scale-opacity`, `transition-filter`, `transition-opacity`,
  `transition-transform`, `transition-none`, then the scheduler-applied `anim-*` presets. So
  `transition-all transition-colors` transitions the colours only, and
  `transition-all transition-none` transitions nothing, whichever order the class strings appear
  in. `transition-filter` names `filter`, which no driver writes, so it never triggers a
  suspension. With none of those utilities present, a `duration-*` class — or the inline
  `duration-[…]` form — leaves `transition-property` at UI Toolkit's default of `all`, so those
  elements transition *everything* natively but what *Discrete properties* lands, and a play on them
  always suspends; with no duration
  either, the element transitions nothing and nothing suspends. A play suspends only where its own
  channels intersect the resolved set — a `transition-colors` element running a fade/slide keeps
  its hover fade, while the same play on a `transition-transform` or `transition-all` element
  suspends. The check is made again when the element's classes change under a running play, so a variant
  turning on `transition-all` mid-play is picked up. A play starting while a variant
  tween holds the inline `transition-property` takes what it drives out of that list rather than
  writing over it. At play start, spring and bezier length channels remove only their own longhands
  from a held inline list on each style owner; a width-only play keeps that list's height entry,
  including on a clip wrapper.
  When it does, the play narrows the element's transitions: the longhands it writes come out of the list (an `all`
  or a shorthand becoming the other longhands it covers, on its own timing) and the element's other
  transitions keep running, as Framer Motion takes over only the values it animates. Off a panel the element's
  transitions cannot be read, so none runs until the next tick reads them. Two overlapping plays
  each hold their own claim, so the first to finish cannot release the second's, and the narrowing lifts as soon
  as the last one settles or is cancelled. Reach for `Tween` on the default clock, on no sequence's playback and repeating nothing, when you want the
  class's own transition to do the work instead; any other `Tween` is driven (*Clocks* below).

## Discrete properties (`transition-discrete`)

UI Toolkit transitions a property it can only switch from one value to the other, such as `flex-direction`,
`justify-content`, `position`, `white-space`, `-unity-text-align` or `background-image`, by switching it partway
through, where CSS's default `transition-behavior: normal` changes it at once. On an element Velvet renders, such a
transition is cancelled, which lands the new value, whatever gave the element the transition: `transition-all`, a
`duration-*` alone, a stylesheet's own `transition-property`, an inline write or a `Tween` variant swap UI Toolkit's
own transition runs (*Clocks*). An element Velvet renders is one under the element a tree is mounted on, a layer or
world-space panel's root, or a row a portal puts in its target.

The cancel comes with the change that starts the transition: in the style pass, for a class change, a `Tween` swap or
a stylesheet attached while the tree is up, and as the write is made, for an inline one. It covers an element the
application added under one Velvet renders, and a part a control builds. The next frame painted shows the new value, a
child with no transition of its own that inherits the property, as one does `white-space`, takes it in the same style
pass, and no transition event is sent for it, as CSS sends none under `normal`. Velvet hears of these changes through
the panel's `IDebugPanelChangeReceiver`. A receiver your code sets on the panel, before the tree is mounted or
after, still hears each change.

UI Toolkit switches `visibility` and `background-position` partway through as well, where CSS transitions both under
`normal`. On an element Velvet renders, whatever gave it the transition and whether or not `transition-discrete`
applies, Velvet takes such a transition over at the panel's next animation update. A `visibility` transition with a
`visible` end then shows `visible` wherever its eased progress lies strictly between 0 and 1, and the nearer end
elsewhere, as CSS does: a fade-out stays painted until its curve reaches 1, which on `transition-all`'s own curve is
its end, and a fade-in paints from the first update its curve is above 0, which on that curve and with no delay is the
first update later than its start; a step that jumps at its start (`ease-[step-start]`) hides a fade-out at once, and
one that jumps at its end (`ease-[steps(4)]`) keeps a fade-in hidden until its first step. A `background-position-x`
or `-y` transition slides from one position to the other, its percentage and its length each taken from one end to the
other as CSS takes them, so `left 10px` to `right` passes through every point between. A reversal of either is
shortened as CSS shortens one.

On an element Velvet renders a font follows CSS too, though UI Toolkit can only switch `-unity-font-definition` and
`-unity-font-style`. A change of `font-family` or `font-style` shows at once, as does the legacy `-unity-font`, while
a change of weight or width shows the face CSS's font matching picks for the interpolated value: from 400 to 700, a
family of those two faces turns bold as the weight passes 500, a family of one face is emboldened as it reaches 600,
and a family with a face between the two passes through it. The weight and width are the ones the font class asked
for, and otherwise those the face is registered with, `-unity-font-style: bold` standing for 700. A weight or width
transition started over a running one starts from the weight that one had reached.

`transition-discrete` (`transition-behavior: allow-discrete`) leaves UI Toolkit's transition running, so the
property switches to the new value partway through, as CSS switches a discrete property, a font's family and style
among them; `transition-normal` takes that back. Of the two, the one that ranks later wins, as of two utilities writing one property: a variant's over the
element's own, either way round (`transition-discrete md:transition-normal`), and a play's while it shows one. A
transition `transition-discrete` let run keeps running when `transition-normal` comes to outrank it, as CSS keeps it,
and a change of its end then starts one the new ranking applies to. On a `V.TextField` both go to the input as well
as to the field, as the `transition-*` utilities do.

## Inherited properties

An element that inherits a property while an ancestor transitions it, and whose own transition covers the property,
runs its own as CSS does: from the ancestor's style change, from what it shows to the value the ancestor transitions
to, on its own duration, delay and curve. Once that run is over while the ancestor's is not, it shows what the ancestor
shows. This covers `color`, `font-size`, `letter-spacing`, `word-spacing`, `-unity-paragraph-spacing`, the text
outline, `text-shadow`, `visibility`, `-unity-font-definition`, `-unity-font-style` and `-unity-material`. While its
run is under way the element holds the end value as an inline value of its own, which reading `element.style` sees.

## Cubic-bezier easing

`TransitionType.Bezier` is Spring's other non-CSS sibling: instead of `EasingMode`'s fixed set of
curves (UI Toolkit's native transitions take one of its 23 modes; *Named eases* below says which curve each runs on), it samples an exact numeric CSS `cubic-bezier(x1,y1,x2,y2)` curve every tick — the same
algorithm every browser's `cubic-bezier()` runs — via `BezierX1` / `BezierY1` / `BezierX2` /
`BezierY2`. Unlike a spring it keeps a fixed `DurationSec`, exactly like a plain tween; only the
shape of the easing differs. It shares Spring's channel scope (*Driven channels* above) and its
one-curve-per-direction contract: `ExitBezier` gives an exit its own curve (`new BezierCurve(x1, y1, x2, y2)`),
and `PropertyOverrides` gives the channels it names each entry's timing in place of the curve (*Per-property
transition overrides*), which that channel plays once whatever the play repeats. Defaults to Tailwind's own
default curve, `cubic-bezier(0.4, 0, 0.2, 1)`, the one the `ease-in-out` of a `transition-*` utility runs on
([styling-colors.md](styling-colors.md#theme-tokens)). `BezierX1` / `BezierX2` accept any finite value, as Motion's `cubicBezier` does; when either lies outside
`[0,1]` the curve parameter for a given progress is found by bisection over `[0,1]`. A non-finite coordinate falls
back to the default curve with a one-shot console warning. The CSS `cubic-bezier()` token of an `animate-` class
still requires `x1` and `x2` in `[0,1]`, as CSS does.
`BezierY1` / `BezierY2` are left unclamped, so an overshoot/anticipate curve genuinely passes its
target mid-tween.

## Named eases

Six `EasingMode`s — as a `Tween`'s `Easing` or `ExitEasing`, a `PropertyOverrides` entry's `Easing`, or the
ease-out a transition naming none takes — run on the curve of the Framer Motion easing beside them:

| `EasingMode` | Framer Motion | Curve |
|---|---|---|
| `EaseIn` | `easeIn` | `cubic-bezier(0.42, 0, 1, 1)` |
| `EaseOut` | `easeOut` | `cubic-bezier(0, 0, 0.58, 1)` |
| `EaseInOut` | `easeInOut` | `cubic-bezier(0.42, 0, 0.58, 1)` |
| `EaseOutBack` | `backOut` | `cubic-bezier(0.33, 1.53, 0.69, 0.99)` |
| `EaseInBack` | `backIn` | `backOut` reversed, `cubic-bezier(0.31, 0.01, 0.67, -0.53)`; on the Web Animations path below, `cubic-bezier(0.31, 0.01, 0.66, -0.59)` |
| `EaseInOutBack` | `backInOut` | `backIn` mirrored: its first half on `backIn` at twice the speed, its second half the first turned about the middle |

Framer runs opacity and filter on the Web Animations API, unless a `RepeatDelaySec` or a `Mirror` `RepeatType` of
the transition timing them keeps them off it, and gives that API the curves its `supportedWaapiEasing` table names:
`backIn` as `cubic-bezier(0.31, 0.01, 0.66, -0.59)`, `circIn` as `cubic-bezier(0, 0.65, 0.55, 1)` and `circOut` as
`cubic-bezier(0.55, 0, 1, 0.45)`, which Velvet runs `EaseInBack`, `EaseInCirc` and `EaseOutCirc` on there. A sequence
segment's eases reach that API as an array, which takes `ease-out` for each easing the table does not name, so there
`EaseInOutBack` and `EaseInOutCirc` run on `easeOut`. That path is the opacity of a play, driven or UI Toolkit's own;
of a `PropertyOverrides` entry, which Framer hands its value whole, with no repeat of the play's; of a single
`UseAnimate` call; of a sequence segment, whose repeat Framer writes into its keyframes rather than leaving the
animation one; the element's own opacity a `layoutId` crossfade carries; and a filter a Motion's tween times.

UI Toolkit's own transition eases those modes by quadratics and by back curves of its own, so where it plays the tween
Velvet has each transition it starts ease along Framer's curve for its own mode from its first frame, the engine
keeping the duration, delay and reversal; a transition the tween did not start keeps the curve it started on. A
driven `Tween` (*Clocks*), a `layoutId` move, a spring or bezier play's entry, `UseAnimate` and a timeline's step run
the same curve, and so do the transitions Velvet runs in the engine's place
([styling-colors.md](styling-colors.md#theme-tokens)) while a Motion's tween holds the element's timing. Where this
section says nothing else of it, an `EasingMode` runs on the curve UI Toolkit eases a USS transition by.

## Repeating a play (`Repeat` / `RepeatType` / `RepeatDelaySec`)

Framer Motion's `repeat`, `repeatType` and `repeatDelay`, on `StyleTransitionConfig`, played by
every `TransitionType`:

```csharp
// A down-arrow that bobs for as long as it is on screen.
var bob = new StyleTransitionConfig
{
    Type = TransitionType.Bezier, DurationSec = 0.6f,
    Repeat = float.PositiveInfinity, RepeatType = TransitionRepeatType.Reverse,
};
V.Motion(variants: arrow, initial: "up", animate: "down", transition: bob);
```

- `Repeat` counts the passes after the first, as Framer's `repeat` does: `Repeat = 2` plays three.
  `float.PositiveInfinity` repeats until a later play, an exit or an unmount replaces the play. A
  negative, NaN or fractional value throws `ArgumentOutOfRangeException`; Framer accepts a fraction.
- `RepeatType = Loop` (the default) starts every pass at the from-pose. `Reverse` plays every second
  pass backwards in time: a bezier's or a tween's easing comes back reversed, so an ease-out pass
  returns as an ease-in one, as CSS's `animation-direction: alternate` does, and a spring retraces its
  own path, overshoot included. `Mirror` plays every second pass from the to-pose back to the
  from-pose: a bezier or a tween on the same easing, a spring released from the to-pose.
- `RepeatDelaySec` waits that many seconds after each pass but the last before the next one starts.
  A bezier or a tween holds the value its pass ended on; a spring keeps being sampled past its pass, as Framer's
  is, so it shows whatever small motion its spring still has. A negative or non-finite value throws
  `ArgumentOutOfRangeException`.
- A spring's pass is the duration Framer measures for it, which also ends a play that does not
  repeat: the first 50 ms sample at which the spring rests, within 0.5 of its target and moving at
  no more than 2 per second over a travel of 5 or more, within 0.005 and at 0.01 per second under it.
  A spring its `DurationSec` describes (*Springs*) consults no rest threshold: its pass is that duration
  on Framer's main thread, and the first 50 ms sample at or past it on the browser. Framer hands an opacity and a background color to the browser unless the repeat mirrors or waits
  between passes. There the spring becomes an easing over a travel of 100, cut at 20 s, onto which
  the value's velocity is carried unscaled, so an opacity on the default spring ends at 1.05 s. Any
  other channel — a translate, scale or rotate among them, since Framer's `x`, `y`, `scale` and
  `rotate` are values of their own that it keeps on its main thread — and any channel under a
  mirrored or waiting repeat, runs on Framer's main thread over its own travel, a color's being 100,
  an interrupted color's too: one that has not rested by 20 s never ends, and under a repeat plays
  its first pass on. Framer animates each value on its own, so the channels can fall out of step;
  the play ends when its slowest channel does.
- A play of an odd `Repeat` under `Reverse` or `Mirror` ends on its from-pose, as Framer's does, and
  holds it there although the element's classes are the to-pose's, until a later play, an exit or a
  teardown cancels it; a pose that lands at once takes over only the properties it names. Every other
  finished play hands its values back to the to-pose's classes, as a play that does not repeat does.
- The repeat covers enters, label changes and exits alike. An exit repeating without end never
  completes, so its `AnimatePresence` keeps the element.
- The way back from a cancelled exit repeats as the `animate` pose's transition says, whatever the exit repeated.
- A `layoutId` move on a spring springs a progress over Framer's travel of 1000, on its main thread,
  and ends when that spring's duration has run.
- `When = BeforeChildren` waits for every pass and every wait between them. A parent repeating without
  end never finishes, so its children's plays never start, as Framer's never do: they hold the pose
  they were at.
- A `Hooks.UseAnimationSequence` `To` step deriving its hold counts a repeat below 20. Framer's
  sequence ignores a segment's repeat of 20 or more, an endless one included, and so does a `To`
  step: it hands out its transition without the repeat, holds for one pass and logs a warning, once
  per transition. A spring step's pass is Framer's sequence duration over a travel of 100, which is
  also the play's for a channel Framer hands to the browser; under a mirrored or waiting repeat, or
  for a channel on Framer's main thread, the play can run longer or shorter, since a label tells the
  sequence nothing of the classes it plays between.

A `Tween` that repeats is played by the per-frame driver a `Bezier` plays on rather than by UI Toolkit's
transition ([Clocks](#clocks-holding-motion-with-game-time)), on the tween's own `DurationSec`, `Easing`
and `DelaySec`, the delay waited once before the first pass. A channel a `PropertyOverrides` entry names
plays that entry once whatever the play repeats. A `layoutId` move plays once whatever its transition
repeats.

## Shared-element layout animation (`layoutId`)

```csharp
V.Motion(layoutId: "card-3", className: expanded ? "absolute left-[0px] top-[0px] w-[600px] h-[400px]"
                                                  : "absolute left-[40px] top-[120px] w-[120px] h-[80px]");
```

- Framer's `layoutId` parity. When a Motion carrying this same string patches at a resolved
  layout box (position and/or size) different from the box the SAME id stood at, it
  tweens from the old box to the new one — FLIP: the old box is captured, layout settles at the
  new one, an inverse inline transform is applied immediately, then its transition carries it back to zero —
  instead of jump-cutting. A move between two parents compares the boxes in panel space, so parents
  placed apart tween across the distance between them; within one parent, the rect relative to it is
  compared, so a Motion nested in a moving one tweens only its own move inside it. A layoutId Motion
  inside one that grows or shrinks keeps its own size and its offset from its parent's drawn corner on
  every frame of the outer tween, whether or not it moved itself — Framer's scale correction. One rotated
  by its own class (a `rotate-*` class among its applied classes) is drawn the same way, through a wrapper
  element its parent holds in its place, which carries the counter-scale and the move outside the Motion's own
  rotate, as Framer applies the correction ahead of the rotate. The wrapper takes the Motion's place in layout, its
  `name` and refs stay on the Motion, and it leaves the tree with the Motion, an `AnimatePresence` exit included.
  A move that
  lands while a tween is still running starts from where the element is drawn, not from its last layout.
  A box in a rotated or sheared frame (a rotated element inside a non-uniformly scaled one) starts
  unrotated over the same centre, at the drawn lengths of its sides.
- The element's own `translate-*` and `scale-*` compose with the tween — the tween's translate adds to
  the element's own, its scale multiplies it — and when the tween ends each slot it wrote holds what it
  held before the tween, or whatever something else wrote there while the tween ran, which the tween
  composes with from its next frame on. A change of the translate or scale its classes or an inline value
  give it while the tween runs is composed with from the frame after the styles take it, on the transition
  the element declares for that property, as UI Toolkit would run it; one already running as the tween starts
  writing the slot runs on from where it had got, and one still running as the tween lands runs on to its end,
  through any tween that starts on the Motion meanwhile. A render that changes its classes, one that hands
  it the lead included, draws the scale, rotate and transform origin its bundled `scale-*`, `rotate-*` and
  `origin-*` classes give it from that render's frame, where the bundled stylesheet is attached above it and
  no other rule could give it that property: a rule of another stylesheet, a variant gated on a pseudo-class,
  or an `anim-*` class. Where one could, the property is drawn as it was until the styles take the change.
  A translate given as a percent of the element's size is drawn at that percent of the size the element has
  on each frame, as UI Toolkit draws it, rather than transitioning towards a new pixel value when the size
  changes. A change of either axis of the translate, or of the scale, starts both axes over on the
  transition, as UI Toolkit runs each as one value. While the tween runs, the transitions the element's classes
  declare go on running for every property but the ones the tween writes and those *Discrete properties* lands, as
  Framer leaves the CSS
  transitions of what a layout animation does not animate, and take a change of those classes as it comes.
  A Motion that leaves its panel without being unmounted has its tween ended on its panel's next frame.
- Works across a same-key type flip or a move to a different parent, not just an in-place resize:
  the id, not the physical element, is what's tracked. An element that leaves the tree, the last of its id,
  leaves its box under the id, and the next Motion to mount under it tweens from that box, in the same
  batch or any later one, as Framer's stack keeps the snapshot of its last lead.
- Several Motions may hold one `layoutId` at once. The one that took the id last — by mounting under it
  or by changing to it — leads, and the others are hidden by an inline `visibility: hidden`; a render
  that moves one of them does not make it the lead. While a lead moves from a box it took from another
  holder, each other holder on its panel is drawn over the lead's box. Where more than one holds the id
  and no ancestor is crossfading already, the lead also crossfades with them, as Framer's default does:
  it fades in on circOut over the first half of its move while they fade out linearly between halfway
  and 95% of it. The fade is written as the element's inline opacity over the opacity its classes,
  variants and drivers give it. While it is written, the element's transitions go on running for every
  property but opacity and the others the tween writes, and Velvet carries a change of that opacity itself — a class
  change, an `opacity-[x]` class, a variant swap such as an `AnimatePresence` exit — on the transition the
  element declares for opacity, as UI Toolkit runs it: one already running when the fade starts runs on
  from where it had got, inside its delay or past it, and a change back towards where a running one
  started is shortened by how far that one had got. One that outlasts the move runs on to its end. The others fade from
  the opacity the holder the lead took its box from was drawn at, if that holder was itself moving from
  another's box, or else from its own opacity as it is now, and take no pointer while they are drawn. A
  lead alone under its id instead mixes its opacity from that holder's to its own over the move, written
  the same way. The lead also mixes its rotate and border radius from that holder's to its own over the move,
  a radius not below zero and a pixel radius not mixing with a percent one, the lead's being taken, and the
  others are drawn with the lead's. A move of
  the lead's own that interrupts its crossfade or its mix holds the values they had reached until that
  move lands.
  The others are hidden again once the lead lands. When the lead leaves the tree, the holder of those
  left that took the id last leads in its place. When a holder inside a `V.AnimatePresence` child starts
  its exit, the latest holder that took the id before it and is not exiting takes the lead, as Framer's
  relegate hands it on, and the child is removed once both its exit has played and that lead has landed;
  a holder whose key comes back mid-exit takes the lead again. A holder that takes the lead from another, in
  any of these ways or by taking the id, tweens from the box of the lead before it whether or not that box
  differs from its own. A Motion
  whose `layoutId` becomes null stops holding the id and is shown.
- Independent of `Variants`/`Animate`: the tween runs from the ACTUAL rect delta captured off
  `element.layout`, not a class-defined from/to pair, so it fires whether or not the same patch
  also changed variants. It takes the Motion's own `transition:` rather than an active pose's — a
  rect delta is not a swap into a pose — or that transition's `Layout` in its place when set
  (Framer's `transition.layout`). Its `Type` decides the curve as for a variant swap: a spring by
  `Stiffness` / `Damping` / `Mass`, a tween by `DurationSec` / `Easing` on that `EasingMode`'s curve
  ([Named eases](#named-eases)), a bezier by its control points, each after `DelaySec`, and a
  zero duration lands the move as that delay ends. A Motion whose caller names no `transition`, `duration`,
  `easing` or `delay` moves on Framer's default layout transition, a 0.45 s tween eased by
  `cubic-bezier(0.4, 0, 0.1, 1)`. One given a `duration`, `easing` or `delay` and no `transition` moves on a tween
  of those, 0.3 s on an ease-out where they name neither: Framer's projection hands its transition on with a
  velocity, which makes a delay alone a transition it reads. A transition the scheduler rejects lands the move at once, its warning
  logged where the move settles rather than on every render.
- **Each axis scales by its own factor.** A box whose width and height change by different factors
  starts stretched over the old box, as Framer's does, and a layoutId Motion inside it is corrected for
  the stretch as for any change of size. The scale holds the element's transform origin still (its
  centre unless an `origin-*` class or style moves it), and the translate places the element so that it
  starts over the old box.
- **A rotate and a border radius mix with the box.** A Motion that takes its box from another holder mixes
  its `rotate` and its border radius from that holder's to its own over the move, as Framer's `mixValues`
  does, and leaves the slots alone where both holders match. A scaled Motion's pixel border radius is divided
  by the scale it is drawn at on each axis, as Framer's `correctBorderRadius` writes it (`x% y%`), so its
  corners are drawn circular; a percent radius, which scales with the box, is left as it is. A style takes one
  length per corner, so while the two axes scale differently the Motion's radius slots hold none and Velvet
  paints its background colour, background image (a `bg-gradient-*` included), border and ring rounded per
  axis — on a `shadow-*` or `border-dashed` Motion the face, border and dashed outline
  those layers paint too; a shadow is drawn on screen with circular corners and its offset as written, as
  Framer's `correctBoxShadow` draws it, and with its blur and spread as written on both axes, where Framer's are
  the written ones over the mean of the two scales, stretched on each axis by its own —, its colours following its classes and the transitions it declares for
  them, and its background colour,
  border colour and background-image slots holding Velvet's values until the move hands them back. A Motion
  that clips its content (`overflow-hidden`) clips it to its rounded border edge then, so a bordered one clips
  at its border edge rather than at its padding edge, and its background-position, background-repeat and
  background-size slots hold Velvet's values too. A background image is painted where its
  `background-size` is one `-unity-background-scale-mode` spells (stretched, `cover` or `contain`, centred and
  unrepeated), without antialiasing along the rounded corners; a Motion with any other image, a nine-sliced one
  or a vector image keeps one length per corner, its radius divided by the geometric mean of the two scales and
  its corners drawn elliptical. Radii Velvet fits at rest — those a `rounded-*` class or its bracket form gives
  — that would overlap on a side are scaled down together, as CSS scales them; while a Motion is painted rounded
  per axis, every radius is. A radius or rotate the Motion is given meanwhile is drawn as it is given, on the transition it
  changes by, such as a variant swap's. A rotate is drawn at once while a Spring or Bezier play writes it; a
  radius a play writes into the slot is taken as the Motion's own from then on, and carried on the timing a
  variant swap's list gave it, else the one UI Toolkit runs it by. A running `animate-spin` turns the rotate on
  as the loops below describe. One already running as the tween starts writing it
  runs on from where it had got, and one still running as the tween lands runs on to its end, through any
  tween that starts on the Motion meanwhile.
- Position is captured synchronously before the patch (mirroring `PopLayout`'s own "read
  `.layout` before the mutation that invalidates it" pattern); the new rect is captured on the
  element's own next `GeometryChangedEvent`, since a reparented/freshly-created element's
  `.layout` stays stale until the following layout pass.

## Looping utilities (`animate-*`)

Seven class-driven loops, each infinite, each driven from a panel-root tick. `animate-pulse`, `animate-spin`,
`animate-ping` and `animate-bounce` take Tailwind's durations, keyframes and timing functions: each keyframe
interval is eased by the timing function its keyframe names, as a CSS animation applies it.

| class | what moves | default loop |
|---|---|---|
| `animate-gradient` | pans a baked gradient back and forth along its axis | 3s |
| `animate-shimmer` | sweeps the gradient one way across the box | 1.5s |
| `animate-hue` | rotates the hue-rotate filter angle a full turn | 4s |
| `animate-pulse` | oscillates opacity from the element's own to half and back, each half on `cubic-bezier(0.4, 0, 0.6, 1)` | 2s |
| `animate-spin` | rotates a full turn on from the element's own rotation, linearly | 1s |
| `animate-ping` | scales to twice the element's own scale while fading to nothing by three quarters of the loop, on `cubic-bezier(0, 0, 0.2, 1)`, then holds | 1s |
| `animate-bounce` | lifts the element a quarter of its height and drops it back, the lift easing in on `cubic-bezier(0.8, 0, 1, 1)` and out on `cubic-bezier(0, 0, 0.2, 1)` | 1s |

### Keyframe animations of your own

`VelvetKeyframes.Register` names a keyframe animation, as CSS `@keyframes` does, and `animate-<name>` loops it through
the same driver as `animate-pulse`:

```csharp
VelvetKeyframes.Register("wiggle", new[]
{
    new KeyframeStop(0f) { RotateDeg = -3f },
    new KeyframeStop(0.5f) { RotateDeg = 3f },
    new KeyframeStop(1f) { RotateDeg = -3f },
}, durationSec: 1f, timing: new BezierCurve(0.42f, 0f, 0.58f, 1f));
// <div className="animate-wiggle"> loops it; animate-wiggle-[400ms] sets the time.
// animate-[wiggle_400ms_linear_infinite] names the time and timing function as well.
```

A stop holds an opacity, a pixel translate, a scale factor or a rotation, each composing with the element's own value
as the built-in loops do: opacity replaces it, a translate adds to it, a scale multiplies it and a rotation adds to it.
A property between stops runs from one stop that names it to the next, on the curve of the stop it leaves
(`KeyframeStop.Ease`, else the animation's), and starts and ends on the element's own value where no stop at 0 or 1
names it. The bracket form is claimed only with `infinite` and a registered name; a count, a delay or an unknown token
leaves the class unclaimed. Register before the first render that uses the name. The name cannot be a built-in's.

`animate-none` cancels. Of two recognised `animate-*` classes the one Tailwind emits last wins, in either
order, and Tailwind orders them by name: `animate-bounce`, `animate-gradient`, `animate-hue`, `animate-none`,
`animate-ping`, `animate-pulse`, `animate-shimmer`, `animate-spin`. So `animate-none` cancels the three before it
in that list, and the four after it outrank it (`animate-spin animate-none` spins). `animate-gradient`,
`animate-hue` and `animate-shimmer` have no Tailwind utility, so that order is the one the sort gives their names.
An unclaimed name leaves the one before it standing. A bracketed time overrides the loop: `animate-spin-[2500ms]`,
`animate-hue-[5s]`. The two gradient modes are inert without a gradient
([styling-gradients.md](styling-gradients.md)) to pan.

Tailwind's keyframes leave some frames unnamed, and a CSS animation fills those from the element's own value.
The loops do the same, so `opacity-75 animate-pulse` runs between 0.75 and 0.5, `rotate-45 animate-spin` turns on
from 45 degrees, `scale-50 animate-ping` starts at half size and grows to full size, and
`translate-y-[10px] animate-bounce` bounces about that offset. The element's own value is what its classes give
the slot, a named class or an arbitrary one, or a value written into the slot by anything other than the loop or a
Motion play driving that slot. Class values are re-read whenever the element's class list changes, which is how
`hover:` and `dark:` variants reach them, and when something else that decides which rules match the element
changes: a pointer, focus or press event on it or beneath it, a theme switch, a change to its `enabled` prop or an
ancestor's, or a class change on an ancestor made through a render. A class added to an ancestor imperatively, and
an enabled state set with `SetEnabled` outside the prop, are not seen until the next of those. A bounce is measured in the element's own pixels, so it moves nothing until the element has
a laid-out height. The keyframes' `transform` applies beneath the `scale` and `rotate` properties, so a bounce on a
scaled or turned element is scaled and turned with it. `animate-spin` on an element with an uneven `scale` does
not carry it: CSS turns the content beneath the scale and leaves the squash axes where they are,
while a single `rotate` and `scale` turn the squash axes with the element. An even scale is exact.

An important utility of the element's own (`!opacity-50`, `!rotate-45`) outranks the loop, as `!important` outranks a
CSS animation: the loop leaves its slot alone and the utility's value shows. A value written into a looped slot
from outside any Velvet render, such as `element.style.opacity = …` in a callback, is corrected on the loop's next
tick, up to one tick later.

A layoutId move on an element with a running `animate-bounce`, `animate-ping` or `animate-spin` composes with it as
CSS composes a layout animation with a keyframe one: the move writes the element's translate, scale or rotate, and
the bounce's lift, the ping's growth or the spin's turn is added to its frame, so the element keeps bouncing,
pinging or spinning while it moves.

Each mode owns its style slot while it runs, as a CSS animation outranks an element's ordinary
declarations: the gradient pair owns background position, size and repeat, `animate-hue` owns the
filter, `animate-pulse` owns opacity, `animate-spin` owns rotate, `animate-ping` owns opacity and scale, and
`animate-bounce` owns translate. A static utility writing that
slot supplies the element's own value rather than showing, and a `transition-filter` tween and a `Spring` or
`Bezier` Motion channel on a rotate, scale or translate slot driving it are shadowed — the mode's frame is written
over each of their writes and the channel's value is not taken for the element's own. A `Spring` or `Bezier`
Motion `opacity` channel is the exception: it shows over `animate-pulse` for as long as its play drives
it, and the pulse takes the slot back when the play lets go, as Framer Motion runs opacity on the
browser's own animation engine, whose animations outrank a CSS animation. Detaching restores the slot
and the reconciler re-asserts whatever class was under it.

A native transition covering a mode's slot would animate each of the mode's writes, so every mode
suspends one for the length of its run, the way Motion's own drivers do. The pan modes also set
background size and repeat once at attach, before the suspension, so a transition covering either
still takes that one write. Note a transition needs no `transition-*` utility — a bare `duration-*`
leaves UI Toolkit's initial `all` standing, which covers every slot.

The suspension is element-wide, so while a suspended mode runs, the element's *other*
transitions land instantly too. It is taken only when the element's own utility CLASSES name the slot
the mode writes — `animate-pulse transition-colors` keeps its colour fade — and handed back as soon
as a re-render leaves nothing transitioning that slot. Reading the classes means anything that never
reaches the class list is invisible to it — the bracket duration `duration-[400ms]` lands as an
inline value, and so does a `V.Motion` variant swap's own transition, which belongs to the swap. A
swap driving the same slot as the mode is shadowed too. While such a swap is running the element's
inline `transition-property` is the swap's: the suspension is neither taken nor handed back for the
swap's length, and the swap's own completion puts back whichever of the two the element still needs.

## Clocks (holding motion with game time)

A mount chooses the clock its motion advances on, through `MountOptions.MotionClock`:

```csharp
V.Mount(root, tree, new MountOptions { MotionClock = MotionClock.GameTime });
```

- `MotionClock.Realtime`, the default: a `Tween` runs on UI Toolkit's own transitions unless it is on a
  sequence's playback or repeats, which the driver a `Bezier` plays on plays instead (a driven `Tween`); spring and bezier
  plays, `layoutId` moves and `Hooks.UseFrame` step by the panel scheduler's own interval, and the
  `animate-*` loops and `filter-*` transitions read `Time.realtimeSinceStartupAsDouble`.
- `MotionClock.GameTime` reads `Time.timeAsDouble`, Unity's scaled game time.
- A class deriving from `MotionClock` and overriding `NowSec` is a clock the application drives itself,
  such as one a frame-step capture advances by a fixed step.

On any other clock the tree's motion steps by the distance `MotionClock.NowSec` moved since its previous
frame, so a clock that holds still holds it where it is, and one that moves a frame's worth moves it a
frame's worth:

- **Every `V.Motion` play** — a mount enter, an exit, a label change — whatever its `Type`, including the
  wait for its `DelaySec` and stagger slot; a step that passes the delay carries what it passed it by into
  the play. A `Tween` is played by the per-frame driver a `Bezier` plays on, rather than by UI Toolkit's
  transition, which would run on the panel's time: on the tween's own duration, delay and
  `PropertyOverrides`, eased by the curve that transition runs each `Easing` on ([Named eases](#named-eases)). So it
  animates the channels *Driven channels* lists, a `StyleTransition` preset's opacity, translate and scale
  among them, and moves a property outside them with the play (*What a driver does not read*). The play
  completes once its slowest `PropertyOverrides` entry has run, whether or not a channel plays that entry's property.
- **A `layoutId` move**, the opacity a crossfade hands back as it ends, and the rotate and border radius a move
  runs on past its landing.
- **A `filter-*` transition**, including one UI Toolkit would animate itself on the default clock
  ([styling-filters.md](styling-filters.md#transitions)).
- **The `animate-*` loops**, which show the phase of the distance since they started.
- **`Hooks.UseFrame`**, whose delta is the distance the clock moved; a frame over which it did not move
  invokes nothing. `Hooks.UseAnimationSequence` walks its steps on that delta, so its holds wait for the
  clock too.

Any other transition an element's own utility classes declare (`transition-colors` under a `hover:`
colour, say) is UI Toolkit's, and runs on the panel's time on any clock.

## Timelines (`Hooks.UseAnimationSequence`)

Framer Motion's `useAnimate` parity target: `UseAnimationSequence` owns the clock (it is itself built
on `UseFrame`) and walks an ordered `AnimationSequenceStep[]`, so a multi-stage animation ("float, then
emit, then fly to target one at a time, then fire an arrival event") never needs to be hand-rolled with
`UseEffect` + a timer + `UseState`.

A step is exactly one of:

- **`AnimationSequenceStep.To(label, transition?, holdSec?)`** -- activates `label` on the sequence's
  coordinator Motion. Its effect commits the moment the walker *arrives* at the step (not once its hold
  elapses) -- "holds on this step" means the label is already active and the cursor is waiting before
  moving to the next one. A step that omits `transition`, or names one setting nothing but its delay, repeat
  and orchestration, plays 0.3 s on an ease-out, as a segment of Framer Motion's sequence does; `holdSec`
  defaults to that transition's `DurationSec + DelaySec` for a tween or a bezier, lengthened by a
  `Bezier` or `Spring` repeat (see *Repeating a play*). A `Spring`-typed step holds for its
  `DelaySec` plus the duration Framer Motion's sequence gives the same spring (clamped to zero when
  the negative delay consumes the hold): a travel of 100,
  sampled every 50ms until it is within 0.5 of its target and moving at no more than 2 per second, and
  at most 20 seconds — or, for a spring its `DurationSec` describes, the first 50ms sample at or past
  that duration. A label does not tell the sequence how far anything moves, and 100 is the travel
  Framer takes when it cannot read the distance. Framer's sequence hands a spring's duration to the
  spring rather than making the segment instant, so a step whose spring has a `DurationSec` of exactly
  0 (and no `RepeatDelaySec`) plays on its physics knobs where it sets any, and otherwise on the spring
  a 0.01s duration describes, holding 50ms; `state.CurrentTransition` carries that 0.01s duration.
- **`AnimationSequenceStep.Wait(seconds)`** -- holds the current label for `seconds` with no effect of
  its own.
- **`AnimationSequenceStep.Call(callback)`** -- fires `callback` synchronously on arrival, then advances
  immediately (never holds the cursor).
- **`AnimationSequenceStep.Await(taskFactory)`** -- calls `taskFactory` on arrival and holds the cursor
  until the `VelvetTask` it returns settles: the `await` a `useAnimate` caller writes between two
  `animate()` calls, for a wait no clock produces -- a server response, a tap, a dialogue advance. A task
  that settles while the sequence is paused is read once it resumes, so no step after the await commits
  in between. A task that has already settled when the factory returns is crossed in the same frame, as a
  `Call` step is; otherwise the step after it commits on the first frame after the settle, and its hold
  counts that frame's time and none from before it, the wait's included. A task that faults, or cancels on its
  own, throws out of that frame as a throwing `Call` callback does, reaching the nearest error boundary,
  and the cursor moves on from the next frame. The factory receives a `CancellationToken`, which a
  restart, a `deps` change or unmount cancels when it leaves the step with the task still pending; a
  restart or `deps` change cancels it only after reseeding the sequence, so a token callback that throws
  does so out of the restart with the sequence already reseeded. A task the sequence has left
  advances nothing, and a fault it ends in is logged, as `Forget()` logs one. Under the Editor's StrictMode
  mount double-invoke an `Await` at step 0 calls its factory twice, the first call's token cancelled when
  its task is still pending.

**"One at a time" needs no separate multi-target API.** Descendant Motions naming no label of their own inherit
the coordinator's label exactly as they already do for any hand-toggled label change (see "Label
inheritance" above); a `To` step's own `transition` declaring `StaggerChildrenSec` fans that swap out
across those descendants in document order, the same mechanism `V.Motion`'s orchestration knobs already
provide.

`autoplay` (default `true`) starts the sequence on mount; pass `false` and call `controls.Play()` (e.g.
from an `onClick`) to start it on demand. `loop: true` wraps the cursor back to step 0 once the last
step's hold elapses instead of latching `AnimationSequenceState.IsComplete`. `deps` is required and
decides when the sequence restarts from step 0, read as
[§1-4 of the React migration guide](react-migration.md#1-4-what-a-dependency-list-means) describes: null
restarts it on every render, so a sequence that plays once per mount passes `Array.Empty<object>()`, as
`useEffect(fn, [])` would. `controls.Restart()` returns to step 0 and re-commits its effect (including
firing a `Call` step 0's callback again) without implicitly resuming a paused sequence.

`controls` carry part of Framer Motion's sequence playback controls: `play`, `pause`, `speed`, `cancel` and
a read-only `time`. Framer's `stop`, `complete`, `duration` and `then` (its `finished` promise) are not
offered. They drive the sequence's own timeline -- its step cursor and its clock -- and the `Spring` and
`Bezier` plays its steps' labels start, as Framer Motion's controls reach every animation of a sequence. A
play is the sequence's when it starts on a Motion handed `state.CurrentTransition`, or on a descendant
taking its label from that Motion (see "Label inheritance" above), whichever transition the swap itself
plays -- a descendant's mount enter, and a presence child's enter, included when it mounts part-way through.
`state.CurrentTransition` is a copy of the step's transition for that reason: equal to it in every setting
but the zero spring duration the `To` bullet above names, and not the same instance.

- `controls.Pause()` freezes the cursor and holds those plays where they are, their delays included;
  `controls.Play()` resumes both. A play a step starts while the sequence is paused, such as step 0's under
  `autoplay: false`, holds at its start until `Play()`.
- `controls.Speed` is Framer Motion's `speed` (the Web Animations API's `playbackRate`): 1 by default,
  2 plays the timeline and those plays twice as fast, 0.5 half as fast, and 0 holds both as a pause does.
  Setting it re-times the plays already running from the next frame, delays included. A negative, NaN or
  infinite value throws `ArgumentOutOfRangeException`: reverse is not offered (see below).
- `controls.Cancel()` is Framer Motion's `cancel()`: the cursor stops where it is, and each of those plays
  returns to the values it started from and stops there, without its completion running, as a cancelled
  Framer animation leaves its value at its start; the label stays the step's. A `Spring` or `Bezier` play
  the element starts from outside the sequence, an exit included, starts from those values on the channels
  its classes name, as Framer's next animation starts from where the value sits, and the held values on the
  other channels stay where they are, through that play's end too. Translate is one style for both axes: a
  play naming one axis leaves the other held. A play of no duration, a `Tween` left to UI Toolkit's own transition or a teardown takes
  the held values off instead; a driven `Tween` starts from them as a `Bezier` does. Inside the sequence, `controls.Play()` after a cancel starts it again from step 0 and
  `controls.Restart()` reseeds it at step 0 still paused: the plays the reseed starts begin from the held
  values on the channels they name, and every value the cancel held that is still on, whatever its channel,
  comes off once the reseed commits.

A `Tween` play -- the default `Type`, and that of the transition a step naming none takes -- follows the
controls on any clock: on a sequence's playback it is played by the per-frame
driver a `Bezier` plays on, eased by the curve UI Toolkit's transition would run it on
([Clocks](#clocks-holding-motion-with-game-time), [Named eases](#named-eases)). A `Tween` the element starts from outside the sequence, an exit
included, is not on the playback, and on the default clock it stays UI Toolkit's own transition unless it
repeats.

The handle also carries `controls.TimeSec`, the Web Animations API's
`currentTime` and Framer Motion's `time`, read-only: seconds into the timeline, counting each hold at its
authored length. As `currentTime` does, it keeps growing across a loop's passes rather than starting from 0
on each; a completed sequence reads its full length, and a reseed reads 0. Under `iterations` it counts a
`repeatDelaySec` gap as it passes, as Framer Motion's `time` counts `repeatDelay`, so the timeline of `n` passes
of length `L` ends at `n * L + (n - 1) * repeatDelaySec`, with no gap after the last pass. It is read live from
the handle, where `state` is a per-render snapshot.

Seek (a settable `time`) and reverse (`reverse()`, a negative `speed`) are not offered. A timeline of labels
cannot yet sample the interpolated motion between two of them, and running it backwards across a `Call`
step has no settled answer to whether the callback fires again. To reverse a transition a label started,
flip that Motion's `animate` label back: see "Springs" for what an interrupted spring keeps.

### Animating outside the Motion tree (`UseAnimate`)

`Hooks.UseAnimate()` is Framer Motion's `useAnimate`: it returns a `scope` ref and an `Animator`. Give the root element
the ref (`refCallback: scope.SetElement`), then animate elements inside it by reference or by selector, with no
`V.Motion` or variant label involved:

```csharp
var (scope, animate) = Hooks.UseAnimate();

Hooks.UseEffect(() =>
{
    // Alone:
    animate.Animate(".card", new AnimateValues { Opacity = new[] { 0f, 1f }, Y = new[] { 24f, 0f } },
        new StyleTransitionConfig { DurationSec = 0.4f });

    // As a sequence whose segments overlap:
    var controls = animate.Animate(new[]
    {
        new AnimateSegment("#title", new AnimateValues { Opacity = new[] { 1f } }),
        new AnimateSegment(".row", new AnimateValues { X = new[] { -40f, 0f } }, at: AnimateAt.WithPrevious),
        new AnimateSegment("#footer", new AnimateValues { Scale = new[] { 0.9f, 1f } }, at: AnimateAt.Offset(-0.2f)),
    });
    return null;
}, Array.Empty<object?>());

return V.Div(refCallback: scope.SetElement, children: ...);
```

- **Targets.** An element, or a selector resolved among the scope's descendants: `.class`, `#name`, a type name (`Button`),
  compounds of them (`Button.primary`), descendants joined by a space, and groups joined by a comma. A selector call
  throws while the scope ref holds no element.
- **Values.** `AnimateValues` takes keyframe arrays for `Opacity`, `X` and `Y` (pixels), `Scale` (uniform) and `RotateDeg`.
  Two or more run through in turn, evenly spaced over the transition; one is a value to head for from what the element
  shows when that segment starts. They are written as inline styles, over the element's classes, and stay at the last
  keyframe when the animation ends.
- **Transition.** A `StyleTransitionConfig` per call or segment. `Tween` runs `DurationSec` on `Easing`, `Bezier` on its
  control points, and `Spring` as the spring it describes. A `Tween` or `Bezier` eases its keyframes pair by pair, each
  pair over an even share of the duration, as Framer's keyframes generator eases them, but for a single call's
  `Opacity`: that runs its keyframes, evenly spaced, along one easing over the whole duration, as Framer hands opacity
  to the Web Animations API with one easing for the whole animation. A `RepeatDelaySec` or a `Mirror` `RepeatType`,
  even with no `Repeat`, keeps Framer's opacity on its keyframes generator, and so does a `Bezier` with an x outside
  `[0, 1]`, which the browser refuses; Velvet's opacity then eases pair by pair.
  `DelaySec` delays the segment.
- **Per-value transitions.** A `PropertyOverrides` entry naming `"opacity"`, `"translate"` (`X` and `Y`),
  `"scale"`, `"rotate"` or `"all"` times that value, the last entry naming it winning. A single call takes the entry
  in place of the transition, as Framer's `getValueTransition` hands it, so an entry naming no `DurationSec` and no
  `Easing` takes the default below; an entry's `DelaySec` of 0, as one naming none, takes the call's, as Framer's
  `animateMotionValue` reads `valueTransition.delay || transition.delay`. A sequence segment lays the entry over the
  segment's transition, as Framer's sequence does.
- **No transition.** A single call whose transition is null, or names nothing as *Transition semantics* below reads
  one, takes Framer's `getDefaultTransition` for each value: more than two keyframes run 0.8 s on an ease-out, eased
  as *Transition* above says; `X`, `Y`
  and `RotateDeg` the spring of 500 stiffness and 25 damping, and `Scale` the one of 550 stiffness and 30 damping,
  critically damped where it heads for 0, each with a rest speed of 10; `Opacity` a 0.3 s ease of
  `cubic-bezier(0.25, 0.1, 0.35, 1)`. A sequence segment takes no per-value default, as Framer's sequence does not: it
  runs 0.3 s on an ease-out. A `Tween` or `Bezier` naming no `DurationSec` runs 0.3 s too.
- **Springs.** A `Spring` on a single call runs from the first keyframe to the last over the value's own travel, whatever the
  number of keyframes, as Framer's spring does in a production build (a development build of Framer raises an
  invariant past two). A sequence segment of one or two keyframes becomes an easing sampled from the spring, measured
  over the segment's travel, or over 100 where it gives one keyframe, and ends at 20 s if it has not come to rest;
  one of more than two keyframes plays as a tween of `DurationSec` on `Easing`, as Framer's sequence does. A single
  call's spring ends where it comes to rest, however long that takes, as Framer's JSAnimation ends there.
- **Repeat.** `Repeat`, `RepeatType` and `RepeatDelaySec` repeat each value as Framer's `repeat`, `repeatType` and
  `repeatDelay` do: `RepeatDelaySec` holds a pass's last value before the next, and no wait follows the last pass. On a
  single call `Reverse` plays every second pass backwards in time and `Mirror` runs it from the last keyframe back to
  the first on the same curve. A sequence segment repeats as Framer's sequence writes a repeat out: `Reverse` there
  plays as `Mirror`, but for a spring, whose easing it reverses, and a count of 20 or more is not read.
- **Placement.** `AnimateAt` is Framer's `at`: after the previous segment ends by default, `AnimateAt.Time(s)` on the
  timeline, `AnimateAt.WithPrevious` (`"<"`) at the previous segment's start, `AnimateAt.Offset(s)` (`"+0.5"` /
  `"-0.2"`) from the previous segment's end.
- **Controls.** `AnimateControls` carries `Play`, `Pause`, `Speed`, `TimeSec`, `IsFinished`, `Then(callback)`, the
  awaitable `Finished`, `Stop()` (leave the values where they are) and `Cancel()` (put each begun value back at its first
  keyframe). After either, `Finished` never settles and no `Then` callback runs, as Framer's `finished` promise neither
  resolves nor rejects then. A negative or non-finite `Speed` throws.
- **Taken values.** A later call of a value, or a play of the element's own `V.Motion` that names it, ends the call that
  moves it, and such a play goes on from where it is. A segment or a delayed call of it still to begin does not begin. The
  call's other values run on, the other axis of a translate among them; once they have ended, the controls read
  `IsStopped`, `Finished` does not settle and no `Then` callback runs.
- **Lifetime.** The animations step on the mount's frames and stop, as `Stop()` does, when the component unmounts.

Not offered: a stagger option, and values beyond the five above.

**A fixed number of passes** is the overload taking `iterations` in place of `loop` -- the Web Animations
API's `iterations` and CSS's `animation-iteration-count`, so the count includes the first pass and Framer
Motion's `repeat: 2` is `iterations: 3`. Each pass after the first starts again at step 0, re-committing
its effect as `loop` does, and `IsComplete` latches once the last pass's last hold elapses, leaving the
cursor on the last step. `iterations: 0` plays no pass: no step commits, no `Call` fires, and the sequence
reads complete from its mount render on. A negative count throws `ArgumentOutOfRangeException`. A restart
plays every pass again.

A count changed by a re-render applies to the sequence as it plays, as the Web Animations API's
`updateTiming` does: a count no higher than the passes already finished completes the sequence at the next
frame with the end state a normal completion holds, as `animation-fill-mode: forwards` shows the end keyframe: the
last step current and its label and transition adopted, with no skipped `Call` callback run. A count of zero commits
nothing: a mount at zero commits no step, and a count lowered to zero leaves the cursor and label as they are. A count above the finished passes resumes a completed sequence at the
next pass's step 0, after the `repeatDelaySec` gap that follows any pass already played.

`repeatDelaySec` is Framer Motion's `repeatDelay`: seconds the cursor waits on the last step between one
pass and the next, never after the last, so it does not delay completion. It throws
`ArgumentOutOfRangeException` when negative or not finite. Under `loop`, a trailing `Wait` step is the same
gap, since no completion waits behind it.

A finished sequence keeps its last step current, as `animation-fill-mode: forwards` would, while `iterations: 0`
commits nothing, as the default `animation-fill-mode: none` would. Where this differs from the Web Animations API
and CSS: the count is a whole number, where both accept a fraction such as `2.5`.

An alternate direction for the sequence as a whole (CSS's `animation-direction: alternate`, Framer
Motion's `repeatType: "reverse"` on a sequence) is not offered: playing a `Call` step backwards has no
settled answer to whether its callback fires again, and a `To` step played backwards would need the label
before it rather than its own. A single label swap that goes there and back is a `To` step whose
`Bezier` or `Spring` transition repeats (see *Repeating a play*).

## Transition semantics: a node default a pose overrides

Every variant update on a `V.Motion` rides a `StyleTransitionConfig` — mount enters (`initial` → `animate`),
presence enters and exits, and runtime `animate` label changes, whether the label is the Motion's
own or inherited from an ancestor (orchestrated stagger children included). Tweens write the
config's timing as an inline transition for the swap and release it on completion; spring configs
integrate physically instead.

**Which config a swap takes is decided by the pose it is animating INTO.** A `MotionVariant` naming
its own `transition` supplies it; a pose that names none takes the Motion's `transition:`. A transition
that names nothing runs Framer's default for each value (below). That is the direction each of the three
plays reads: a mount enter takes `variants[animate]`, a runtime label change takes the new label's
pose, and an `AnimatePresence` exit takes `variants[exit]` — the pose swapped INTO, not the one left
behind. Framer expresses the same thing as a `transition` key inside a variant object and inside
`exit`.

A destination pose applying no class still supplies its own timing, at a mount enter, a label change
and a removal alike, and an enter whose `variants[initial]` applies no class starts from the Motion's
own classes.

So slow in against fast out is one declaration:

```csharp
static readonly Dictionary<string, MotionVariant> s_menu = new()
{
    ["closed"] = new MotionVariant("opacity-0 scale-95",
        new StyleTransitionConfig { DurationSec = 0.05f }),   // …and out in 0.05s
    ["open"]   = new MotionVariant("opacity-100 scale-100",
        new StyleTransitionConfig { DurationSec = 0.5f }),    // in over 0.5s…
};

V.AnimatePresence(children: new VNode[]
{
    V.Motion(key: "menu", className: "w-40 bg-slate-800",
        variants: s_menu, initial: "closed", animate: "open", exit: "closed"),
});
```

Three consequences worth knowing:

- **Every Motion animates by default.** `V.Motion` without an explicit `transition` is `Fade` for the preset enter and
  exit of a Motion with no variants. A variant play on a transition that names nothing runs each value on the
  transition Framer Motion picks for its type: a spring (500 stiffness, 25 damping) for translate, rotate and skew, a
  stiffer one (550 stiffness, 30 damping, critically damped where it heads for 0) for scale, and a 0.3 s ease of
  `cubic-bezier(0.25, 0.1, 0.35, 1)` for opacity, colours and lengths. A transition names nothing, as Framer's
  `isTransitionDefined` reads one, where the call site gives `V.Motion` no `transition`, `duration` or `easing`, or a
  config sets no knob but `DelaySec`, `Repeat`, `RepeatType`, `RepeatDelaySec`, `StaggerChildrenSec`,
  `StaggerDirection`, `DelayChildrenSec` and `When`; the defaults then run after that delay, on that repeat. A config
  naming any other knob and no `DurationSec` runs 0.3 s, Framer's default duration, and so does `V.Motion` given a
  `duration` or an `easing` and no `transition`: a tween of what it names, on 0.3 s and an ease-out where it names
  neither, in place of the `Fade` preset a Motion with no variants takes. A value neither covers lands with
  the swap, as on any spring. Pass
  `transition: StyleTransitionConfig.None` for an instant, non-animated swap (behind a stagger the child is given, as
  *Springs* says) — and because the
  node's config is only a default, `transition: StyleTransitionConfig.None` beside a timed exit pose
  means exactly that pose animates and the rest are instant. Whether a removal animates is
  decided by the same resolved config, so such an exit plays the pose despite the node's `None`. A label change into a `None` pose, or one whose bezier transition has zero
  duration, with no delay to wait, while an earlier swap is still moving the Motion lands the properties that pose names
  within two frames, and leaves the rest moving. One exception: a value the pose repeats from a moving
  tween's target in another kind of spelling — a stylesheet class for an arbitrary value, such as
  `opacity-100` against `opacity-[1]` — finishes that tween.
- **A pose's transition carries the child-orchestration knobs too.** `StaggerChildrenSec`,
  `DelayChildrenSec` and `When` are read off whichever config drives the swap, so a coordinator's
  pose can orchestrate its inheriting descendants — and a `When = BeforeChildren` wait is measured
  from that pose's own delay and play (see *Orchestration*).
- **`transition-*` utilities are optional for variant swaps.** They still govern property
  changes outside the variant system (a `hover:` state flipping, an arbitrary class toggle); a
  variant swap's inline transition simply takes precedence while it plays and is released
  afterwards.
