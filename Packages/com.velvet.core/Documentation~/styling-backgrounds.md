# Styling notes: background repeat, position and nine-slice

A background image reaches an element through `StyleOverrides.BackgroundImage` (the `styles:` parameter of
the element factories) or through the `bg-[addr:<key>]` class. Three utility families say how that image
fills the element: whether it repeats, where it is anchored, and how it is nine-sliced.

## Image: `bg-[addr:<key>]`

`<key>` is an Addressables key naming a `Texture2D`. The class takes variants and the `!` modifier
(`bg-[addr:panel] dark:bg-[addr:panel-dark]`, `hover:!bg-[addr:lit]`): a variant's image shows while the variant
matches, and what it covered comes back after. The image utilities and a gradient rank as Tailwind ranks rules
declaring `background-image`, so an image beside a gradient under the same variants, or under none, is the one that
shows, and a gradient behind a stronger variant covers an image behind a weaker one. An image that does not load
leaves the others standing.

An image is loaded the first time a class naming it applies, synchronously, so it shows in the frame its variant
starts matching. It is kept from then on for every element that names it.

## Repeat: `bg-repeat-*`

Tailwind's `bg-repeat` family, declared in the bundled stylesheet, so it needs
`VelvetStyleUtilities.AttachTo` like any other stylesheet utility ([setup.md](setup.md)):

| Class | `background-repeat` |
|-------|---------------------|
| `bg-repeat` | `repeat` |
| `bg-no-repeat` | `no-repeat` |
| `bg-repeat-x` | `repeat-x` |
| `bg-repeat-y` | `repeat-y` |
| `bg-repeat-round` | `round` |
| `bg-repeat-space` | `space` |

## Position: `bg-<position>` and `bg-position-[…]`

Tailwind's background-position family. The named utilities are declared in the bundled stylesheet, so
they need `VelvetStyleUtilities.AttachTo` like the repeat family:

| Class | `background-position` |
|-------|-----------------------|
| `bg-top` | `top` |
| `bg-bottom` | `bottom` |
| `bg-left` | `left` |
| `bg-right` | `right` |
| `bg-center` | `center` |
| `bg-left-top` | `left top` |
| `bg-right-top` | `right top` |
| `bg-left-bottom` | `left bottom` |
| `bg-right-bottom` | `right bottom` |

`bg-top-left`, `bg-top-right`, `bg-bottom-left` and `bg-bottom-right` are the same four corners.

`bg-position-[<value>]` takes CSS `background-position`'s one- to four-value forms, with `_` for the
space between them: a value is a keyword (`left`, `right`, `top`, `bottom`, `center`), a length or a
percentage, so `bg-position-[10px_20%]` writes a 10px offset on x and a 20% offset on y. A lone value
leaves the other axis at `center`, a keyword-only pair may come in either order
(`bg-position-[bottom_right]`), and the three- and four-value forms give a keyword other than `center`
its own offset (`bg-position-[right_10px_bottom_20px]`, `bg-position-[center_top_1rem]`). A length or
percentage written without a keyword is an offset from that axis's near-edge keyword (`left` on x, `top`
on y). The value is resolved in C# and written inline, so it works without the stylesheet, and it takes
variants and the `!` modifier like the other bracket families. A length in a unit the element measures,
such as `em` or `vw`, is measured on the element and again when what it measures changes.

`bg-[<value>]` writes the same position where Tailwind reads it as one: under a `position:` or
`percentage:` hint, or untyped where each value is a keyword, a length or a percentage (`bg-[50%]`,
`bg-[center_top]`); a bare `0` is not read as a length there. Tailwind's custom-property forms are read, `bg-position-(<custom-property>)` and
`bg-position-[var(…)]` among them.

A percentage, alone or in a math function, is of the box less the image, as CSS takes it: in a 200px box
showing a 40px image, `bg-position-[calc(50%+10px)]` places the image 90px from the left. A math function
mixing a percentage with a length is measured on the element like an `em` offset, and again when the box,
the image, its `background-size` or a `round` repeat changes. A declined class writes nothing.

While a pan animation holds an axis, a position class added or removed takes effect on that axis when the
animation ends. An important one (`!bg-position-[…]`) takes effect at once, and the pan writes no position
while it is there.

## Nine-slice: `slice-*`

Nine-slicing cuts the background image into four corners, four edges and a centre along four insets. On the
web that is `border-image-slice` with `border-image-repeat` and `border-image-width`; UI Toolkit has no
border image and slices the background image instead, through its `-unity-slice-*` properties. Tailwind has
no utility for either, so Velvet's family follows Tailwind's naming for an edge family (`border-x-*`,
`border-t-*`) and its bracket syntax for an arbitrary value:

| Class | Writes |
|-------|--------|
| `slice-[N]` | `-unity-slice-top`, `-unity-slice-right`, `-unity-slice-bottom`, `-unity-slice-left` |
| `slice-x-[N]` | `-unity-slice-left`, `-unity-slice-right` |
| `slice-y-[N]` | `-unity-slice-top`, `-unity-slice-bottom` |
| `slice-t-[N]` / `slice-r-[N]` / `slice-b-[N]` / `slice-l-[N]` | the one edge |
| `slice-scale-[N]` | `-unity-slice-scale` |
| `slice-sliced` / `slice-tiled` | `-unity-slice-type` |

An inset is a whole, non-negative number, written bare as `border-image-slice` writes it (`slice-[12]`) or
in pixels (`slice-[12px]`), or a non-negative percentage of the background image's size on that axis
(`slice-[25%]`): its height for the top and bottom, its width for the left and right, rounded to a whole
pixel; a percentage past 100 is read as 100, as `border-image-slice` reads an inset larger than the image.
A vector image's size is its saved width and height. A percentage is resolved against the image the element
shows — a `StyleOverrides.BackgroundImage`, a `bg-[addr:…]` image, a baked gradient, one a `refCallback`
set, or else the one its stylesheet resolves — when the inset is applied, and again when Velvet writes or
withdraws an image, when the element's geometry changes, and, with the bundled stylesheet attached, when
the element is restyled. Those are the only times it is read again, so an image written inline from outside
Velvet is followed at the next of them; without the stylesheet, so is a stylesheet image a class change
swaps, since the restyle is not one of them there. A fraction of a pixel, another unit or a negative number
is declined. Withdrawing an image override resolves them against the image that shows without it;
`NineSlicePercentPanelTests` measures that for an element the panel has already styled, with no stylesheet
image behind the override.
`slice-[…]` also takes `border-image-slice`'s two, three and four values, with `_` for the space between
them: `slice-[12_8]` sets the top and bottom to 12 and the right and left to 8, `slice-[12_8_4]` the top,
the right and left, and the bottom, and `slice-[12_8_4_2]` the top, right, bottom and left. Pixels and
percentages mix (`slice-[25%_8]`). The edge classes take one value.
`slice-scale-[N]` takes a non-negative number with no unit and declines a negative one or one with a unit.
A declined class writes nothing.

The insets and the scale are resolved in C# and written inline, so they work without the stylesheet;
`slice-sliced` and `slice-tiled` are stylesheet rules. UI Toolkit tiles only an image imported as a Sprite
whose Mesh Type is Full Rect, as `SliceType.Tiled`'s own documentation states. Both kinds take variants and
the `!` modifier like the other utilities (`hover:slice-[4]`, `md:slice-tiled`, `!slice-[8]`), and a later
edge class overrides the same edge of an earlier `slice-[N]` and gives it back when it is removed, as
`pt-[…]` does beside `p-[…]`.

On a field control the family goes to the input box with the other background utilities, `bg-[addr:…]`
included ([styling-variants.md](styling-variants.md)), so
`V.TextField(className: "bg-[addr:panel] slice-[12]")` slices the box's image. No field factory takes
`styles:`, so a field control a factory builds carries no `StyleOverrides`.

`fill` is accepted before or after the values (`slice-[12_fill]`) and changes nothing, because UI Toolkit
paints a sliced background's centre either way (`NineSlicePlaybackTests` pins it). So a slice **without**
`fill` still paints the centre, where `border-image-slice` leaves it empty. None of the engine's slice
properties addresses the centre — they are `-unity-slice-top`, `-right`, `-bottom`, `-left`, `-scale` and
`-type`, and `SliceType` has two modes, `Sliced` and `Tiled` (`BackgroundRepeatAndSliceTypeUssTests` pins
both) — so an empty centre would need Velvet to paint the background's eight outer pieces itself.

## `StyleOverrides`

For a value computed at runtime, `StyleOverrides` carries the same properties: `BackgroundRepeat`,
`UnitySliceTop`, `UnitySliceRight`, `UnitySliceBottom`, `UnitySliceLeft`, `UnitySliceScale` and
`UnitySliceType`. They are written inline on mount and on every change, and an override that goes away is
cleared.

`StyleOverrides` is Velvet's `style` prop, and it ranks against the utilities as React's `style` does
against `className`: a member wins over a utility writing the same property whichever was written last,
including a variant one (`hover:bg-[#…]`) — except an important one (`!bg-[#…]`), which wins as an
`!important` rule wins over a `style` attribute, a class a play shows while it runs, as a CSS animation
wins over one ([motion.md](motion.md)), and a gesture channel's class (`whileHoverClass` and its siblings), as
a Framer Motion gesture state wins over a `style` value ([styling-variants.md](styling-variants.md)). An override that goes away hands the property back to the
utility. That holds for every member, a keyword value (`StyleKeyword.Initial`, …) included:
`BackgroundRepeat` and `UnitySliceType` lose to an important stylesheet utility (`!bg-no-repeat`,
`!slice-sliced`), and `BackgroundImage` ranks against `bg-[addr:…]` (which `!bg-[addr:…]` makes important),
the gradient utilities and `StyleBackgroundImageResolver.Apply`. A gradient keeps baking under an override or
a `bg-[addr:…]` image, so removing that shows the gradient's current bake; while it shows, the gradient
writes no `background-size` (a Tailwind gradient sets only `background-image`), and an `animate-gradient` or
`animate-shimmer` beside it does not pan. An inline image a `refCallback` wrote is not re-baked over.

An `animate-gradient` or `animate-shimmer` pan holds `background-size`, `background-position` on its axis and
`background-repeat` while it runs; when it stops, each of them still holding the pan's own write gets the
element's own value back — the gradient's stretch-to-fill, whatever a `refCallback` wrote before the pan, the
current `BackgroundRepeat` override — or none, which leaves the property to the classes. One written from
outside while the pan ran keeps that write.

```csharp
V.Div(className: "w-64 h-32", styles: new StyleOverrides
{
    BackgroundImage = new StyleBackground(panelTexture),
    UnitySliceTop = 12, UnitySliceRight = 12, UnitySliceBottom = 12, UnitySliceLeft = 12,
});
```

A pooled element is handed to its next consumer with every slice property and `background-repeat` unset.
