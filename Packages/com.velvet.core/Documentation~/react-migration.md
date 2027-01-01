# Velvet Migration Guide for React Developers

This guide maps the Velvet framework's API to React, since Velvet adopts much of React's design philosophy.  
It also explicitly documents the intentional differences imposed by C# language constraints and the Unity environment, so read it through to the end to avoid the trap of "same name, different behavior."

---

## Table of Contents

1. [Hooks Mapping](#1-hooks-mapping) — including [what a dependency list means](#1-4-what-a-dependency-list-means)
2. [DSL Mapping — JSX → V.*](#2-dsl-mapping--jsx--v)
3. [Lifecycle Mapping](#3-lifecycle-mapping)
4. [Styling Mapping](#4-styling-mapping)
4b. [Tooling Mapping](#4b-tooling-mapping)
5. [Common Rewrite Examples](#5-common-rewrite-examples)
6. [Known Differences](#6-known-differences)

---

## 1. Hooks Mapping

§1-1 through §1-3 below cover every hook with a direct React naming/semantic relationship except
two documented alongside the concept they belong to: `Hooks.UseMemo` sits with the memoization
axes in [§2-3 Components](#2-3-components), and `Hooks.Use` / `Hooks.UseFallback` sit with
[§2-5 Suspense / Error Boundary](#2-5-suspense--error-boundary).

### 1-1. Naming Differences (C# Language Constraints)

In C#, methods conventionally use PascalCase, so the names always differ from React's camelCase hook names. The semantics are, in principle, a 1:1 match with React.

| React | Velvet | Semantic Difference |
|-------|--------|----------------|
| `useEffect(fn, deps)` | `Hooks.UseEffect(fn, deps)` | Nearly equivalent. Runs after its commit, at the next frame boundary after paint, unless something runs it first. As in React, a drain of queued updates, a resumed time-sliced slice, a `V.VirtualList` range, a mount, `MountedTree.Dispose`, the render a resolved `Hooks.Use` read retries and an error boundary's fallback for a `UseFrame` callback's error first run the effects the roots left pending, whichever root they belong to, and a discrete event runs them before its handler's update renders, whether or not there is one; and the effects of a commit React gives the sync lane — a discrete event's, a layout effect's or callback ref's state write's, a `UseSyncExternalStore` or `Hooks.UseStore` change's — run as that commit ends, before paint. An update an effect schedules from any of these flushes is an ordinary one, which waits for the next drain, unless the same flush forces the re-render `UseSyncExternalStore` or `UseStore` asks for when its subscription or snapshot check finds the store changed: that takes the sync lane, and the drain renders again before the flush returns, the scheduled post-paint flush included, taking the ordinary updates with it, as React's sync flush renders every pending sync, input and default lane together; and where the flush preceded a transition — the Transition tier's drain, a parked transition's resumed slice — it renders before the transition. No flush runs inside a layout commit or a passive drain already under way. 2-pass cleanup → effect ordering, each pass taking a commit's components in tree order with children before their parent, however their updates were scheduled or flushed, as React's commit walks the tree, and an earlier commit's ahead of a later one's. A component a time-sliced transition pass rendered before it finished runs its effects after that pass commits, not between its slices. A removed component's cleanup runs in that flush too, not as the component is removed: in the order the removals reached the components, a parent's ahead of its children's, and ahead of an updated component's cleanup unless the updated component comes before, in the tree, the element the removed one was taken out of where the nearest component outside the removal rendered that element, or otherwise before that component |
| `useLayoutEffect(fn, deps)` | `Hooks.UseLayoutEffect(fn, deps)` | Runs synchronously immediately after reconcile, with the committed tree laid out: as a layout read in React forces the reflow, `layout`, `resolvedStyle` and `worldBound` read inside it reflect this commit, on mount as on update, in the panel the tree is mounted on and in its `V.Portal(layer:)` and `V.WorldSpace` panels, and a state update it makes re-renders before the frame is painted. Updates that keep coming from the commit phase — a callback ref or layout effect writing a new value on every commit — stop after 50 nested passes, React's nested-update limit: the update that passes it — a state setter's, or a store change a `Hooks.UseStore` or `Hooks.UseSyncExternalStore` re-renders for — throws an `InvalidOperationException` reading "Maximum update depth exceeded" where it is made, as React's does, so the nearest error boundary takes it, and with none the root unmounts and reports it to `MountOptions.OnUncaughtError`. Velvet also bounds two roots whose commits write each other a new value that way: where one of them is asked to render a 51st time by the other's commits before control returns, the updates queued for it outside a transition are dropped and an error reading "Maximum update depth exceeded" is logged rather than thrown. The factory of a `Hooks.UseImperativeHandle` built in the same commit, and a `refCallback:` attached in it, read the same laid-out tree, and the commit's `Hooks.UseInsertionEffect`s run before its refs attach. What a `CustomStyleResolvedEvent` callback or a control's measure function throws while the commit computes that layout goes to the error boundary of the component, or of the ref's owner, it is computed for, and with none the root unmounts. A commit made inside the panel's own layout pass — the rows a `V.VirtualList` renders as its viewport is laid out, once the list holds them, or a tree mounted from a `GeometryChangedEvent` callback — reads its elements laid out as well. The commit computes the layout without sending `GeometryChangedEvent`s; the panel's layout pass sends them afterwards, one dispatch at a time. **Velvet deviation:** what a UI Toolkit control settles from those events settles in that pass, after the commit, so a layout effect inside a `ScrollView` whose content has just come to overflow reads its scrollers as they were. A commit attaches each `refCallback:` as React's layout phase reaches its element: after everything inside the element and after the layout effects of the components below it, and ahead of the layout effects of the component that rendered the element. A layout effect therefore finds the refs of its own component's elements, of its descendants' and of its earlier siblings' set, and, on mount, an ancestor element's or a later sibling's not yet. A commit detaches each ref it replaces after the cleanups of the components below its element, and before the new ones attach. A `Hooks.UseImperativeHandle` sets up in hook order among its component's layout effects, as React's is one of them. **Velvet deviation:** a ref callback that returns no cleanup is not called with `null` when its element leaves or the callback is replaced, as React 19 calls it; return a cleanup to observe the detach. |
| `useInsertionEffect(fn, deps)` | `Hooks.UseInsertionEffect(fn, deps)` | Nearly equivalent. Runs synchronously after render, before every `UseLayoutEffect` of the same commit. For style injection; must not read layout or refs |
| `useOptimistic(state, updateFn)` | `Hooks.UseOptimistic(state, applyOptimistic)` | Returns `(optimisticState, addOptimistic)`. Every render folds the pass-through state through the outstanding entries in the order `addOptimistic` received them, so an entry still outstanding lands on the authoritative state as it now is rather than on the state it was added over. An entry added while a `startTransition` callback runs — an `async` action's up to the point it first suspends — other than from the callbacks of a commit or passive effect flush the callback runs that the `useTransition` row names, where it finds no transition open, belongs to the innermost transition open there whose `isPending` is lit, and is discarded when that transition settles, or when no `async` action is left in flight (below): whether or not the pass-through state changed, and whether the action succeeded or faulted. An entry added where no such transition is open while an `async` action is in flight — that action's own code past a suspension included — belongs to every action in flight together. As in React, no transition settles while an action is in flight (the `useTransition` row), so the entries are discarded by the render that follows the last one's end, with everything else that waited. An action counts from its start until its task completes, whether or not the component that started it is still mounted, as React's entangled scope waits on the promise: one awaiting a task that never completes holds every transition's updates and entries, its component's unmount included, until the next Play Mode entry. The render `addOptimistic` requests is an ordinary one at the priority a setter called there would take outside a transition, so the value shows before the transition commits. An entry nothing owns is discarded by the component's next render that takes up the updates of transitions, which a deferred render does not while an `async` action is in flight; added where it finds no transition open it logs a warning in the editor, and added in a callback whose starter's component has unmounted it does not. A Transition-lane drain that lands the last work a transition queued renders the component it drains, and any component its pass renders, without that transition's entries, so that commit already shows them gone as React's revert lane does. Where that settle lands inside a flush or inside the terminal slice of a time-sliced reconcile, each component holding the entries is rendered without them before that commit's layout effects run: a holder the pass does not reach, and one it rendered before the settle, included. A holder that is unmounted, hidden under a fallback or in a detached host keeps its render for the scheduler, and so does a settle no flush lands: those revert in a later commit, after the layout effects of the one that settled |
| `useCallback(fn, deps)` | `Hooks.UseCallback(fn, deps)` | Nearly equivalent. In a C# 9 assembly the type argument is inferred for a parameterless `Action` lambda or method group, and for a lambda with typed parameters that is a `Func` of one to three parameters or an `Action` of two or three. Every other lambda or method group takes it explicitly there, as `Hooks.UseCallback<T>(fn, deps)`: a parameterless `Func`, a one-parameter `Action`, a lambda with untyped parameters, a method group with parameters, and a lambda of any other delegate type. A value that already has a delegate type — a delegate variable, or a cast lambda — takes no type argument either: it binds the overload named for its shape where there is one, and `UseCallback<T>` otherwise. No overload takes one type argument, since beside `UseCallback<T>` it would be a candidate for every such explicit call and take some of them over |
| `useContext(Context)` | `Hooks.UseContext(context)` | React parity. Propagates Provider value changes live; see the note below |
| `useTransition()` | `Hooks.UseTransition()` | React parity on the returned tuple: `(isPending, startTransition)` in the same order as React's `[isPending, startTransition]`. The callback marks the updates it schedules synchronously, whichever component owns the state they write — a setter received as a prop included, and a starter still held after the component that declared it unmounted — matching React's ambient transition flag. That last case marks the writes without lighting an `isPending` nobody is left to render. An update made in a commit or a passive effect flush that runs before the callback returns, by whatever the callback calls that renders or flushes at once — a `V.Mount` among them — is not marked where a layout effect, a ref callback, a `UseEffect` or the cleanup of any of them makes it, as React clears the current transition for its commit and for its passive flush: one a layout effect, a ref callback or the cleanup of either makes takes the sync lane as it does outside a transition, and an `addOptimistic` called from those callbacks finds no transition open. The marked writes are queued on the Transition lane, so no render of another lane shows them: Local State below owns what an urgent render before the transition commits shows. As in React, the marking ends where the callback hands control back — for an `async` action, the point it first suspends: it keeps `isPending` true until the task completes, but an update it makes after an `await` that suspended it falls outside the scope its callback opened, so that update takes the Normal lane unless it lands in some other scope — a discrete handler's, or a further `startTransition` call, which is what React's reference tells callers to write for them. An `await` of a `VelvetTask` suspends even where the task had already completed, as JavaScript's `await` resumes in a microtask once the code that called `startTransition` has returned: inside a discrete handler the continuation runs after the handler returns and ahead of the handler's flush, and elsewhere on the main thread's next tick, so the update after it falls outside the scope. An `await` of a completed `Task`, a ValueTask or `Awaitable` does not suspend, because C# continues inline wherever an awaiter it is handed reports completion and those awaiters are not Velvet's: the callback runs on past such an await still inside the scope, and that update is a transition, with `isPending` staying lit until it commits. Wrapping post-`await` updates in the starter makes the two paths agree, since a joined call is a transition on both. An error the callback throws, or an `async` action faults with, is not seen by the caller: it is thrown from the declaring component's next Transition-lane render to the error boundary above it, as React's `startTransition` dispatches it as the `isPending` update where the callback returns. The outcome rendered is that of the call whose callback returned last, an `async` action's included: a later call takes down an error not yet rendered, and an action that settles after a later call returned is not rendered. Once the declaring component has unmounted, the error is dropped, as React's dispatch to an unmounted component does nothing. An update from elsewhere that lands while the action awaits keeps its own priority, discrete input included, and a second `UseTransition()` slot started there has its own `isPending`. As in React, async actions in flight are entangled with each other and with every transition: while one is in flight no render takes up an update a transition made, whichever starter made it and whether before the action began or after, no `isPending` goes false and no error a transition threw is thrown on, and all of it renders together once the last action has completed. A value `UseDeferredValue` defers does not wait for them. `isPending` follows the updates the slot's own callback scheduled, not the Transition lane: a `UseDeferredValue` in the same component holding that lane does not keep the flag lit. Where those updates landed on other components of the same root, they and the cleared flag commit together. An update to a component a `V.Suspense` keeps hidden does not hold the flag up, nor the entries `addOptimistic` made in the transition, as in React. For an `async` action the flag stays lit until no action is in flight as well. Calling the starter renders the declaring component with `isPending` true, on the Urgent lane and ahead of the transition's own render, as React renders it on the sync lane through the optimistic update `startTransition` dispatches before it runs the callback; the writes the callback queued stay on the Transition lane, so that render shows the state from before them. The render that commits them shows the flag cleared, in the declaring component too where another component holds the state they write. The render is asked for as the call hands control back, whatever the callback did: one that queued nothing has the flag rendered lit and then, on the Transition lane, cleared. Where the flag is on screen lit already it asks for none, as React bails out of that render. A call that joins a transition already open asks for no render of its own. An `async` action that suspends keeps the flag lit from its call until its task and every other action in flight complete; one that never suspends is the synchronous case. A same-starter async call joined before an outer action completes keeps that lifecycle open until the joined call completes too |
| `useDeferredValue(value)` / `useDeferredValue(value, initialValue)` | `Hooks.UseDeferredValue<T>(value)` / `Hooks.UseDeferredValue<T>(value, initialValue)` | React parity. Defers the commit of `value` changes to a render of their own behind the transitions, returning the previous committed value during an urgent re-render, while that render and a transition's commit and return the value they are handed — a value built afresh on every render included; the `initialValue` overload returns it on the first render only, then immediately schedules a deferred render toward `value`. A component that a deferred render mounts returns `value` at once, `initialValue` or not. One that a `V.Suspense` hides takes each render in which `value` differs as a first one: it returns `value`, or `initialValue` where given, unless the render is a deferred one, or follows a settled read where a deferred render of the hidden children had suspended and no transition of one of them waits for an `async` action. Change detection is `Object.is`, the same default comparer as `Hooks.UseStore`, with no comparer argument of its own |
| `useSyncExternalStore(subscribe, getSnapshot)` | `Hooks.UseSyncExternalStore<T>(subscribe, getSnapshot)` | Reads a store Velvet does not own: `subscribe` takes the change callback and returns the unsubscribe action, and `getSnapshot` must return a cached snapshot. Velvet's `Store<T>` keeps `Hooks.UseStore`. See [External stores](#external-stores) for subscription identity, the main-thread rule and lanes |
| `useRef()` | Inside a component: `Hooks.UseRef<T>()` / outside a component (e.g. orchestrator): `new Ref<T>()` | For parent→child ref forwarding, pass the orchestrator-side `new Ref<T>()` to the `V.Component<TRef>(body, componentRef, key)` overload |
| `useImperativeHandle(ref, createHandle, deps?)` | `Hooks.UseImperativeHandle<THandle>(handleRef, factory)` / `Hooks.UseImperativeHandle<THandle>(handleRef, factory, deps)` | React parity. Builds a handle via `factory` and writes it into the `Ref<THandle>` the parent forwarded through `componentRef:` (read back inside the child with `ForwardedRef<T>()`); omitting `deps` re-invokes `factory` every render, same as passing no deps array in React |
| `useId()` | `Hooks.UseId(prefix?)` | React parity. Stable ID tied to the component instance and hook-slot position — same value across re-renders, distinct across instances/slots — for label/field association or `aria-*` attributes. Format is `:r{hex}:` (or `{prefix}:r{hex}:`), the same colon-wrapped shape React emits; a `prefix` is honored only on the first render |
| Service Locator hooks such as R3F `useThree()` / react-redux `useStore()` | `Hooks.UseService<T>()` | Obtains a cross-cutting service from the DI container. See 1-2 below for details |

> **Note — Choosing between `UseEffect` and `UseLayoutEffect`**  
> Same as React:
> - `UseLayoutEffect` runs **synchronously before paint**. Use it only for DOM size measurement and layout adjustment
> - `UseEffect` runs **after the commit**, at the next frame boundary after paint, or earlier where React runs it earlier: the `useEffect` row above lists when. Network requests, subscriptions, and heavy work belong here
> Note that writing heavy work in `UseLayoutEffect` blocks the frame

> **Note — When Transition-lane work renders**  
> An update `startTransition` marks and a `UseDeferredValue` derivation render with no fixed delay, as in React, and in a later panel scheduler pass than the urgent render that asked for them. What Velvet holds to is a later pass, not a later frame. A request made inside one of these callbacks, run by the scheduler of the panel the requesting tree is mounted on, renders on the next pass: Velvet's own render drains (so an urgent render one of them commits, reaching `UseDeferredValue`, and a Transition-lane render asking for another), the scheduled `UseEffect` drain, a time-sliced render's resume, the notification of a resource that resolved while its reader was rendering, and a `UseFrame` callback. A request made anywhere else renders on the pass after that: a discrete event handler, including the urgent render its synchronous flush commits (a search box's `UseDeferredValue`) and the `UseEffect`s it flushes before it starts; another panel's callbacks; Velvet's other scheduled work; and code outside every panel. Normal- and Urgent-lane work still queued when a transition drains commits first, in that same pass, without the transition's writes (Local State owns that rule), and a component whose own deferred value is queued has it held back from an urgent pass that renders that component. Transitions render ahead of the deferred values, which a later pass renders and commits, so what one of the two suspends on holds nothing of the other back. An urgent update to a component whose deferred value or transition is queued for the coming pass leaves it there: it renders in that pass, behind the urgent update, so urgent work in every frame does not hold back one that finishes in that pass. One that takes more than one time slice starts over where an urgent update commits between its slices. A transition or a deferred value still uncommitted five seconds after it was queued renders without time slicing. While a time-sliced transition render is parked between slices, a Normal-lane update waits for it to complete, as React keeps its render in progress ahead of a default-lane update, and no transition queued meanwhile starts before the waiting update has rendered; an Urgent or sync-lane update does not wait, and takes the queued Normal work with it.

> **Note — `UseContext` live propagation (React parity)**  
> Like React, Velvet's `UseContext` automatically re-renders consumers when the Provider's value changes.  
> In a sub-tree under a masking inner Provider, the masked consumer is still re-scheduled and re-rendered, but it live-reads the same value from the context cursor, so its output is identical and the reconciler collapses it to a no-op. Velvet does not detect masking (that would be a pure optimization); the observable behavior matches React, which likewise re-renders consumers across `React.memo`.  
> For shared state that needs many subscribers, `Store<T>` + `UseStore(store, selector)` remains more efficient thanks to selective re-render.

### 1-2. Obtaining a Service via DI — `Hooks.UseService<T>()`

The Velvet core is independent of any DI framework, and receives an **`IHookServiceResolver`** abstraction (a minimal interface with a single method) via a Provider to bridge to the host DI container (e.g. VContainer). The canonical hook for obtaining short-lived services (UseCase / Factory / Logger, etc.) directly from a functional component is `Hooks.UseService<T>()`.

```csharp
// For example, services your host container registers:
[Component]
public static VNode UserCard()
{
    var profiles = Hooks.UseService<IProfileUseCase>();
    var logger   = Hooks.UseService<ILogger>();
    // ... use profiles / logger directly
    return V.Div(/* ... */);
}
```

**Mapping to React community canonicals**:

| Use case | React canonical | Velvet |
|------|----------------|--------|
| Direct access to renderer / scene | R3F `useThree()` | `Hooks.UseService<IFoo>()` |
| Obtaining a store via a store provider | react-redux `useStore()` | share the `Store` through a `V.Provider` context and read it with `UseContext` |
| Arbitrary DI container service | (no standard in the React community) | `Hooks.UseService<IFoo>()` |

**Rationale and rules**:

- The host bridge is one small class on the app side — an `IHookServiceResolver` implementation
  wrapping your container (VContainer, Zenject, a hand-rolled locator, …); the Velvet core never
  references any DI framework type
- At the root `V.Mount`, you must wire `V.Provider(HookServiceContext.Ref, value: serviceResolver, children: ...)`
- For **page-scoped view state** (a store, theme, navigation context, …), prefer a typed context
  published with `V.Provider` and read with `UseContext` over resolving services ad hoc
  (separation of responsibilities)
- `UseService<T>()` is a hook, so React's rules of hooks apply: it runs only during a component's render, and
  a call from anywhere else — a Store's async lifecycle method included — throws, as a hook called outside
  a React render does. A Store obtains its UseCase via constructor injection

### 1-2a. Async mutations — `Hooks.UseMutation`

TanStack Query's `useMutation` equivalent. Returns a handle with `Mutate` (fire-and-forget) and `MutateAsync` (awaitable), plus `Status` / `Data` / `Error` / `Variables` snapshots and `Reset`.
It reads its `QueryClient` as `Hooks.UseQuery` does — from `QueryClientContext.Ref`, or the client passed as its
second argument — and throws when there is none, as `useMutation` does without a QueryClientProvider; the
client is the one the first render found.

| React Query | Velvet |
|-------------|--------|
| `useMutation({ mutationFn, onSuccess, onError, onSettled })` | `Hooks.UseMutation(new MutationOptions<TVariables, TData>(MutationFn: ..., OnSuccess: ..., OnError: ...) { OnSettled = ... })` |
| `useMutation({ mutationFn, onMutate, onSuccess, onError, onSettled })` | `Hooks.UseMutation(new MutationOptions<TVariables, TData, TContext>(MutationFn: ..., OnMutate: ..., OnSuccess: ..., OnError: ..., OnSettled: ...))` |
| `mutate(variables)` | `mutation.Mutate(variables)` |
| `mutateAsync(variables)` | `await mutation.MutateAsync(variables)` |
| `mutate(variables, { onSuccess, onError, onSettled })` | `mutation.Mutate(variables, new MutateOptions<TVariables, TData> { OnSuccess = ..., OnError = ..., OnSettled = ... })`; `MutateAsync` takes the same second argument |
| `useMutation({ mutationFn, retry: 3, retryDelay })` | `new MutationOptions<TVariables, TData>(MutationFn: ...) { Retry = new RetryPolicy { Retry = 3, RetryDelay = ... } }` |
| `useMutation({ mutationFn, mutationKey, scope: { id }, meta, gcTime })` | `new MutationOptions<TVariables, TData>(MutationFn: ...) { MutationKey = new QueryKey(...), Scope = new MutationScope(id), Meta = ..., GcTime = ... }`, on every option record |
| `useMutation(options, queryClient)` | `Hooks.UseMutation(options, client)` |
| `mutationFn: (variables, context) => …`, `onSuccess: (data, variables, onMutateResult, context) => …` | `MutationFn: (variables, context) => …`, `OnSuccess: (data, variables, context) => …` (the context records take the `OnMutate` result before `context`); `context` is a `MutationFunctionContext` |
| `useMutation({ …, throwOnError })` | `{ ThrowOnError = true }` or `ThrowOnErrorRule.When(error => …)` |
| `queryClient.setMutationDefaults(key, options)` / `getMutationDefaults(key)` / `defaultMutationOptions(options)` | `client.SetMutationDefaults(key, options)` / `GetMutationDefaults(key)` (shared options) or `GetMutationDefaults<TOptions>(key)` (with functions) / `DefaultMutationOptions(options)` |
| `new QueryClient({ defaultOptions: { mutations } })` | `new QueryClient(new QueryClientOptions { Mutations = new MutationDefaults { … } })` |
| `queryClient.resumePausedMutations()` / `mutationCache.resumePausedMutations()` | `client.ResumePausedMutations()` / `cache.ResumePausedMutations()` |
| `event.observer` on a mutation cache event | `cacheEvent.Observer`, a `MutationObserver` |
| `useMutationState({ filters, select })` | `Hooks.UseMutationState(new MutationStateOptions<TResult> { Filters = new MutationFilters { ... }, Select = mutation => ... })`; `Hooks.UseMutationState(filters)` returns each `MutationState` |
| `useIsMutating(filters)` | `Hooks.UseIsMutating(filters)` |
| `new MutationCache({ onMutate, onSuccess, onError, onSettled })` | `new MutationCache { OnMutate = ..., OnSuccess = ..., OnError = ..., OnSettled = ... }`, handed to `new QueryClient(new QueryClientOptions { MutationCache = ... })` |
| `queryClient.getMutationCache()` / `queryClient.isMutating(filters)` | `client.GetMutationCache()` / `client.IsMutating(filters)` |
| `mutationCache.subscribe(listener)` / `find` / `findAll` / `getAll` / `remove` / `clear` | `cache.Subscribe(listener)` (returns the unsubscribe `Action`) / `Find` / `FindAll` / `GetAll` / `Remove` / `Clear` |

**Lifecycle callbacks.** `OnMutate` runs when the call starts — after the handle has turned `Pending`
with the call's `Variables`, before `MutationFn` — and what it returns is the context that call's
`OnSuccess`, `OnError` and `OnSettled` receive. `OnSettled` runs on both paths, after `OnSuccess` or
`OnError`: with the data and a null exception on success, with default data and the exception on
failure. That is v5's order, and with it v5's optimistic-update recipe: snapshot and write the
optimistic value in `OnMutate`, roll it back from the context in `OnError`, finish in `OnSettled`.
Each call's context is its own, so overlapping calls never see each other's. The context-free option
records carry `OnSettled` too, as an init-only property set in an object initializer; `OnMutate` and the
context are only on `MutationOptions<TVariables, TData, TContext>`, which has no void form: a void
mutation takes `Unit` as `TData` there and returns `Unit.Default`.

**Awaited callbacks.** Every option callback returns a `VelvetTask` (`OnMutate` a `VelvetTask<TContext>`),
and the call waits for it before the next stage, as v5 awaits the promise its callbacks return.
`OnMutate` finishes before `MutationFn` starts, and the value its task produces is the context; a task
that faults fails the call before `MutationFn` is reached. `OnSuccess`, `OnError` and `OnSettled` each
finish before the next one runs, and the outcome is committed to the handle after the last, so the handle
stays `Pending` while a callback is still waiting. A callback with nothing to wait for returns
`VelvetTask.CompletedTask` (or `VelvetTask.FromResult(context)` from `OnMutate`), or is written `async`.
Returning `client.InvalidateQueries(...)` from `OnSuccess` makes the mutation wait for the refetch, as
returning `queryClient.invalidateQueries(...)` does in v5. The per-call callbacks `Mutate` and `MutateAsync`
take are not awaited, as v5 does not await `mutate(variables, { onSuccess })` either.

```csharp
// Loadout is a class, so a context OnMutate never returned arrives as null.
var equip = Hooks.UseMutation(new MutationOptions<ItemId, Unit, Loadout>(
    MutationFn: async (item, context) =>
    {
        await inventoryApi.EquipAsync(item, context.CancellationToken);    // a VelvetTask
        return Unit.Default;
    },
    OnMutate: async (item, _) =>
    {
        await client.CancelQueries(new QueryFilters { QueryKey = new QueryKey("loadout") });
        var previous = inventory.Current.Loadout;   // snapshot
        inventory.Equip(item);                      // optimistic write through a Store action
        return previous;
    },
    OnError: (error, _, previous, _) =>
    {
        // The caller cancelled the request: the server may have applied it, so reload rather than guess.
        if (error is OperationCanceledException) inventory.Reload();
        else if (previous != null) inventory.RestoreLoadout(previous);   // null when OnMutate threw
        return VelvetTask.CompletedTask;
    },
    OnSettled: (_, _, _, _, _) => client.InvalidateQueries(new QueryKey("loadout"))));
```

**Per-call callbacks.** `Mutate` and `MutateAsync` take a `MutateOptions<TVariables, TData>` whose
`OnSuccess`, `OnError` and `OnSettled` run after the hook options' own, once the call's outcome is on the
handle, so they read `Status` / `Data` / `Error` as the call left them. As in v5, only the call the handle
follows delivers them: a newer call, `Reset` and the component unmounting each drop them, while the hook
options' callbacks still run. A throwing per-call callback is logged and costs neither the next one nor the
outcome. Each receives the call's `OnMutate` result as an `object?`, null for the context-free option
records, since the handle's type does not carry `TContext`.

**Unmounting.** Nothing is cancelled: as in v5, where unmounting
only detaches the observer, a call in flight runs to completion and its `OnMutate`, `OnSuccess`, `OnError`
and `OnSettled` run with its real outcome. They are the hook options' callbacks, which outlive the observer
in v5 too; the handle is no longer written and the component no longer re-rendered. A `MutateAsync` in
flight resolves or rejects with the function's own result, and one called after the unmount runs rather than
rejecting, writing no handle. As v5's `mutate` does after its observer has unsubscribed, such a call is taken by
the observer again — the mutation the handle last showed hears it leave a second time — and so stays in the
cache until it is removed by hand or the cache is cleared. Per-call callbacks passed to `Mutate` /
`MutateAsync` are the exception, as in v5: they are dropped once the component has unmounted.

A write that reached the server is therefore never reported as failed because its screen went away, so an
optimistic rollback in `OnError` only sees failures the function itself raised.

**Concurrent calls.** Calling `Mutate` twice starts two runs, neither cancels the other, each
delivers its own callbacks with its own context, and `Status` / `Data` / `Error` / `Variables` are one
snapshot following the newest — so a double-tapped button does not lose the first call's follow-up
write. Starting a call resets all four to that call's own — `Data` included, so a pending call never
shows the previous one's result. Not cancelling on re-entry, following the newest, and clearing
`Data` when a call starts are all v5's behaviour.

**The function context.** `MutationFn` and every callback are handed a `MutationFunctionContext` last, as
v5's `mutationFn`, `onMutate`, `onSuccess`, `onError` and `onSettled` are: the `Client`, and the `Meta` and
`MutationKey` of the options the call started with. The cache's callbacks get the same instance; the per-call
callbacks get one built from the options the component last committed, as v5's observer builds it from its
own. Its `CancellationToken` has **no v5 counterpart**, since v5 hands a mutation no cancellation signal.
It is `default` unless the caller sets `MutateOptions.CancellationToken` on that call,
and only the caller cancels it: an unmount, a later call and `Reset` leave it alone. A function that
honours a token its caller cancelled ends in the `OperationCanceledException`, which fails the call like
any other, so `OnError` receives it and a rollback there can tell it by type, since the request may already
have reached the server.

**`Reset`.** Puts the handle back to `Idle` and abandons whatever is in flight, as v5's `reset()`
detaches the observer from the mutation. The abandoned call is not cancelled: it runs to completion
and still delivers its own callbacks, but neither its result nor its failure reaches the
handle, so resetting a save while it is in flight leaves the handle idle when the save lands.

**When the outcome is committed.** After the handlers, which is when v5 dispatches it. A handler
therefore never reads its own call's outcome: `Status` / `Data` / `Error` still show whatever the
handle showed before it ran — this call pending on the ordinary path, a newer call's outcome where
that call has already settled, `Idle` for a call `Reset` abandoned. `Variables` is not an outcome —
it is written when a call starts, and neither outcome touches it — but a handler reads it under the
same rule: `Reset` clears it and a later call overwrites it, so a superseded call's handler reads the
newer call's variables and a reset one's reads none. Each outcome is written whole: `Data`
is what one call produced and `Error` is how one call failed, so `Data` stands only under
`Status == Success` and `Error` only under `Status == Error` — a pending or reset handle has neither.

**Retries.** Off unless `Retry` is set, as v5's mutations default to `retry: 0`. A `RetryPolicy` runs
`MutationFn` again inside the same call, so between attempts the call stays pending, `OnMutate` runs once
when the call starts and before any pause, `OnSuccess` / `OnError` / `OnSettled` run once for the last
attempt's outcome, as do the per-call callbacks of a call the handle still follows, and a call a newer one has superseded writes nothing
to the handle when its retry lands, as under **Concurrent calls** above. Each attempt calls the
`MutationFn` of the call's own options, as v5's retryer reads `mutationFn` off the mutation on every run, and
gets the call's `CancellationToken`. Unmounting does not end the retries, as it does not cancel the attempt.
The policy itself:

| v5 | `RetryPolicy` |
|----|---------------|
| `retry: 3` | `Retry = 3` (the default once a policy is given) |
| `retry: true` / `retry: false` | `Retry = true` retries every failure without end; `Retry = false` retries none |
| `retry: (failureCount, error) => …` | `Retry = RetryRule.When((failureCount, error) => …)`, which replaces the count: the function alone ends the retries |
| `retryDelay: (failureCount, error) => ms` / `retryDelay: ms` | `RetryDelay = RetryDelayRule.By((failureCount, error) => TimeSpan)` / `RetryDelay = TimeSpan`, defaulting to v5's 1 s doubled per retry and capped at 30 s |
| `networkMode: 'online' \| 'always' \| 'offlineFirst'` | `NetworkMode = NetworkMode.Online` (the default) `\| Always \| OfflineFirst` |

`retryDelay` is asked before `retry` at every failure, the last one included, as the retryer asks them. An
`OperationCanceledException` the attempt throws is a failure like any other, retried while the call's own
token is live; once the caller cancels that token, no further attempt starts.

Pausing follows the retryer and applies to **every** mutation, one without a `Retry` included, as v5 runs every
mutation under `networkMode: 'online'`. Under `Online` a call started offline waits for a connection before its
first attempt, with `IsPaused` true and `MutationFn` not yet called; under `OfflineFirst` it does not wait; under
`Always` nothing waits for a connection. A mutation that needs `Always` and no retries sets
`Retry = new RetryPolicy { Retry = false, NetworkMode = NetworkMode.Always }`, since the policy is where
Velvet holds the mode. The first attempt waits only for what its start needs — the connection under `Online`
and the scope (below) — as v5's retryer waits to start on `canStart`; every retry that comes due waits until
the application is visible and, outside `Always`, a connection. Reading the connection on the application's behalf happens on the main thread, so a
call started elsewhere under `Online` continues on the main thread.

The readings come from `NetworkSignals`, which an application replaces once for every mutation and every
query, and from the policy's `IsOnline` / `IsFocused`, which replace them for one. Both are polled once per
frame. [§1-2b](#1-2b-cached-queries--hooksusequery) states what each reads. The reading gates the retries of every `RetryPolicy`, a
`RetryPolicy.RunAsync` around a `Hooks.Use` loader included.

While a call waits, `MutationResult.IsPaused` is true, and `FailureCount` / `FailureReason` follow v5's reducer:
zero and null when a call starts or succeeds, one more count and the failure for each failed attempt, the
final failure included.

The default wait is wall-clock time on the main thread, checked once per frame and lasting at least one frame as
v5's zero-delay timer does, unaffected by `Time.timeScale`; supply `Wait` to wait on game time.

**Callback error semantics** (TanStack Query v5 parity):

- A throwing **`onSuccess`** handler makes the mutation an **error**: `Status` becomes `Error`, `Error` holds the handler's exception, `onError` runs with that exception, and `MutateAsync` rethrows it to the caller. This matches React Query — the success state is not committed when the handler throws, so `Data` is left empty as well.
- A throwing **`onError`** handler does **not** change the mutation outcome (`Status` / `Error` still become the mutation's own, after the handler has returned). The handler exception is handed to `.Forget()` as a fault, which logs it with `Debug.LogException`, an `OperationCanceledException` included. `MutateAsync` still rethrows the **mutation** exception, not the handler's, and `onSettled` still runs.
- A throwing **`onMutate`**, or one whose task faults, fails the call with its exception before `MutationFn` runs; `onError` and `onSettled` receive it with a default context.
- A callback whose task faults is a throw from it: the rules in this list apply to a fault the same way.
- A throwing **`onSettled`** follows the path it ran on. On success it fails the call as a throwing `onSuccess` does, so `onError` runs with its exception and `onSettled` runs a second time, with it — v5's order, since both handlers sit in the block its failure path catches. On failure it is logged as a throwing `onError` is, and the outcome stays the mutation's own.

**The mutation cache.** Each `Mutate` / `MutateAsync` builds a `Mutation` in the client's `MutationCache`, as
v5's observer builds one per `mutate`, and the handle shows the newest. A `Mutation` carries its
`MutationId`, the option record the hook was given as `Options` (`MutationKey`, `Scope`, `Meta` and `GcTime`
sit on `MutationOptionsBase`, which every option record derives from), its `Meta`, and a `MutationState`
(`Status`, `Variables`, `Data`, `Error`, `Context`, `FailureCount`, `FailureReason`, `IsPaused`,
`SubmittedAt` on the client's clock) replaced whole at every change, with the values boxed. `GcTime` after a
mutation is built, or after a handle stops showing it, the cache removes it, unless it is still pending, in
which case it is checked again `GcTime` later, as v5's `optionalRemove` reschedules; it is not collected while a
handle shows it. `GcTime` is
five minutes unless set, `TimeSpan.MaxValue` never removes it, and the clock is the client's, read once a
frame as a query's is.

`MutationFilters` select mutations as v5's do: `MutationKey` matches the keys it leads, as a query filter's key
does, or only an equal key under `Exact`, and never a mutation without a key; `Status` and `Predicate` narrow
further. `Find` takes `Exact` as true unless it is set, as v5's `find` defaults `exact: true`.

The cache's `OnMutate`, `OnSuccess`, `OnError` and `OnSettled` run for every mutation, each before the option
callback of its name and awaited as it is, handed the variables, the context `OnMutate` returned and the
`Mutation` (so `mutation.Meta` reaches them). A throw from the cache's `OnMutate` or `OnSuccess`, or from its
`OnSettled` after a success, fails the call as the options' would; one from its `OnError`, or from its
`OnSettled` on the failure path, is logged and costs no later callback. Each is handed the call's
`MutationFunctionContext` last. A `Subscribe` listener hears `Added`, `Removed`, `Updated` (with the `MutationActionType`:
`Pending`, `Failed`, `Pause`, `Continue`, `Success`, `Error`), `ObserverAdded` and `ObserverRemoved` as the
handle takes and leaves a mutation (a newer call, `Reset` and unmounting each leave it), and
`ObserverOptionsUpdated` when a commit hands the handle options unequal to those it last applied — the first
commit included, with no mutation. The three observer events carry the handle's `MutationObserver` in
`Observer`, whose `Options` are those it last committed. That commit also applies v5's `setOptions`: where both carry a
`MutationKey` and the two are unequal, the handle is detached as `Reset` detaches it, and otherwise a pending
mutation takes the new options. `QueryClient.Clear` empties the mutation cache too.

**Which options a call runs with.** The options pass through `QueryClient.DefaultMutationOptions` on every
render, v5's `defaultMutationOptions`: whatever they leave null is taken from the defaults
`SetMutationDefaults(key, options)` registered for keys leading their `MutationKey` — merged in registration
order, a later registration winning, a key registered again keeping its place — and then from
`QueryClientOptions.Mutations`. A `MutationDefaults` carries the options every record shares (`MutationKey`,
`Scope`, `Meta`, `GcTime`, `Retry`, `ThrowOnError`), and `GetMutationDefaults(key)` returns those as the
registrations for the key merge them; `GetMutationDefaults<TOptions>(key)` adds the function and callbacks of the
registrations of type `TOptions`, which is what `DefaultMutationOptions` reads for options of that type. A typed option record registered there also supplies its `MutationFn` and
callbacks to options of its own type, so a `MutationFn` may be left null, and a call whose options still have
none fails with `No mutationFn found`, as in v5. A function a registration of another record type sets is
passed over, since it could never be called with the mutation's types: the mutation takes its function from the
next layer down of its own type. A call is built from the options the component last committed, as v5's observer receives them in an
effect, and keeps them once a newer call supersedes it; a later commit hands its options only to the call the
handle shows, while that call is pending.

**`ThrowOnError`.** `true`, or a `ThrowOnErrorRule.When(error => ...)` that accepts the failure, makes the hook
throw the failure the handle shows from the component's render to the nearest error boundary, as v5's
`throwOnError` does; it is read from the options the handle last committed.

**Resuming paused mutations.** `QueryClient.ResumePausedMutations()` wakes every paused mutation of the client
at once rather than at its next once-a-frame reading, while `NetworkSignals` reads online, and does nothing
offline, as v5's does; `MutationCache.ResumePausedMutations()` wakes them whatever the connection reads. A
woken mutation that its network mode or its scope still holds, or one waiting to retry while the application is
not visible, stays paused. The task completes once the function of every mutation woken has settled, which for
a call that fails before its function runs is never, as with v5's promise.

**Scopes.** Mutations whose `Scope` ids are equal run one at a time, in the order they started, whichever
handles started them: a later one is `Pending` with `IsPaused` true — after its `OnMutate` has run, as in v5 —
until every earlier one of the scope has settled, successfully or not, and starts as soon as the one ahead of
it settles, where its `NetworkMode` lets it start: a scope wait is a wait to start, so the application's
visibility does not hold it. Mutations of different scopes, or without one, run side by side.

**`UseMutationState` / `UseIsMutating`.** `UseMutationState` returns what `Select` makes of each mutation its
`Filters` select, in the order the mutations were added — the `MutationState` without a `Select`, which the
result type must then be able to hold. A cache event re-renders the component only when a selected mutation
or its state is a different instance and what `Select` makes of them is not deeply equal to the list last
returned; a deeply equal list is returned as that same list, as v5 shares it with `replaceEqualDeep`. `UseIsMutating(filters)` is the number of pending
mutations those filters select, `UseMutationState` with `Status = Pending` counted, as v5 defines it. Both read
the client as `UseMutation` does.

### 1-2b. Cached queries — `Hooks.UseQuery`

TanStack Query's `useQuery` over a `QueryClient`: a keyed cache shared by every component that reaches
the client, which `Hooks.Use` deliberately is not — `Hooks.Use` stays React's cache-less `use()`
([§2-5](#2-5-suspense--error-boundary)).

| TanStack Query | Velvet |
|----------------|--------|
| `new QueryClient({ defaultOptions: { queries: { staleTime, gcTime } } })` | `new QueryClient(new QueryClientOptions { StaleTime = ..., GcTime = ... })` |
| `<QueryClientProvider client={client}>` | `V.Provider(QueryClientContext.Ref, client, children: ...)` |
| `useQueryClient()` | `Hooks.UseContext(QueryClientContext.Ref)` |
| `useQuery({ queryKey: ['todos', id], queryFn })` | `Hooks.UseQuery(new QueryOptions<T>(new QueryKey("todos", id), context => ...))` |
| `useQuery(options, queryClient)` | `Hooks.UseQuery(options, client)` |
| `useSuspenseQuery(options)` | `Hooks.UseSuspenseQuery(options)` |
| `staleTime` / `gcTime` on one query | `new QueryOptions<T>(...) { StaleTime = ..., GcTime = ... }` |
| `staleTime: 'static'` / `staleTime: (query) => ...` | `StaleTime = QueryStaleTime.Static` / `StaleTimeFn = info => ...`, on one query or on `QueryClientOptions` |
| `initialData` / `initialDataUpdatedAt` | `InitialData = () => ...` / `InitialDataUpdatedAt = ...` or `InitialDataUpdatedAtFn = () => ...`, on the client's `Clock` |
| `refetchOnMount` as `false` / `true` / `'always'` / `(query) => ...` | `RefetchOnMount = QueryRefetchMode.Never` / `IfStale` / `Always`, or `RefetchOnMountFn = info => ...`, on one query or on `QueryClientOptions` |
| `throwOnError: true` / `(error, query) => ...` | `ThrowOnError = true` / `ThrowOnErrorFn = (error, info) => ...`, on one query or on `QueryClientOptions` |
| `retryOnMount: false` / `(query) => ...` | `RetryOnMount = false` / `RetryOnMountFn = info => ...` |
| `<QueryErrorResetBoundary>` / `useQueryErrorResetBoundary()` | `V.Provider(QueryErrorResetBoundaryContext.Ref, boundary, children: ...)` with a `new QueryErrorResetBoundary()` kept across renders / `Hooks.UseQueryErrorResetBoundary()` |
| `enabled` / `enabled: (query) => ...` | `new QueryOptions<T>(...) { Enabled = ... }` / `EnabledFn = info => ...` |
| `select: (data) => ...` | `new QueryOptions<TQueryFnData, TData>(...) { Select = data => ... }` |
| `placeholderData: keepPreviousData` / `(previousData, previousQuery) => ...` | `new QueryOptions<T>(...) { PlaceholderData = QueryPlaceholder.KeepPreviousData }` / `(previousData, previousQuery) => ...`, `previousQuery` a nullable `Query` |
| `refetchInterval` / `refetchIntervalInBackground` as a number and a boolean | `new QueryOptions<T>(...) { RefetchInterval = ..., RefetchIntervalInBackground = ... }` |
| `refetchInterval: (query) => ...` | `RefetchIntervalFn = query => ...`, handed the entry's `Query` |
| `refetchOnWindowFocus` / `refetchOnReconnect` as `false` / `true` / `'always'` | `RefetchOnWindowFocus` / `RefetchOnReconnect` = `QueryRefetchMode.Never` / `IfStale` / `Always`, on one query or on `QueryClientOptions` |
| `refetchOnWindowFocus: (query) => ...` / `refetchOnReconnect: (query) => ...` | `RefetchOnWindowFocusFn` / `RefetchOnReconnectFn` = `info => QueryRefetchMode...`, on one query or on `QueryClientOptions` |
| `queryFn: ({ client, queryKey, signal, meta }) => ...` / `queryFn: () => ...` | `new QueryOptions<T>(key, context => ...)`, reading `context.Client`, `QueryKey`, `CancellationToken` and `Meta` / `new QueryOptions<T>(key, () => ...)` |
| `meta` on a query | `new QueryOptions<T>(...) { Meta = new Dictionary<string, object?> { ... } }`, read back as `Query.Meta` |
| `focusManager` / `onlineManager` | `NetworkSignals.IsVisible` / `IsOnline` |
| `retry` as a number, `true`, `false` or `(failureCount, error) => ...` / `retryDelay` as a function | `new QueryOptions<T>(...) { Retry = 3 \| true \| false \| RetryRule.When((failureCount, error) => ...), RetryDelay = ... }`, or `QueryClientOptions.Retry` / `RetryDelay` for every query |
| `networkMode: 'online' \| 'always' \| 'offlineFirst'` | `new QueryOptions<T>(...) { NetworkMode = NetworkMode.Online \| Always \| OfflineFirst }`, or `QueryClientOptions.NetworkMode` for every query; `Online` is the default |
| `queryKeyHashFn: (queryKey) => string` | `new QueryOptions<T>(...) { QueryKeyHashFn = key => ... }`, or `QueryClientOptions.QueryKeyHashFn` for every query |
| `structuralSharing` as a function | `new QueryOptions<T>(...) { StructuralSharing = (held, arrived) => ... }`, over `object` values as v5's is over `unknown` |
| `notifyOnChangeProps: ['data']` / `'all'` | `new QueryOptions<T>(...) { NotifyOnChangeProps = QueryProperties.Data }` / `QueryProperties.All` |
| `status` / `isPending` / `isSuccess` / `isError` / `data` / `error` / `fetchStatus` / `isFetching` / `isPaused` / `isStale` / `failureCount` / `failureReason` / `isPlaceholderData` / `isRefetching` / `isRefetchError` | `Status` / `IsPending` / `IsSuccess` / `IsError` / `Data` / `Error` / `FetchStatus` / `IsFetching` / `IsPaused` / `IsStale` / `FailureCount` / `FailureReason` / `IsPlaceholderData` / `IsRefetching` / `IsRefetchError` |
| `refetch()` | `result.Refetch()` |
| `queryClient.getQueryData(queryKey)` / `setQueryData(queryKey, updater)` | `client.GetQueryData<T>(key)` / `client.SetQueryData(key, data)` or `SetQueryData<T>(key, held => ...)` |
| `queryClient.invalidateQueries({ queryKey })` / `invalidateQueries(filters, options)` | `client.InvalidateQueries(new QueryKey(...))` / `client.InvalidateQueries(filters, new RefetchOptions { ... })`; both return a task that completes once the refetches settle |
| `queryClient.refetchQueries(filters, { cancelRefetch, throwOnError })` | `client.RefetchQueries(filters, new RefetchOptions { CancelRefetch = ..., ThrowOnError = ... })` |
| `queryClient.cancelQueries(filters, { revert })` | `client.CancelQueries(filters, revert: ...)` |
| `queryClient.removeQueries(filters)` / `resetQueries(filters)` | `client.RemoveQueries(filters)` / `client.ResetQueries(filters)` |
| `queryClient.fetchQuery(options)` / `prefetchQuery(options)` / `ensureQueryData(options)` | `client.FetchQuery(options)` / `client.PrefetchQuery(options)` / `client.EnsureQueryData(options, revalidateIfStale)` |
| `queryClient.getQueryState(queryKey)` | `client.GetQueryState<T>(key)`, a `QueryState<T>` snapshot or null |
| `queryClient.getQueriesData(filters)` / `setQueriesData(filters, updater)` | `client.GetQueriesData<T>(filters)` / `client.SetQueriesData<T>(filters, held => ...)` |
| `{ queryKey, exact, type, stale, fetchStatus, predicate }` filters | `new QueryFilters { QueryKey = ..., Exact = ..., Type = QueryTypeFilter.Active, Stale = ..., FetchStatus = QueryFetchStatus.Fetching, Predicate = query => ... }` |
| `queryClient.clear()` | `client.Clear()` |
| `new QueryCache({ onError, onSuccess, onSettled })` / `new QueryClient({ queryCache })` | `new QueryCache { OnError = (error, query) => ..., OnSuccess = (data, query) => ..., OnSettled = (data, error, query) => ... }` / `new QueryClientOptions { QueryCache = ... }` |
| `queryClient.getQueryCache()` / `queryCache.subscribe(listener)` / `find(filters)` / `findAll(filters)` / `getAll()` / `get(queryHash)` / `remove(query)` / `clear()` | `client.GetQueryCache()` / `cache.Subscribe(e => ...)`, handed a `QueryCacheEvent` / `Find` / `FindAll` / `GetAll` / `Get(query.QueryHash)` / `Remove` / `Clear` |

| `query.state` / `query.options` / `query.setState(state)` / `query.fetch()` / `query.cancel({ revert, silent })` / `query.reset()` / `query.invalidate()` | `query.State`, a `QueryState` snapshot with v5's fields / `query.Options` / `query.SetState(query.State with { ... })` / `query.Fetch()` / `query.Cancel(revert, silent)` / `query.Reset()` / `query.Invalidate()`, which marks the entry and fetches nothing |
| `useIsFetching(filters)` / `queryClient.isFetching(filters)` | `Hooks.UseIsFetching(filters)` / `client.IsFetching(filters)` |
| `useQueries({ queries: [a, b] })` / `useQueries({ queries: [a, b], combine })` | `Hooks.UseQueries(a, b)`, returning a tuple of each query's own `QueryResult` / `Hooks.UseQueries(a, b, (resultA, resultB) => ...)`, for two to four queries |
| `useQueries({ queries })` over a list built at run time, or more than four queries / with `combine` | `Hooks.UseQueries(queries)` / `Hooks.UseQueries(queries, results => ...)`, over a list of `QueryOptions<TQueryFnData, TData>` |
| `useSuspenseQueries(...)` | `Hooks.UseSuspenseQueries(...)`, in the same forms |
| `useInfiniteQuery({ queryKey, queryFn, initialPageParam, getNextPageParam })` | `Hooks.UseInfiniteQuery(new InfiniteQueryOptions<TPage, TPageParam>(key, context => ..., initialPageParam, (lastPage, pages, lastPageParam, pageParams) => ...))`, the page function, its `QueryFn`, handed a `QueryFunctionContext<TPageParam>` with `PageParam` and `Direction` |
| `getPreviousPageParam` / `maxPages` | `GetPreviousPageParam = (firstPage, pages, firstPageParam, pageParams) => ...` / `MaxPages = ...` |
| a page parameter function returning `undefined` or `null` | returning `PageParam<TPageParam>.None`; a value converts to `PageParam<TPageParam>` |
| `data.pages` / `data.pageParams` | `result.Data.Pages` / `result.Data.PageParams`, an `InfiniteData<TPage, TPageParam>` |
| `fetchNextPage()` / `fetchPreviousPage()` / `hasNextPage` / `hasPreviousPage` / `isFetchingNextPage` / `isFetchingPreviousPage` / `isFetchNextPageError` / `isFetchPreviousPageError` | `FetchNextPage()` / `FetchPreviousPage()` / `HasNextPage` / `HasPreviousPage` / `IsFetchingNextPage` / `IsFetchingPreviousPage` / `IsFetchNextPageError` / `IsFetchPreviousPageError` on the `InfiniteQueryResult<TData>` |
| `useSuspenseInfiniteQuery(options)` | `Hooks.UseSuspenseInfiniteQuery(options)` |
| `queryClient.fetchInfiniteQuery({ ..., pages })` / `prefetchInfiniteQuery(options)` / `ensureInfiniteQueryData(options)` | `client.FetchInfiniteQuery(options with { Pages = ... })` / `client.PrefetchInfiniteQuery(options)` / `client.EnsureInfiniteQueryData(options, revalidateIfStale)` |

**One entry per key.** Two keys are the same entry when they hold as many parts and each pair is equal
under `object.Equals`, so a key rebuilt every render names the same entry, and a string or a boxed
number compares by content. A part that is a collection whose type keeps
`object`'s own `Equals` compares by what it holds: an array or a list element by element, in order, as
v5's structural hash compares an array; a dictionary by key and value whatever order its entries were
added in, as v5 sorts an object's keys before hashing it; a set by element, in any order. A collection
type that defines its own equality keeps it. A tuple, a record and an anonymous type are the objects of this
port: each compares by its members, each compared as a part is, so a filter record holding a list names the
same entry whenever it is rebuilt with the same elements, and two record types holding the same members are
two parts. A record that declares its own `Equals` keeps it, and a class that declares none compares by
reference, whatever it holds, so it names a new entry whenever it is rebuilt — a fetch on every render. Make
it a record, or build the key from its fields. A collection part is enumerated on every comparison, so pass a
materialised collection. The Editor warns when a query's key changes on two commits running while printing the
same.

`QueryKeyHashFn`, on one query or on `QueryClientOptions`, is v5's `queryKeyHashFn`: the entry is named by
the string it returns for the key, so two keys it maps to one string are one entry, whatever the rules above
say of them. A query's function replaces the client's. The client's own commands (`GetQueryData`,
`SetQueryData`, `GetQueryState`) use the client's function; a filter with `Exact` compares its key's hash
with the entry's under the function of the options the entry was last handed, as v5 reads `query.options`, and a filter without
it matching the entry's key by prefix as before. An entry named by a function is not the entry the key itself
names, so a query that sets a function and one that sets none read two entries.
Components reading one key share one entry and one request: the first to mount starts it and
the rest join it. A component unmounting takes nothing from the others — the request belongs to the
entry and runs on for them. The entry keeps its result after its last reader unmounts, so navigating
back renders that result on the first render instead of the pending state.

**Network mode.** A query follows v5's `networkMode`, `Online` by default, on the readings of
`NetworkSignals`. Under `Online` a request does not start while the device reads as offline: the query
function is not called, `FetchStatus` is `Paused`, `IsPaused` is true and `IsFetching` false, and the request
starts once the device is online, with the refetch `RefetchOnReconnect` asks for joining it rather than
starting another. `OfflineFirst` makes the first request whatever the connection and pauses only before a retry;
`Always` never pauses for the connection. Every retry that comes due waits until the application is
visible, in every mode, and outside `Always` a connection. A paused entry is a request in flight: it
is selected by `FetchStatus = Paused`, `GetQueryState` reports it, and its entry is not collected while it
waits. The last reader leaving ends it as v5 does: a request whose function read the token, or one with no data to show, is cancelled and the entry put back as it was, while a paused refetch over data whose function has not read it stays in flight. A query's
`NetworkMode` replaces the client's, which replaces the default. Mutations take the same readings through
[`RetryPolicy`](#1-2a-async-mutations--hooksusemutation).

**Freshness.** `StaleTime` defaults to zero, as in v5: a component mounting over a cached result
renders it and fetches again in the background, with `IsFetching` true and `Status` still `Success`. A
result is stale once its age reaches `StaleTime`, and `TimeSpan.MaxValue` keeps it fresh until it is
invalidated. `Data` is the last successful result and stays through a later failure and through a
refetch; a failed request marks it stale, so the next component to mount over it fetches again, unless its
stale time is static (below). Data
that turns stale by age re-renders a component that reads `IsStale`, when its age reaches `StaleTime`:
the wait is polled once a frame on the client's `Clock`, as a retry's is, and ends when the component
unmounts, the data is replaced or the client is cleared. `QueryClientOptions.Clock` replaces the client's stopwatch, for game time that pauses or a
test that advances time by hand.

`QueryStaleTime.Static` is v5's `'static'`: data that never turns stale, not even once invalidated. A
mount, focus or reconnect does not fetch it, `Always` included, and `InvalidateQueries`, `RefetchQueries`
and `ResetQueries` pass over an entry holding data that one of its readers holds static — after a reset,
an entry holds data only where it took initial data. `RefetchInterval` and `result.Refetch()` still fetch.
An entry with no data is loaded on mount and by those commands as any is, but not on focus or reconnect,
which pass over a static query whatever its entry holds.

**Refetching on mount.** `RefetchOnMount` is v5's `refetchOnMount`: whether a component mounting over an
entry that holds data fetches it again — `IfStale`, the default, when the data is stale, `Always` whatever
its age, `Never` not at all. An entry with no data is fetched on mount whatever it says, but for one whose
request failed and that `RetryOnMount`, or a thrown error not yet reset, holds back (below), and a key change is not a mount: it fetches stale data under `Never` too. The render before the subscription already reports
what the subscription will do.

**Initial data.** `InitialData` is v5's `initialData` as a function: an entry with no data takes what it
returns, as if a request had landed it, when a render finds no entry for the key and whenever the query
hands an entry with no data its options. `InitialDataUpdatedAt`, or `InitialDataUpdatedAtFn` in its place,
dates it on the client's `Clock`; left unset, the data dates from the moment the entry takes it, so the
default stale time of zero fetches it again on mount, as in v5. `ResetQueries` returns the entry to its initial data rather than to no data, and initial data is not a fetch:
an entry nothing reads that holds only initial data counts as never fetched, so `RefetchQueries` leaves it
alone. `FetchQuery`, `PrefetchQuery` and `EnsureQueryData` give an entry they create the options' initial
data, and `FetchQuery` returns it without fetching while it is fresh.

**Throwing errors.** `ThrowOnError = true` makes `UseQuery` throw the entry's error from the render, to the
nearest error boundary, once the result is `Error` and not fetching; `ThrowOnErrorFn` decides instead,
handed the error and the entry. Either can be set for every query on `QueryClientOptions`, v5's
`defaultOptions.queries`. `RetryOnMount = false`, or `RetryOnMountFn`, keeps a query mounting over an entry
whose request failed and that holds no data from fetching it, as v5's `retryOnMount`. A
`QueryErrorResetBoundary` lets the queries below it try again after a throw, as v5's does: until its `Reset`
is called, a query that throws its errors counts `RetryOnMount` as false, so mounting over such an entry it
neither fetches it nor renders, throwing the error again; once
reset, the queries below it neither throw nor skip that fetch, and the first of them to commit clears the
reset. Provide one with `V.Provider(QueryErrorResetBoundaryContext.Ref, boundary, ...)` above the error
boundary, keeping the instance across renders as v5's component keeps it in state, and call its `Reset`
from the error boundary's `onReset`. Without a Provider every query shares the context's default boundary,
as v5's do.

**Suspending.** `Hooks.UseSuspenseQuery` is v5's `useSuspenseQuery`: while the result is `Pending` the
component suspends to the nearest `V.Suspense`, its render starting the request or joining the one in
flight. The update to the entry that gives it data or settles the request resumes it, as v5's promise
settles, unless a component is rendering at that moment, in which case it resumes on the main thread's next
turn. An error with no data
behind it is thrown to the nearest error boundary, and a request that fails while the component waits on it
clears the reset of its `QueryErrorResetBoundary`, so the error is thrown rather than fetched again. The
query is always enabled, whatever `Enabled` or `EnabledFn` say, ignores `PlaceholderData` and the throw-on-error settings of the query and the client, and counts a stale time or a
garbage-collection time under a second as a second, so the render after the suspension does not fetch
again.

**Retries.** A request that fails runs again as `Retry` says before the failure becomes the entry's
error: three times by default, as in v5, set for every query on `QueryClientOptions` or for one on its
`QueryOptions`. A number is a count, where zero or less retries nothing; `true` retries without end and
`false` never; `RetryRule.When` asks a function of the failures before this one and the exception. The wait
before each retry is `RetryDelay`, which is handed the same two; by default one second, doubled at each
failure and capped at thirty seconds, as in v5. As v5's retryer does, each failure asks `RetryDelay` for the
wait first and `Retry` whether to retry second, so a failure that is not retried has still asked for its wait.
The wait is measured on the client's `Clock`, is checked once a frame, and lasts at least one frame. While a retry waits, the request is still in flight:
`IsFetching` stays true, `Status` and `Error` stay what they were, which is `Pending` and none for an entry
with no data, and `FailureCount` and `FailureReason` report the failures so far; a request that lands
resets both. A query function that throws before it returns a task fails the request as one returning a
faulted task does, and a `RetryDelay` or a retry function that throws fails it with its own exception. With its last reader gone a request in flight finishes but is not retried, and a
reader that mounts and joins it lets its retries go on, as in v5.

**Re-rendering.** A component re-renders when a property of the result that it has read changes, as
`useQuery` tracks them: one that reads only `Data` does not re-render when a request goes into flight or
lands the value it already held. Until the component has read any property, every change to the result
re-renders it. `NotifyOnChangeProps` replaces what was read with a list — `QueryProperties.All` re-renders
at every change to the result, `QueryProperties.None` never. A property changes when its value does; `Data` is compared by
value where it is a struct or a string and by instance where it is any other class. Clearing the client re-renders every
component reading it, whatever it has read.

**Sharing data between results.** When a request lands, `Data` keeps the instance the entry already held
if the new result is deeply equal to it, and keeps the equal parts of it if it is not, which is
`replaceEqualDeep`, v5's default `structuralSharing`. An array, a `List<T>` and a `Dictionary<TKey, TValue>`
are compared element by element and entry by entry, and a dictionary keeps its comparer; a string, a
number and a struct are equal when `Equals` says so. A class or record the application declares is
compared field by field, base-class fields included, as v5 compares the properties of a plain object:
an instance whose fields are all equal is the one held, and a changed one is a copy of the arrived
instance, copied field by field, carrying the held instance of each field that is equal. The
constructor and any property setter logic are not run, and the arrived instance is not written. An
instance reached again from itself is not entered a second time. A class the framework or the engine
declares (a namespace that is, or lies below, `System`, `Microsoft`, `Unity`, `UnityEngine` or
`UnityEditor`), a delegate and a `UnityEngine.Object` are kept only as the very instance held. `StructuralSharing` replaces all
of that with a function of the data held, null when there is none, and the data that arrived; one that
throws fails the request.

**Changing the key** moves the component to that key's entry: it renders that entry's data, or none,
and a result the old key's request delivers afterwards is never shown as the new key's. A key with
nothing cached renders `Pending`, or the placeholder below.

**Turning a query off.** `Enabled = false` fetches nothing on its own: not on mount, not when its key is
invalidated, not on an interval, focus or reconnect. It reports `IsStale` false and, with nothing cached, `Pending` without `IsFetching`;
`Refetch` still fetches. Turning it on fetches when the entry's data is stale, joining a request in
flight, and the render that turns it on already reports the fetch. Invalidating an entry that a
disabled and an enabled query both read fetches it, since one of its readers is enabled.

**Selecting.** `Select` turns the entry's data into the result's, so a component can read part of an
entry, or another type through `QueryOptions<TQueryFnData, TData>`, which then needs a `Select`. The entry
keeps what the query function returned, and `GetQueryData` reads that. Over the entry's data the select
runs again only when that data's instance or the select's own instance changes, as v5 compares both with
`===`: a delegate held in a field runs once for each new instance of the data, and one built afresh each
render runs every render. What it returns is shared structurally with the result's previous data, so an
equal selection keeps its instance; a `StructuralSharing` function is handed the selection too, as v5's
`replaceData` is. A select that throws makes the result `Error` with its exception,
until the data it ran on is gone: a key change to an entry with no data shows that entry's state.

**Placeholder data.** While the entry is pending with no data, `PlaceholderData` stands in: the result is
`Success` with `IsPlaceholderData` true and `IsFetching` true, and the entry stays without data, so
`GetQueryData` reads none. A failure with no data shows the error, not the placeholder. The function is
handed the data and the `Query` of the last entry this component read that had data and still has it —
default and null when there is none — and returns `QueryPlaceholder<T>`, to which a value converts; a null value is no placeholder.
`QueryPlaceholder.KeepPreviousData` returns the previous data, so paging keeps the old page on screen until
the new one lands. While the result before showed the placeholder, the function is asked again only when
its instance changes. A `Select` applies to the placeholder too, and one that throws there makes an error
that is not flagged `IsPlaceholderData`, as v5's main does.

```csharp
var page = Hooks.UseQuery(new QueryOptions<Todo[]>(new QueryKey("todos", pageIndex), context => api.Page(pageIndex, context.CancellationToken))
{
    PlaceholderData = QueryPlaceholder.KeepPreviousData,
});
// page.Data is the previous page, with page.IsPlaceholderData true, until this page lands.
```

**Fetching again on its own.** `RefetchInterval` fetches an enabled query again each time the interval
has passed on the client's `Clock` since its entry last changed — a request starting, landing or failing
starts it over — or since the interval last came round, whether or not the data is stale, and joins a
request in flight. A render that changes neither the interval nor `Enabled` leaves it running. By default
it waits while the application is not visible, and a tick it skipped is not made up when the application
is shown; `RefetchIntervalInBackground` fetches anyway. When the application becomes visible after being
hidden, or the device comes back online, a mounted query fetches again under `RefetchOnWindowFocus` /
`RefetchOnReconnect`: `IfStale`, the default, when its data is stale, `Always` whatever its age, `Never`
not at all; set them on one query or for every query on `QueryClientOptions`. That refetch joins a request
in flight. `NetworkSignals` holds both readings: online is `Application.internetReachability` not being
`NotReachable`, which can read a local-network-only server as unreachable, and visible is as v5's focus manager reads `document.visibilityState` rather than focus: a window that has lost focus but
is still shown is visible, so alt-tabbing neither pauses nor refetches anything. Velvet asks each platform:
a mobile platform for `Application.isFocused`, since a backgrounded app has lost it; Windows whether the
main thread's top-level window is minimized; macOS whether NSApplication is hidden or, when it has windows,
none is both visible and not miniaturized (no windows reads as visible). Linux and WebGL have no reading and
count as visible. The first failure of a native read, or on Windows the absence of a window to ask, logs one
warning and is latched: every later read answers visible without asking the platform again, until the
scripts reload. No test runs the native readings themselves, so replace them through
`NetworkSignals.IsVisible` where the platform's answer matters.
`NetworkSignals.IsVisible` / `IsOnline` replace them, for an application that reads its window's state or
measures being online for itself. A reading that throws is no reading
to the poll, which then reports no change, and counts as visible or online where one is needed: an interval's
wait and a client's first reading. Only the first failure of each reading is logged.

**Options as functions.** `EnabledFn`, `RetryOnMountFn`, `RefetchIntervalFn`, `StaleTimeFn`,
`RefetchOnMountFn`, `RefetchOnWindowFocusFn`, `RefetchOnReconnectFn` and `ThrowOnErrorFn` are v5's function
forms of those options. Each is handed the entry's `Query` — its `QueryKey`, `Meta`, `Status`, `Data` (the
query function's data, not what `Select` makes of it), `Error`, `FetchStatus` and the rest of its state — and
replaces the value set beside it; the stale-time, mount, focus, reconnect and error functions can also be set
on `QueryClientOptions`, and a query's own setting, in either form, stands ahead of the client's. The interval
function returns a `TimeSpan?` and is asked when the entry changes and at every commit of the component, not
every frame; the enabled function wherever the query's being enabled is read; the stale-time function
wherever the stale time is read; the retry-on-mount function when a component mounts over an entry that failed
with no data, and by the render before that; the mount function when the component first subscribes, and by
the render before that; the focus and reconnect functions each time their signal comes; the error function
over an entry or a result in error; and the mount, focus and reconnect functions only for an enabled query
whose stale time is not static. One that throws during a render throws from the hook, as v5's does, and so
does a stale-time function from `FetchQuery` and `EnsureQueryData`. Elsewhere one that throws counts as no
interval, as `TimeSpan.MaxValue`, as `Never` or as false; a refetch function's failure is logged each time, and
an interval, stale-time, enabled or retry-on-mount function's once per function instance.

**Cancelling a request.** The `CancellationToken` a query function receives is cancelled when a refetch
starts that request over, by `Clear`, and when the last query reading the entry leaves while the request is
in flight; in that last case the entry is put back as it stood before the request, as v5's
`cancel({ revert: true })` does, so a component mounting again fetches afresh. v5 does this for a function
that read its `signal`, and lets any other run on; here a function that read `context.CancellationToken` is
cancelled, and one that did not, a function taking no context among them, runs on and lands its result.
StrictMode's extra cleanup and setup of a mounting component's effects therefore cancels the first request
and starts a second one for a function that reads the token, as in v5.

**Reading and writing the cache by hand.** `GetQueryData` returns an entry's data, default when it has
none or has expired unread. `SetQueryData` writes data as a request landing would: the entry is `Success`
with no error, its data is fresh from that moment, shared structurally with what it held — by the
`StructuralSharing` of the options the entry was last handed, as for an invalidation below — and clears an
invalidation, and the components reading it re-render for what changed. A request in flight keeps running
and lands over it. A key with no entry gets one, which expires after the client's `GcTime` unless a query
reads it. The updater form is handed the data held; a null data or updater result writes nothing.

**Garbage collection.** An entry no query reads is removed once it has gone unread for the longest `GcTime`
any query asked for (five minutes by default), as v5's `scheduleGc` timer removes it, and no client call has
to come first. While an entry that can still expire is held, the client reads its clock once a frame, as a
retry's wait does, so removal lands on the first frame whose reading is at or past the deadline; with only
`TimeSpan.MaxValue` entries, or none, it reads nothing. A query reading the entry again before then keeps it,
and the time starts over when its last reader leaves. `TimeSpan.Zero` removes the entry on the next frame. A query's render builds the entry it reads when there is none, as v5's observer does, and, whatever its `GcTime`, nothing collects that entry before the second time the client's polling of its clock walks the entries, so a commit whose effects run after one such walk still finds it.
As in v5, an entry with a request in flight is kept, and readable, until a whole `GcTime` has passed since
the request settled: the removal never cancels a request, so a request of a query function taking no token
that never settles keeps its entry for as long as the client lives, and the client reads its clock every
frame meanwhile. The loop holds the client weakly, so it does not keep a dropped client alive.

**Invalidating after a mutation.** `InvalidateQueries` takes a filter, as v5's non-exact
`partialMatchKey` does: `new QueryKey("todos")` matches `["todos", 1]` and `["todos"]` alike. A filter part
that is an array or a list matches a part that starts with it, one that is a dictionary matches a part
holding at least the entries it names, each value matched the same way, and any other part, a set
included, must equal its counterpart whole. A matching entry a
mounted component reads is fetched again; a request already in flight for it is cancelled and started
over when the entry holds data, so a result fetched before the write does not land as current. An entry
no enabled query reads is only marked stale, and is fetched by the next component that mounts over it.
The refetch runs with the options the entry was last handed — by the last query to commit over it or to
start a request for it — as v5 refetches a query with its own options: where its readers' query functions
differ, that one's runs, a disabled reader's included. `InvalidateQueries` returns a task that completes once
the requests it started have settled, whatever they did, so a callback that returns it holds the mutation
until the fresh data is in, as v5's does; `RefetchOptions.ThrowOnError` makes it fault with the first failure
instead.

```csharp
var client = Hooks.UseContext(QueryClientContext.Ref)!;
var save = Hooks.UseMutation(new MutationOptions<Todo, Todo>(
    MutationFn: (todo, context) => api.SaveAsync(todo, context.CancellationToken),
    OnSuccess: (_, _, context) => context.Client.InvalidateQueries(new QueryKey("todos"))));
```

**Filters.** `QueryFilters` selects entries for `InvalidateQueries`, `RefetchQueries`, `CancelQueries`,
`RemoveQueries`, `ResetQueries`, `GetQueriesData` and `SetQueriesData`, and every property that is set has
to match. `QueryKey` leads the entry's key, or equals it under `Exact`. `Type` is `Active` for an entry an
enabled query reads and `Inactive` for the rest. `Stale` is the staleness of the query reading the entry (any
one reading it stale), and for an entry nothing reads, whether it has no data or was invalidated.
`FetchStatus` is `Fetching` while a request is in flight and running, `Paused` while it waits for the
connection or the application's visibility (above), and `Idle` otherwise. `Predicate` is handed the entry's
`Query`.

**The query cache.** `QueryCache` holds the client's entries, one `Query` each, the same instance for as long
as the entry stays. `Subscribe` hears an entry `Added` and `Removed` — by `RemoveQueries`, `Clear` and garbage
collection alike — `Updated` with the `QueryActionType` that changed it (`Fetch`, `Success`, `Error`,
`Failed`, `Pause`, `Continue`, `Invalidate`, and `SetState` for `Query.SetState`, initial data, a reverted
cancellation and a reset), and a mounted query `ObserverAdded`, `ObserverRemoved`, `ObserverResultsUpdated` whenever its result
changes, whatever the component reads, and `ObserverOptionsUpdated` when a commit hands it options unequal
to the previous commit's. `OnSuccess` and then `OnSettled` run once a request's data has landed, with the
data the query function returned; a throw from either turns the request into a failure over the data it
landed, as v5's does. `OnError` and then `OnSettled` run once a request fails for good, the latter handed the
data the entry holds, and when `CancelQueries(revert: false)` cancels one; a throw from `OnError` skips
`OnSettled` and is what a `FetchQuery` caller is handed. `SetQueryData` runs none of them. `Find` matches
exactly unless the filters set `Exact = false`, as v5's defaults `exact` to true. `Get` finds an entry by its
`QueryHash`: the string its `QueryKeyHashFn` made, or the key written as JSON is — `["todos",1]` — with each
number other than an `int` suffixed by its type, a dictionary's entries sorted by key as v5 sorts an object's
keys — a string key written as a JSON string, any other as the text its part writes — a set's
elements sorted by their text, and a part compared by its own `Equals` written `#` and a number the cache
gives every part equal to it while an entry holds one, so equal keys hash alike. An invalidation tells the entry's mounted queries before the cache, as v5's dispatch does, so a
result reading `IsStale` turns stale with it. `IsFetching` and `Hooks.UseIsFetching` count the entries selected
that are `Fetching`, a paused one left out.

**Several queries in one hook.** `UseQueries` reads each query of its list as `UseQuery` would and returns the
results in the list's order, so the number of queries can change between renders. The queries over one entry are
handed the observers held over it in the list's order, the first to the first, whatever their positions and whatever
each makes of the entry's data, and one none is left for gets a new one, as v5 hands out its list of the observers of a
`queryHash` in order. Each query's result is its own, from its own `Select`; a query leaving the list leaves its entry, and a commit whose list holds two queries over one
entry logs a warning, in the Editor and a development build, as v5 warns outside production. Two to four
queries passed as their own arguments keep their own data types, and the hook returns a tuple of their results
or hands `combine` each result as its own argument; a list built at run time holds queries of one type. A
property read from a result is tracked for all of them, as v5's `trackResult` shares one set, except from the
result of a query that lists `NotifyOnChangeProps`, which v5 hands back untracked. The first
query whose error its `ThrowOnError` throws is thrown from the hook. With a `combine`, the hook returns what it
makes of the results: it runs again only when a query's result has changed, the queries' keys have changed or
it is another instance, what it returns keeps the previous instance where the two are deeply equal, and the
component re-renders only when that instance changes, or without running it while a suspending query holds no
data, as v5's `shouldSkipCombine` does. A change to one query hands `combine` its new result and each other query's
as the hook last committed or notified it, as v5's `#onUpdate` replaces its own alone, so a change a query's
`NotifyOnChangeProps` leaves out reaches `combine` once a commit follows. `UseSuspenseQueries` takes each query as
`UseSuspenseQuery` does: a render with any result pending starts each pending query's request and suspends
until all of them hold data or have settled.

**Infinite queries.** `UseInfiniteQuery` is `UseQuery` over an entry holding `InfiniteData`: its pages and the
parameter each was fetched with. Its first request fetches the page `InitialPageParam` names. `FetchNextPage`
and `FetchPreviousPage` add one page at their end, named by `GetNextPageParam` from the last page or by
`GetPreviousPageParam` from the first, and fetch nothing where the function returns `PageParam<T>.None`; they
cancel a request in flight over pages the entry holds unless `cancelRefetch: false`, and return a task of the
result once the request settles. Every other request — `Refetch`, an invalidation, a mount over stale pages —
fetches the pages again from the first, with the parameter it was fetched with, then each later one named by
`GetNextPageParam` from the page fetched before it, as many as the entry held, stopping where the function
returns none; a retry of such a request carries on from the page that failed, as v5's does. `MaxPages` drops
the page at the other end once the entry holds more. `HasNextPage` and `HasPreviousPage` read the paging over
the entry's own pages, not the selected data, and `HasPreviousPage` is false without a `GetPreviousPageParam`.
`IsFetchingNextPage` / `IsFetchingPreviousPage` and `IsFetchNextPageError` / `IsFetchPreviousPageError` tell
which end the entry's latest request was for. The page function's request counts as having read the signal once
it reads `context.CancellationToken`. `FetchInfiniteQuery` fetches as many pages from the first as `Pages`
asks, or as the entry holds, at least one.



**Commands on the cache.** `RefetchQueries` fetches the entries a filter selects that a query reads and
is enabled for, and those nothing reads that were fetched before, with the options of that fetch; an entry
written by hand holds no query function and is left alone, and so is one holding data that a reader holds
static. A request in flight over data is cancelled and
started over unless `RefetchOptions.CancelRefetch` is false. `CancelQueries` cancels the token of each
request in flight and, by default, puts the entry back as the request found it; `revert: false` leaves the
cancellation as the entry's `Error` with its data kept. `RemoveQueries` drops the entries and cancels their
requests, and a query reading one moves to a new entry as after `Clear`. `ResetQueries` returns each entry
to the state of one never fetched, or to its initial data, cancelling its request, and then fetches the
active ones. `FetchQuery` returns the entry's data when it is fresh for the options' stale time and otherwise
fetches it, joining a request in flight; it retries nothing unless the options' or the client's `Retry` says
so, where a mounted query left unset by both retries three times, and it faults with the request's failure and is cancelled if the request is.
`PrefetchQuery` is `FetchQuery` that completes whatever happens, and `EnsureQueryData` fetches only an entry
with no data (`revalidateIfStale` also fetches a stale one without waiting for it). An entry any of these
creates expires after its `GcTime` unless a query reads it. `GetQueryState<T>` snapshots an entry as a
`QueryState<T>`, null when there is none. `GetQueriesData<T>` and `SetQueriesData<T>` skip entries holding
another type, since a filter selects across keys.

**Deviations from v5:**

- A query function that returns a task that has already completed, or throws before returning one,
  settles the entry a frame later, after every subscription of the commit, so readers mounting together
  share one request; v5's result arrives a microtask later.
- Sharing into a class instance works on fields where v5 works on enumerable properties, so a private field,
  and one a base class declares, is shared too.
- A key holds one data type. A query reading it as another throws `InvalidOperationException`.
- A client with a mounted query reads `NetworkSignals` once a frame, and a reading that turns true since its
  previous one stands for the event v5's managers listen to. A change that comes and goes within one frame
  is not seen.

### 1-3. State Management (React + Zustand)

Velvet state is organized into two layers — **"component-local state" and "shared Store"** — each modeled on React and Zustand respectively.

#### Local State (React hooks)

| React | Velvet |
|-------|--------|
| `const [v, setV] = useState(initial)` | `var (v, setV) = Hooks.UseState(initial)` (2-tuple: value + `StateUpdater`; call `setV.Invoke(next)` or `setV.Invoke(prev => next)`) |
| `const [s, dispatch] = useReducer(reducer, initial)` | `var (s, dispatch) = Hooks.UseReducer(reducer, initial)` |

- `Hooks.UseState` / `Hooks.UseReducer` use a positional slot scheme. They must be called in **the same order every time** within the same component function (same as React's Rules of Hooks)
- A render that calls a slot-keeping hook (`Hooks.UseState`, `Hooks.UseEffect`, `Hooks.UseMemo`, …) more or fewer times than the previous render throws an `InvalidOperationException` that names the component and continues in React's words: `Rendered more hooks than during the previous render` from the extra call, or `Rendered fewer hooks than expected` once the body returns. It is a render error, so an enclosing error boundary catches it. A hook inside a plain helper method belongs to the component calling the helper, so calling the helper on some renders only is the same violation
- The analyzers report these at edit time, as React's `rules-of-hooks` lint does. VEL102 reports a hook called in a method that is neither a component nor a custom hook named `Use` followed by an uppercase letter or a digit, and a hook in a field or property initializer. VEL101 reports any other hook that sits in a condition, a loop, on the right of `??=` or after `?.`, in a `catch` whose `try` can complete normally, in a `try` that has a `catch` after something that may throw there, after an early return, or in a lambda other than a component's render body that sits inside a component or a custom hook. A hook in an `if` condition, a conditional expression's condition, the left operand of `&&`, `||` or `??`, a `foreach` collection or a `for` initializer runs once, before the branch or the loop, and is not reported. As in React's lint, a call on a member is a hook call only where the receiver is a single name starting with an uppercase letter, as with `Hooks.UseState`, or, in C#, a qualified name that binds to a namespace or a type, as with `Velvet.Hooks.UseState`; a lambda held by a variable of a hook's name is a custom hook. A component is a `[Component]` method, or a method or lambda handed to `V.Component` or `V.Memo` as its render body in the same compilation. Renaming a helper to the custom-hook shape makes each call to it a hook call VEL101 checks. VEL103 reports a component whose declaration calls a hook being called directly as a plain method, since its hooks then run as part of the caller; mount it with `V.Component`. VEL103 reads a call that names the component by a bare name from within its declaring type, or qualified by that type's simple name; a call through `using static`, an alias, a base class or an instance is not reported, and nor is a call that is the whole render body of a lambda handed to `V.Component`. React's lint has no counterpart; React's rules say a component is used only in JSX and never called as a regular function. A test harness calling hooks from a plain method opts out with a `#pragma warning disable` naming VEL102
- `setValue` / `dispatch` are stable references tied to a slot and remain the same reference across re-renders (no additional memoization equivalent to `useCallback` is needed)
- Updates are queued per hook, each with the lane it was written on, as in React's update queues. A render folds in the updates its lane renders, in the order they were written, and leaves the rest queued. Urgent and Normal render together, as React's sync, input-continuous and default lanes do, so only a Transition update waits for a Transition-lane render: an Urgent or Normal render while a `startTransition` write is pending shows the state from before that write plus the non-transition updates, and the Transition-lane render replays the skipped write and every update after it over the state it was skipped from. `setValue.Invoke(prev => next)` and a reducer run on that rebased state, so an updater queued behind another receives the other's result whichever lane renders it, and a component that an ancestor's pass renders keeps its queued transition writes for the render that reaches them. A render outside a flush, such as the retry of a resolved resource, is not a Transition-lane one. A write made during the component's own render takes that render's lane, so the rerun it asks for folds it in
- A `Hooks.UseState` write made while none of that hook's queued updates is scheduled runs its updater at the call, as React's `dispatchSetState` does; an equal result is queued without a render, and a render that folds the write replays the result computed at the call rather than running the updater again. A write made behind a scheduled one runs its updater in the render that folds it, and a replay of such a write runs it again. `Hooks.UseReducer` never computes at the call: every dispatch renders the component, even for a result equal to the state, and the reducer of the render that folds it runs it, as React's `dispatchReducerAction` does

#### Shared State (Zustand-inspired Store)

Velvet's `Store<TState>` is an Atomic Store with a hand-rolled synchronous listener set (no Rx-style
operators or buffering — see `StoreStateNotifier<T>`), corresponding to Zustand's `create()`.

| Zustand | Velvet |
|---------|--------|
| `create<T>((set, get) => ({ ... }))` | `sealed class MyStore : Store<TState> { /* logic */ }` |
| `useStore(myStore, s => s.field)` | `Hooks.UseStore(store, s => s.field)` (inside a component function; obtain `store` via `UseContext`). Subscribes in the commit's passive effects and re-renders on the Urgent lane, inside `startTransition` too, as `useSyncExternalStore` does — see [External stores](#external-stores) |
| `useStore(myStore, s => s.field, shallow)` | `Hooks.UseStore(store, s => s.field, customComparer)` |
| `set(newState)` | `SetState(s => s with { ... })` (protected, inside the Store) |
| `get()` | `store.Current` (snapshot) / `store.Subscribe(...)` / `store.Select(...)` (change notifications) |

Register the store in DI, distribute it with `V.Provider`, and read it with `Hooks.UseContext` and
`Hooks.UseStore`: [§5-2](#5-2-shared-state--store--usestore-zustand-style) has the whole example.

If the selector's return value equals the previous one, no re-render occurs. The default comparer is
`Object.is` rather than value equality, so a selector returning a fresh `record class` instance of
equal content re-renders. Passing `EqualityComparer<TSel>.Default` as the third argument is what skips
that; for a string selector, or a value-type selector other than `float`/`double` — a `record struct`
included — it changes nothing: `Object.is` already gives the same answer as that comparer for both. The
`comparer` parameter points at `StateUpdater<T>`'s remarks, which state each branch.

#### External stores

State that lives outside Velvet — a model object of the game, a service raising its own change
notifications — is read with `Hooks.UseSyncExternalStore`, without mirroring it into a `Store<T>` first:

```csharp
public sealed class Inventory
{
    private readonly List<Action> _listeners = new();
    public IReadOnlyList<Item> Items { get; private set; } = Array.Empty<Item>();

    public Action Subscribe(Action onStoreChange)
    {
        _listeners.Add(onStoreChange);
        return () => _listeners.Remove(onStoreChange);
    }

    public IReadOnlyList<Item> GetSnapshot() => Items;

    public void Add(Item item)
    {
        Items = Items.Append(item).ToArray(); // a new snapshot only when the contents change
        foreach (var listener in _listeners.ToArray()) listener();
    }
}

[Component]
private static VNode InventoryCountRender()
{
    var inventory = Hooks.UseContext(InventoryContext);
    var items = Hooks.UseSyncExternalStore(inventory.Subscribe, inventory.GetSnapshot);
    return V.Label(text: items.Count.ToString());
}
```

It follows React's `useSyncExternalStore`:

- **Snapshots are compared with `Object.is` and must be cached.** A notification re-renders the
  component when `getSnapshot` then returns a value that is not `Object.is`-equal to the one it last
  committed, or throws (the render repeats the call, so the exception reaches the error boundary). So
  `getSnapshot` returns the same instance until the store changes, and in the Editor the hook logs an
  error the first time two consecutive reads in one render differ. A `getSnapshot` that projects a field
  (`() => model.Current.Count`) re-renders when that field changes, not when another one does. A render
  that returns another snapshot than the previous one, or that subscribes, checks the snapshot again
  in its passive effects, so a `getSnapshot` that builds a new snapshot on every read
  re-renders the component after every render until the scheduler's update-depth limit drops the update
  and throws, as the `useLayoutEffect` row describes. In the Editor the caching error is logged once per hook, where React warns only
  once.
- **`subscribe` is called in the passive effects of the first commit and whenever its identity changes.** The hook compares it with the
  previous render's using delegate equality, so a method group on the same instance
  (`inventory.Subscribe`) keeps one subscription across renders, while a lambda capturing a local is a
  new closure every render and re-subscribes on every commit, as an inline subscribe function does in
  React. A render that throws or suspends, and an attempt a render-phase update re-runs, subscribe and
  unsubscribe nothing, and what they read never reaches the effects an earlier commit left pending. The
  StrictMode diagnostic render does not subscribe; StrictMode runs the mount's effects twice, so
  `subscribe` is called, its unsubscribe run, and `subscribe` called again, as React double-invokes a
  mount effect. Switching to another store's `subscribe`
  removes the previous subscription first. Unmounting removes it; an unsubscribe that throws there is
  handled as a throwing effect cleanup is, and the component's other subscriptions are still removed. A change the store makes between
  the render and the subscription, or while `subscribe` runs, re-renders the component once it is subscribed.
- **The change callback must be invoked on the Unity main thread.** Invoked from another thread it
  throws `InvalidOperationException` back to the invoker and schedules nothing; marshal the
  notification to the main thread first. The re-render it schedules takes the Urgent lane and never the
  Transition lane, including when the store is mutated inside `startTransition`. The scheduler flushes
  it from the main thread's posted work rather than waiting for its next frame-boundary callback.
- **Readers in one drain pass see one snapshot.** Within a pass, readers passing equal `getSnapshot`
  delegates — the same method group on the same instance — read the snapshot the pass's first read
  pinned, even when the store changes partway through it, the same guarantee `Hooks.UseStore` gives
  readers of one `Store<T>`; the change re-renders them in a later pass, which pins afresh, the delayed
  tier's included. A reader whose pin the store has moved past renders the pin,
  then asks for that re-render itself in its passive effects. Readers
  holding different closures are not pinned to each other. A render outside a drain — the initial
  mount, a synchronous flush, or a time-sliced render resumed after its drain returned — reads the
  live snapshot. The scheduler's
  resume of a parked time-sliced pass flushes such a re-render first, so readers the pass committed in an
  earlier slice show the changed snapshot before the next slice renders it.

There is no `getServerSnapshot` parameter: nothing renders on a server.

For a Velvet `Store<T>`, `Hooks.UseStore` stays the shorter form, with a selector and a comparer. It
subscribes in the commit's passive effects in the same way, so a change made before they run re-renders
the component once they do, and a change it is notified of re-renders it as `UseSyncExternalStore`'s does,
as Zustand's `useStore` builds on `useSyncExternalStore`: on the Urgent lane, inside `startTransition` too,
flushed from the main thread's posted work. A reader whose render read a pin the store has moved past asks for
that re-render in its passive effects, as `UseSyncExternalStore` does. A `startTransition` callback that only
writes a store queues no transition work, so its `isPending` renders lit and then cleared, waiting on nothing.

### 1-4. What a dependency list means

The Velvet APIs that take a dependency list — the effect hooks, `UseCallback`, `UseMemo`,
`UseImperativeHandle`, `UseBlocker`, `UseAnimationSequence`, and the node-level `V.Memoized` /
`V.MemoizedWithKey` — read it the same way:

| Spelling | Meaning | React equivalent |
|----------|---------|------------------|
| argument omitted | no dependency list: re-run / recompute / rebuild on every render | `useEffect(fn)` |
| explicit `null` | identical to omitting it | *(a type error in React)* |
| `Array.Empty<object>()` | an empty dependency set: run once and never again | `useEffect(fn, [])` |
| one or more values | re-run when any of them changes, compared with `Object.is` semantics | `useEffect(fn, [a, b])` |

`MemoNode.Dependencies`' remarks state which branch each element type takes.

Three consequences worth knowing before writing one:

- `null` never freezes a value. React has no equivalent spelling, so nothing forces the choice — Velvet
  reads it as the absence of a list, which is the harmless direction: a frozen `UseCallback` captures stale
  state silently, whereas an unmemoized one only costs an allocation.
- Where `deps` is a `params` array, an omitted argument would otherwise arrive as an empty array — the
  opposite meaning — so every such API carries a companion overload declaring no deps parameter at all.
  Where `deps` is an ordinary optional parameter instead, its default is already `null`.
- `V.Memoized` / `V.MemoizedWithKey` build a fresh node per call, so a call site in a render body gets a
  rebuild every render. A node instance hoisted out of the render body and handed back unchanged is the
  same node, and keeps the subtree it already built.

---

## 2. DSL Mapping — JSX → V.*

Since C# has no JSX syntax, Velvet builds the VNode tree through `V.*` method calls.

A child list is a C# array, so a long-form factory takes `children: new VNode?[] { ... }`. The shorthand
overloads take their children as `params` arguments instead, with no array written out: `V.Div`,
`V.Button`, `V.ScrollView` and `V.Custom<T>` after a class string, and `V.Fragment(a, b)`. Deep nesting
is split the way it is in React: extract each section into its own `[Component]` (or a private
`static VNode` helper) so the entry render lists sections instead of nesting them.

### 2-1. Basic Elements

| React (JSX) | Velvet | Notes |
|-------------|--------|------|
| `<div className="x">` | `V.Div(className: "x")` | Unity has no HTML elements. Produces a `VisualElement` |
| `<span>text</span>` | `V.Text("text")` | A run of text, materialized as a `Label`. A `<span>` styling part of a sentence is a rich-text tag inside the one `V.Text`, as in `V.Text("a <b>bold</b> word")`. A `<span>` grouping other elements in a line is a `V.Div(className: "flex-row flex-wrap")` |
| `<button onClick={fn}>` | `V.Button(onClick: fn)` | Produces a UI Toolkit `Button` type |
| `<input type="text">` | `V.TextField()` | `placeholder` / `maxlength` / `readonly` are the `placeholder:` / `maxLength:` / `isReadOnly:` parameters. `isDelayed:` has no HTML counterpart: it holds the value back instead of updating per keystroke — see below for what releases it. `inputmode` / `autocorrect` are `keyboardType:` (a `TouchScreenKeyboardType`) / `autoCorrection:`, written to the field's own `keyboardType` / `autoCorrection` |
| `<textarea>` | `V.TextField(multiline: true)` | A render toggling `multiline:` patches the same element, where React swapping `<input>` for `<textarea>` remounts it. Declaring `isPasswordField:` beside it leaves both flags on, a multi-line password field that HTML has no control for |
| `<input type="checkbox">` | `V.Toggle()` | |
| `<input type="range">` | `V.Slider()` | `min` / `max` / `step` are the `lowValue:` / `highValue:` / `step:` parameters. `direction:` (`SliderDirection.Vertical`) and `inverted:` set UI Toolkit's `Slider.direction` and `Slider.inverted` — see below for what null means |
| `<input type="range" step="1">` | `V.SliderInt()` | A UI Toolkit `SliderInt`: `V.Slider`'s parameters over `int`, with an `Action<int>` change handler. The two paragraphs below on `V.Slider`'s parameters and its input hold for it as well |
| `<p>` / `<h1>` | `V.Label()` | UI Toolkit `Label` type |
| `<>{a}{b}</>` | `V.Fragment(a, b)` | `V.Fragment(children, key: "k")` is `<Fragment key="k">` |

A type selector in a stylesheet of your own matches the elements in this table by the type each produces, as a
`button { … }` rule matches a `<button>`: `Label { … }`, `Button.primary { … }`, `VisualElement > Label { … }`.

`V.TextField`'s `placeholder:`, `maxLength:`, `isReadOnly:`, `isDelayed:`, `multiline:`, `keyboardType:`
and `autoCorrection:` are **undeclared** when null, not reset: null is not `placeholder=""`, not
`maxLength: -1`, not `isReadOnly: false` and not `multiline: false`. A member no render has declared
is left wherever a `refCallback:` put it, and one a render declared and a later render dropped goes
back to the value the field carried before any render declared it. The three focus props follow the
same rule — [focus.md](focus.md) states it for those — and so do
`V.Slider`'s `direction:` and `inverted:`: a dropped `direction:` puts back the direction the slider
had before any render declared one, which is horizontal unless something wrote another by then (a
`refCallback:` or `onCreated:`). `lowValue:` and `highValue:` do not follow it: a render changing
either writes both, a null `lowValue:` as 0 and a null `highValue:` as 10.

A `V.Slider` with `direction: SliderDirection.Vertical` has its high end at the top, as Radix's vertical
`Slider` does, and `inverted: true` puts the low end there. Its input is Radix's `Slider`, whatever the
direction and the flag: Home sets the low value and End the high value; PageUp and PageDown move ten
steps; an arrow moves one step, ten with Shift, with no Enter pressed first. The
arrows are Radix's: Up and Right raise the value and Down and Left lower it, except that an inverted
horizontal slider swaps Left and Right and an inverted vertical one swaps Up and Down. `step:` is the
distance one step covers and defaults to 1, as in Radix, and a value a key or a drag gives the slider
lands on the grid of steps counted from `lowValue:`, which is why a slider over 0 to 1 declares
`step: 0.01`; the controlled `value:` is shown as declared. A key aimed at the numeric input field a slider shows is the field's.

A field holding `isDelayed:` releases the typed text into its value on Enter, on losing focus, and on
a render taking the flag off — that third one whether the render declares `isDelayed: false` or drops
the parameter. The render-driven release reports through `onValueChanged:`, so a component that turns
the flag off mid-edit receives the pending text rather than stranding it on screen. A render turning
`multiline:` on leaves that pending text on screen too, still unreleased.

UI Toolkit puts a field's `keyboardType` back to `Default` and its `autoCorrection` back to false when
the field hands focus from its input back to itself (Enter, Shift+Enter in multiline, Escape). A
declared `keyboardType:` or `autoCorrection:` is written again each time focus comes back into the
field; one written from `refCallback:` is not.

`V.TextField` takes `onKeyDown:`, `onKeyUp:`, `onFocus:` and `onBlur:` as an `<input>` does, and
`onSubmit:` for what Enter in an `<input>` does to its form:

- `onKeyDown:` runs before the field takes the key, and a handler calling `StopPropagation()` on the
  event keeps the key out of the field, as `preventDefault()` does in React.
- `onFocus:` and `onBlur:` report focus entering the field from outside it and leaving it for outside
  it. The step where the field hands focus from its input to itself and back, described above, reports
  neither.
- `onSubmit:` receives the field's value on each Enter in a single-line field, after a field holding
  `isDelayed:` has released the typed text into it. Like the browser's implicit submission:
  - a read-only field submits;
  - the input keeps focus and its caret across the submitting Enter, so typing goes on where it was,
    where UI Toolkit alone hands focus to the field on Enter; an Enter that lands on the field itself
    (after Escape, say) submits too;
  - the Enter that arrives while an IME composition is open does not submit;
  - the soft keyboard's Done submits. This is read from the keyboard's status when it blurs the field,
    and has not yet been verified on a device.

  Enter with Ctrl held and Alt not held submits nothing, as in Chrome, where that key reaches the input
  as a line feed rather than the carriage return implicit submission answers. Command is held to the
  same rule, on every platform. A multi-line field never submits, as a `<textarea>` never submits its
  form.

`onCreated:` runs once when the field element is created, as on `V.Slider` and `V.ScrollView`.

A field's `className` background, border, radius, padding, shadow and ring utilities paint the box the value
is shown in, as on an `<input>`; [which factories and utilities that covers](styling-variants.md#payloads-velvet-realises-itself)
is listed with the `[&>*]:` composite notes.

A render changing `maxLength:` leaves the value and a pending edit as they are, uncommitted and
unreported until Enter or blur. A value longer than the limit is shown in full. Typing or pasting past
the limit inserts only as many characters as fit at the caret, and the rest is rejected. A finite
`maxLength:` is not copied onto the field: the field's own `maxLength` keeps a prefix of a longer value,
so the limit is applied to a key or a paste instead. When the same render also takes `isDelayed:` off,
the edit is released as above.

### 2-1a. Event props

| React (JSX) | Velvet |
|-------------|--------|
| `<div onPointerDown={fn}>` | `V.Div(events: new FiberEventBinding[] { new PointerDownBinding { Handler = fn } })` |
| `<div onPointerDownCapture={fn}>` | `V.Div(events: new FiberEventBinding[] { new PointerDownBinding { Handler = fn, Capture = true } })` |
| `<button onClick={a} onKeyDown={b}>` | `V.Button(onClick: a, events: new FiberEventBinding[] { new KeyDownBinding { Handler = b } })` |
| `<button onClick={e => e.preventDefault()}>` | `new ClickedEventBinding { Handler = e => e.PreventDefault() }` in `events:` |
| `<Link to="/a" onClick={fn}>` | `V.Link("/a", events: new FiberEventBinding[] { new ClickedEventBinding { Handler = fn } })` |

Every `V.*` factory that returns an element node (`ElementNode` or `MotionNode`), other than the
class-and-children shorthands below, takes an `events:` array, the way every host element takes every
event prop in React: `V.Div`, `V.Custom<T>`, `V.Label`, `V.Image`, the controls, `V.ScrollView`,
`V.ListView`, `V.SceneView`, `V.Particles`, `V.Anchored`, `V.Draggable`,
`V.Droppable` and `V.Motion`. `V.DndContext` and `V.Sortable` return a component node and take the array for
the element they render.
`ElementFactoryEventsInventoryTests` finds these factories by their return type, so one added later is
held to the parameter too. The class-and-children shorthands of `V.Div`, `V.Custom<T>`, `V.ScrollView` and
`V.Button` have a sibling taking the array between the two, as in `V.Div("p-4", events, child)`. A call that
passes a literal `null` second, with children after it, matches both forms equally and does not compile
until the `null` is cast to `VNode` or to `FiberEventBinding[]`.
`V.VirtualList` takes the array for its `ScrollView`, and `V.Link` and `V.NavLink` for their button. `V.Text` returns a text node and takes none, as a React text node takes no props. The
initializer builders under `Velvet.Experimental` carry the same array as `Events`.

The binding types are declared in `Runtime/Reconciler/FiberEventBinding.cs`. A `ClickedBinding` and a
`ClickedEventBinding` bind only on a `Button`, and a `ChangeEventBinding<T>` only on an element whose
value is a `T` of `float`, `bool`, `string` or `int`; on any other element each binds nothing.

A factory's own `onClick:` or `onValueChanged:` is bound ahead of the array, so both run, the factory's
own first. One delegate is bound on an element once per phase, so a delegate passed both ways runs once,
and a render passing it both ways again leaves the element's bindings as they were. The array is read
and never written, so a component may keep one across renders. A render passing different handlers
rebinds the element, and one passing no array unbinds what an earlier render bound.

The pointer down, up and move, wheel, key, focus in and out, focus and blur bindings derive from
`FiberDispatchedEventBinding`, whose `Capture = true` is React's `on…Capture`: the handler runs as the
event travels down to its target, so capture handlers run outermost first and ahead of every bubble
handler, the target's own included, and bubble handlers innermost first after them. One delegate may be
bound in both phases and runs in each. A render that moves a delegate from one phase to the other
rebinds it. `PointerEnterBinding` and `PointerLeaveBinding` take no `Capture`, as React registers
`onPointerEnter` and `onPointerLeave` without a capture form. `GeometryChangedBinding` takes none either:
it is UI Toolkit's `GeometryChangedEvent`, which has no React counterpart.

A `ClickedEventBinding`'s handler receives the click as a `ClickedEvent`. The bindings of that kind on one
button share one `ClickedEvent` per click, in the order they were bound, and `PreventDefault()` is React's
`event.preventDefault()`: `V.Link` and `V.NavLink` bind their navigation after the caller's `events:` and
skip it when a handler prevented the click, as React Router's `Link` does with its `onClick`. How a
binding crosses a portal is [portals.md](portals.md)'s.

```csharp compile
public static class PointerSurface
{
    [Component]
    public static VNode Render()
    {
        var (presses, setPresses) = Hooks.UseState(0);
        return V.SceneView(null, className: "w-full h-64", events: new FiberEventBinding[]
        {
            new PointerDownBinding { Handler = _ => setPresses.Invoke(presses + 1) },
        });
    }
}
```

### 2-2. Conditionals and Lists

| React | Velvet | Notes |
|-------|--------|------|
| `{cond && <X/>}` | `cond ? V.X() : null` or `V.When(cond, () => V.X())` | `null` is the "render nothing" child, and it holds its slot — see [what a position is](#what-a-position-is). `V.When` takes a factory that runs only while `cond` holds |
| `items.map(x => <X key={k}/>)` | `V.List(items, keySelector, renderer)` | Gives each node the selector's key |
| `items.map(x => <X/>)` | `items.Select(x => V.X()).ToArray()` | Unkeyed nodes, matched by index. VEL600 warns, as React warns about a list child with no key |

VEL600 is a compile-time warning at each `V.*` factory call building a node without a `key:`, or with a null one, that reaches a list: the return of a `Select` selector, a `yield return`, a value stored into an element of an array that is handed to a `V.*` factory or returned, a property's getter included, or an item `Add`, `AddRange`, `Insert` or `InsertRange` puts into a `List<VNode>` that is made an array. An array is followed in a local or a field, and a list in a local, a field, or a parameter taken from a caller that holds one; a range written as an array initializer counts each of its elements. The node is followed through a cast, either branch of a `?:`, a `V.When`'s factory, a local's assignments, the return of a method, local function or delegate the compilation declares, and from a parameter to the argument a call passes it; a trace stops 16 methods, lambdas and locals deep. `V.Text` is not reported, as a string child takes no key in React, and nor is a collection initializer, which writes its children out as an array initializer does. React warns at run time about a keyless element in an array; a built list and children written out at the call site both reach Velvet's runtime as a `VNode?[]`, so the warning is read off the source.

### 2-3. Components

| React | Velvet | Notes |
|-------|--------|------|
| `<MyComponent/>` | `V.Component(MyRender, key: "...")` | `MyRender` is a static method annotated with `[Component]`. Stores are distributed via `V.Provider` + `UseContext` |
| `React.memo(Component)` | `[Component(Memoize = true)]` | An opt-in attribute that compares props one member at a time at the reconcile boundary and bails out of parent re-render if they are equal. The attribute's own remarks state the per-member rule, and which props values skip the member walk |
| React Compiler (automatic memoization) | no annotation (all `[Component]`) | The ILPP `CompilerWeaver` weaves inner automatic memoization with default-on: a cache on the body as a whole and one on each part of it that reads only some of its inputs ([memoization.md](memoization.md#automatic-memoization-of-a-component-body); deviation in the note below). Opt out with `[Component(Compiler = false)]` |
| `useMemo(value, deps)` | `Hooks.UseMemo(() => value, deps)` | Value-memoization hook; recomputes only when a dep changes (use inside render) |
| `useMemo(() => <X/>, deps)` | `Hooks.UseMemo(() => V.X(), deps)` or `V.Memoized(() => V.X(), deps)` | The hook returns a memoized VNode; `V.Memoized` is a node-level escape hatch usable outside render (e.g. expanded by `[MemoizeMethod]`), diff-skipping the subtree |
| `useCallback(fn, deps)` | `Hooks.UseCallback(fn, deps)` | Returns a stable delegate while deps are unchanged |

> **Note — Two memoization axes**  
> `[Component(Memoize = true)]` is equivalent to **React.memo**, bailing out of parent-driven re-render when props are shallow-equal to the previous ones (opt-in). A component that is not memoized is not re-rendered by its parent's re-render either when the parent hands it the node it last rendered from — a node in a bailed component's output, or one the inner automatic memoization below returned from its cache; as in React, it renders again only for work of its own, such as an update or a change to a context it reads.  
> **Inner automatic memoization** (equivalent to React Compiler) is **default-on** for all `[Component]`; the ILPP caches VNode construction keyed on the component's props and hook-derived inputs, compared per [§1-4](#1-4-what-a-dependency-list-means). No annotation needed. `ComponentAttribute.Compiler` states what a render whose inputs compare equal shows, and which components are left unwoven. To exclude a specific Component, use `[Component(Compiler = false)]` (equivalent to React's `"use no memo"`).
>
> [memoization.md](memoization.md#automatic-memoization-of-a-component-body) states what is cached, what each scope is keyed on, what keeps one from being cached, and how to read the report listing what was left out. To keep other work cached across a change, split it out by hand: `V.Memoized(factory, deps)`, `Hooks.UseMemo`, or a child component declared `[Component(Memoize = true)]` (or mounted through `V.Memo`).
>
> A props change accepted by the component comparison invalidates its inner VNode cache. A float member changing from `0f` to `-0f` therefore rebuilds the output even when the enclosing record struct considers those props equal.
>
> `Hooks.UseMemo(factory, deps)` is the value-memoization hook (React's `useMemo`). `V.Memoized(factory, deps)` is a node-level escape hatch that explicitly memoizes a **VNode subtree** (callable outside a render, e.g. what `[MemoizeMethod]` expands to); the reconciler reuses the cached subtree while the deps are unchanged. Both read `deps` per [§1-4](#1-4-what-a-dependency-list-means).

<a id="what-a-position-is"></a>
> **Note — what a position is**  
> A component instance and its hook state belong to the position it is rendered at, as in React. The element a `V.Component` is written into is part of that position, so two containers hold two instances even where nothing else about the two call sites differs:
>
> ```csharp
> V.Div(name: "left",  children: new VNode?[] { V.Component(Counter) })
> V.Div(name: "right", children: new VNode?[] { V.Component(Counter) })
> ```
>
> Those are two counters with two counts. Writing a component into a different container than the previous render did is therefore a fresh mount there and an unmount of the one it left — its state, refs and effects do not travel, and `key:` does not carry them, because a key separates siblings of one container rather than one container from another. A key is still what separates two occurrences **in** one container, and what keeps a reordered sibling matched with itself.
>
> Within one container the position is the slot a child is written at, and a child that renders nothing occupies its own: `cond ? V.Component(Row) : null` unmounts that one instance and leaves the components after it on the slots they already held. A slot whose component changes is a remount rather than a re-bind, so two unkeyed siblings swapping places both start over. The elements that component's output emitted go with it: `cond ? V.Component(Row) : V.Component(Counter)` builds the elements `Counter` renders instead of patching `Row`'s into them, so nothing `Row` rendered there is left behind. The `V.Fragment`s and `V.Provider`s a component is written under inside that container count toward its slot, keyed or not, so one keyed component under two sibling wrappers is two instances, and moving it from one wrapper into another is a remount, as in React.
>
> A component keeps the elements it rendered wherever its siblings move it, as in React: a keyed component that a reorder or an inserted sibling moves takes its elements to its new slot, whether it is written into an element, under a `V.Fragment` or at the root, and what it rendered into them or into its `V.Portal` keeps its state. A moved element stays on its panel: no `DetachFromPanelEvent` or `AttachToPanelEvent` reaches it, a transition on it goes on, and it keeps a pointer it captured, where a browser ends both as `insertBefore` moves the node. An unkeyed element is matched by the index it is written at in the output of the component that renders it — among the children of the `V.Fragment`, `V.Provider` or other wrapper it is written under there, if any — as in React. What that component's siblings render does not move it; nor does a sibling written before it in that output turning to `null`, or a `V.Fragment` or component written there rendering more or fewer elements. A keyed `V.Fragment` a component returns as its whole output keeps its key, so changing that key remounts what the Fragment holds, as in React; an unkeyed one is the component's output itself. Likewise an unkeyed `V.Fragment` that is an element's, a `V.Motion`'s, a `V.Portal`'s or a `V.WorldSpace`'s only child stands for that parent's children, as React unwraps an unkeyed top-level Fragment under any parent; one written among siblings takes one slot, so moving an unkeyed element into or out of it is a remount.
>
> An element's `key:` is compared with the other elements its own component renders into the container, not with a sibling component's: two components that each render an element keyed `"title"` into one container keep both elements across a re-render, as in React.
>
> A `V.Memoized`'s dependency-cache entry belongs to the same kind of position: the component whose output holds the memo, the `V.Portal` it is written under if there is one, the element the memo's output lands in, and its slot there — counted through the `V.Fragment`s, `V.Provider`s and other wrappers that enclose it inside that element and that output, so wrapping a memo in a `V.Fragment` gives it a new slot. Two containers each holding a memo at their first child cache separately, as do two components that each memoize their own first child into one container. An explicit `key:` stands in for the memo's own index and nothing above it: it keeps the entry across a reorder of the siblings it is written beside, and two `V.ListFragment`s keep apart the memos they each key alike. What the memo renders is placed the same way: under a keyed memo it keeps its state across that reorder, and under an unkeyed one it is placed by the memo's slot, so after a reorder a keyed component there remounts and an unkeyed one takes over the state of whatever held that slot. The entry goes when Velvet tears down that component, that Portal or that element — a Portal moving its children to another element included — so a memo written into a replaced container, or held by a component that remounts, computes again. When recomputation reuses a node from the prior result, the current cached tree keeps that node’s properties and children intact.
>
> Sibling **elements** are matched by position the same way, a `null` among them holding its slot: in `cond ? V.Div(V.Component(Row)) : null` beside a second such `V.Div`, the surviving wrapper keeps its own element and the `Row` inside it keeps its own state, keyed or not.

A container of direct plain elements warns once for each repeated sibling key, on mount and every update; both siblings render. An update with unique sibling keys produces no duplicate-key warning, even if the previous render repeated a key. Sibling components that share a key both render, the repeat is warned about, and each keeps its own state. A later render in which the repeats keep their relative order keeps each sibling's elements.

### 2-4. Context

| React | Velvet | Notes |
|-------|--------|------|
| `<ThemeContext.Provider value={v}>` | `V.Provider(ThemeContext, v, children)` | A functional form that takes the Context as its first argument |
| `useContext(ThemeContext)` | `Hooks.UseContext(ThemeContext)` | Callable only inside a component function. Propagates Provider value changes live (React parity) |

### 2-5. Suspense / Error Boundary

| React | Velvet | Notes |
|-------|--------|------|
| `<Suspense fallback={<Spinner/>}>` | `V.Suspense(fallback, children)` | Equivalent |
| `<Activity mode={mode}>` | `V.Activity(mode, children)`, with `ActivityMode.Visible` or `ActivityMode.Hidden` | React parity. It adds no element of its own. A hidden one keeps its children's state and elements with `display: none`, a Portal's children included, and runs the cleanups of their layout effects, refs and passive effects; showing it sets them up again, and insertion effects stay. The children of a hidden one, and the updates made inside it, render once no other work is queued, time-sliced as a transition's render is, and in one piece once it has waited five seconds, so that updates in every frame cannot hold it back for good. What subscribes or registers for a component — `Hooks.UseStore`, `Hooks.UseMutation`, `Hooks.UseBlocker`, a `V.Droppable` — does so only while it is shown. A component inside that suspends with no `V.Suspense` around it there leaves the hidden children as they were until its read settles, with no fallback outside; shown before that, it suspends to the `V.Suspense` above. What an error in there throws goes to the error boundary above, hidden or not. [motion.md](motion.md#inside-a-vactivity) covers a `V.Motion` in one |
| `use(promise)` | `Hooks.Use(() => someVelvetTask, resourceKey)` | Reads an async resource declaratively; while pending it throws to the nearest `V.Suspense` boundary, just like React's `use()` with a Promise. A loader cancelled through a token the caller owns (a logout CTS, a superseded request) surfaces the `OperationCanceledException` to the nearest error boundary, as React does for an aborted promise. Velvet's own cancellation of the token it hands the loader — on supersede or unmount, as the `Use` API doc describes — records nothing instead. Without a `resourceKey` the loader delegate is the key, so a delegate built afresh each render — a lambda that captures that render's values, or a method group on an instance — is a new resource on every render: the resource restarts each time and a loader that has to wait never delivers, as React's `use()` starts over on a promise created during render once the render that suspended on it has unwound, and the Editor logs a warning naming `resourceKey`. The StrictMode re-run of a render keeps the resource that render read, as React's second invocation keeps the thenable the first one tracked. Like `use()`, it caches nothing beyond its own component: a cache shared across components is `Hooks.UseQuery` ([§1-2b](#1-2b-cached-queries--hooksusequery)). Like `use()`, it does not retry: a failed load stays failed for as long as its component stays mounted with that `resourceKey`. Reset the error boundary that caught it (`Hooks.UseErrorBoundaryReset`, two rows down) and the component mounts again and loads again. A new `resourceKey` starts the load again only for a component still rendering, one whose error no boundary caught: a boundary that caught it has unmounted the component and keeps its fallback until it is reset or remounts. To retry inside the same resource instead, wrap the load in `RetryPolicy.RunAsync` (`Hooks.Use(ct => policy.RunAsync(load, ct), resourceKey: id)`): the resource stays pending until the last attempt settles, and the policy's semantics are under [§1-2a](#1-2a-async-mutations--hooksusemutation) |
| Class Component + `getDerivedStateFromError` | The `V.ErrorBoundary(fallback, children)` helper, or `[Component(IsErrorBoundary = true)]` + `Hooks.UseFallback(fn)` | Explicit opt-in. Once a boundary catches, it keeps showing its fallback until it remounts, as React's does: a re-render — its parent's, or its own — renders the fallback again with the error it caught and does not bring its children back. Give the boundary a new `key`, or reset it (next rows), to render its children again. An error an element's `onCreated:` or `wrapElement:` throws as the element is created is a render error, and one its `refCallback:` throws comes from the element's parent, as React captures a ref's error: a boundary that renders the element itself catches either. An error a layout effect, a passive effect or a ref setup throws, or the cleanup of one an update commit replaces, is queued for its boundary while the commit goes on, so the effects after it still run, and the boundary shows its fallback and reports the catch in a follow-up commit, as React's does. An error a new element's panel-attach callback throws — a `V.Custom<T>` element's `AttachToPanelEvent` callback, say — where a batch of updates, a flush, a mount or a resumed time-sliced render applies the writes its renders recorded is queued the same way. Its search starts where React's commit starts the search for that element's placement: at the component that rendered the element the write adds where an earlier commit mounted that component, and otherwise at the nearest component above it an earlier commit mounted, or the root, short of the component that rendered a Portal the element sits in, where the search for anything new among the Portal's children starts. Where the element is off the panel again once those writes have applied, its error is not reported. A layout or insertion effect's cleanup that throws while a Suspense hides its content, or in a removal that runs while the render walks rather than where the pass's writes apply, is caught at once, inside that pass; such a cleanup in any other removal, a removed component's `UseEffect` cleanup, which runs with the passive effects after the commit, and a `refCallback:`'s cleanup as its element is removed, is queued like the effects above. So is what a `refCallback:`'s cleanup throws where a render drops the callback or a `V.Suspense` hides its element. What a removed component's `UseEffect` cleanup throws is queued from the nearest component outside the removal, as React's is, with a component stack that ends at the removal's outermost component. Where an update or a boundary's swap to its fallback removes an element, what removing it throws — the cleanup of its `refCallback:`, or a `DetachFromPanelEvent` callback of it or of an element inside it — is queued from the component whose output held the element, passing over the components removed with it, as React captures what a deletion throws from the nearest mounted ancestor of the deleted child: a boundary that rendered the element and stays takes it, whether it shows its children or its fallback, so what a swap throws as it takes the boundary's children down stays with that boundary, which reports it after the error it caught — unless the fallback's own content throws before the fallback has committed, where the boundary above takes both that error and what the swap threw. A boundary that has caught takes these errors from the elements of its fallback too — one an element throws as it attaches, or that a `refCallback:` throws as it is set up or as a render replaces or drops it — and mounts its fallback again for the newest, as React's does; a fallback element that throws on every attach starts a chain that stops at the nested-update limit below. An `AnimatePresence`'s and a `V.Motion`'s completion callbacks have their own routes ([motion.md](motion.md#exits-animatepresence)). A component whose first render throws mounts nothing and is disposed, as React discards it, so what its hooks took before the throw — a `Hooks.UseStore` subscription — is released. A boundary whose fallback's layout effect throws back into it catches that error too, as React's does, and a chain of such commits that never settles stops at React's nested-update limit of 50, with an `InvalidOperationException` reading "Maximum update depth exceeded"; the next update does not run the chain again. The functional pattern suits a fallback that reads the boundary's own state |
| react-error-boundary's `resetErrorBoundary(...args)`, `resetKeys` and `onReset` | `var reset = Hooks.UseErrorBoundaryReset(resetKeys, onReset)` in a `[Component(IsErrorBoundary = true)]` component, beside `Hooks.UseFallback` | `reset` is an `ErrorBoundaryReset`, reference-stable, which converts to an `Action` for `onClick`. `reset.Invoke(args)` while the boundary shows its fallback calls the last committed render's `onReset` with `ErrorBoundaryResetReason.ImperativeApi` and those `Args`, then queues the reset as a state update on the lane the call is made on, so two calls in one handler both call `onReset`, and a reset made in `startTransition` is taken by the transition's render while an urgent render before it keeps the fallback; while the boundary shows its children it does nothing. A render of the boundary, while it shows a fallback for an error caught before that render, that passes keys differing from those its last committed render passed — in length, or in an element compared with `Object.is` semantics — commits that fallback, then, where the boundary still holds the error, calls `onReset` with `ErrorBoundaryResetReason.Keys`, `Prev` and `Next` and queues the reset, as react-error-boundary does from `componentDidUpdate`; keys that change in the render a child throws in do not undo that catch, and a reset queued beside a key change in one handler is the only one that calls `onReset`. The children the fallback replaced mount again, so their state starts over and a `Hooks.Use` among them loads again |
| react-error-boundary's `useErrorBoundary()` | `var api = Hooks.UseErrorBoundary()` below a boundary | The boundary is the nearest `[Component(IsErrorBoundary = true)]` component or `V.ErrorBoundary` above the caller, passing over the boundaries Velvet renders for routing as react-error-boundary's context passes over React Router's; a component in a boundary's fallback content finds that boundary. `api.ShowBoundary(error)` — from an event handler or a continuation on the main thread — makes the caller throw `error` on its next render, which reaches the boundaries above the caller as any render error does: the first that shows a fallback for it catches it, and one that declines passes it up. `api.ResetBoundary()` invokes the boundary's reset with no arguments. With no such boundary above, it throws `InvalidOperationException` |
| react-error-boundary's `<ErrorBoundary fallbackRender={({ error, resetErrorBoundary }) => …} resetKeys onReset>` | `V.ErrorBoundary(fallbackRender: (error, reset) => ..., children, resetKeys, onReset)` | The reset, keys and `onReset` behave as on `Hooks.UseErrorBoundaryReset`. Each render of the parent hands either `V.ErrorBoundary` overload the fallback and children of that call |
| Class Component + `componentDidCatch` | The boundary's own `Hooks.UseEffect`, or the root's `OnCaughtError` (next row) | The `Hooks.UseFallback` callback only returns the fallback, as `getDerivedStateFromError` does; log from the effect or from `OnCaughtError` |
| `createRoot(container, { onCaughtError })` | `V.Mount(target, tree, new MountOptions { OnCaughtError = (ex, info) => ... })` | Called when a boundary in the tree catches an error, in the commit that shows its fallback: after the fallback's layout effects and before those of the boundary's ancestors, where React calls it. A boundary that an ancestor boundary replaces before that commit reports nothing, as in React. A boundary that a time-sliced transition mounted or re-rendered, catching before the transition completes, reports in the commit that completes it, after its own layout effects. `info` carries the `ComponentStack` and `ErrorBoundary`, the name of the boundary that caught it. Without a handler, the error is logged with `Debug.LogException`: the entry reads as the caught exception itself, and its stack trace goes on to name the boundary and the component stack. An exception the handler throws is logged |
| `createRoot(container, { onUncaughtError })`, and an error no boundary catches | `V.Mount(target, tree, new MountOptions { OnUncaughtError = (ex, info) => ... })` | An error no error boundary catches — thrown while rendering, by an effect or its cleanup, by a ref callback, by a `Hooks.UseImperativeHandle` factory, or by anything else Velvet hands to the nearest boundary — unmounts the whole tree, as React's root renders `null`: its effect cleanups run as on any unmount, and `target` is left without the tree's elements. The handler is then called with the error and an `ErrorInfo` whose `ErrorBoundary` is empty, before the unmounted components' `UseEffect` cleanups, which run after the commit, as React's do. An error a cleanup throws during that unmount is reported after it, and one thrown while `MountedTree.Dispose` runs is reported once every cleanup has run, as React reports one `root.unmount()` raises after the unmount commits. Without a handler, the error is logged with `Debug.LogException`, followed in the Editor and a development build by a warning naming the component that threw, as React's development build warns. An exception the handler throws is logged. An event handler's exception reaches no boundary and unmounts nothing, as in React. Dispose the handle and mount again to show the tree again |

Suspense boundaries in separate host elements or Portals keep independent pending state, including
Portals sharing one target. Updating a suspended primary keeps its fallback visible until its resource
resolves. A boundary that has shown its children and suspends again keeps them in the tree, hidden with an
inline `display: none` ahead of the fallback, as React hides them: the outermost elements of its children
are hidden, the children of a Portal among them included, and each gets back the inline `display` it had
when the boundary reveals them, or the one Velvet gave it while it was hidden, as it does for a `V.Anchored` or a `V.DragOverlay`. Their elements are kept rather than created again, and the components in
them keep their state. A query over the tree finds those hidden elements too. The commit that shows the
fallback takes down their layout effects, imperative handles and element refs, as React 18 does; the commit that
reveals them sets the effects, handles and refs up again. A focused element inside them blurs at the panel's next
layout pass, unless they are revealed before it, as a browser lets go of the focus of an element it no longer displays. Their passive effects stay connected throughout, as React's do. A render of them that suspends, the one that
brings the fallback up or a later one while it shows, is an attempt, as React's attempt at a primary that suspends again
is: the bodies run and nothing is committed. The hidden children stay as they were last shown; what the attempt changed,
removed or mounted among them, and an error a boundary among them caught in it, waits for the render that reveals them.
It queues no insertion, layout or passive effect and moves none of the deps
that `UseEffect`, `UseLayoutEffect`, `UseInsertionEffect` and `UseBlocker` compare against, which stay those of the
last render a commit showed. A component it rendered renders again for the reveal, and the commit that reveals the
children runs the insertion and passive effects whose deps differ from those, so one whose deps changed and then
changed back while the fallback showed does not run. A component first mounted while the fallback shows runs its
insertion and passive effects once, at the reveal.
As in React, the attempt stops at the first child that suspends. Where an update brought it on, the children are rendered
once more behind the commit that shows the fallback, past every one that suspends, so that the reads of the later ones
start too; an attempt a settled read or a transition brought on stops at the next child that suspends. Where a child
holds a transition's update as the fallback comes up, or asked for a deferred value, that render is the transition's
or the deferred value's instead, one for each, and shows the children if nothing in them suspends any longer. A
`V.Portal` among the hidden children is hidden with them, its components along with its elements: their layout effects are taken down and set up again at the reveal, as React does for a
tree it hides, and their refs wait for the reveal too. An update of a component among the hidden children, from its
state, a store or a context, is an attempt as well, in the update's own lane, and shows the children where nothing in
them suspends any longer. Each attempt also renders the transitions' updates an earlier one rendered before it suspended,
and leaves the ones made since to their own transition. A `V.Anchored` element among the hidden children stays hidden while it tracks its target. A boundary that has not
shown its children yet discards what each attempt built, as React does: its components mount again in the next one,
with the state they start from, and run no effect and create no imperative handle until the one that shows them. What
their `Hooks.Use` calls had started is kept for that next attempt rather than started again, and released with the
boundary.

Where an update's render suspends with no Suspense expansion inside it to catch the signal — the render
of the component that updated, or of one below it that the render reaches, in any slice of a time-sliced
render — nothing of the render commits. The nearest boundary above the updated component renders again, and the
updated component renders again inside it. With no boundary above it, the Editor logs a warning and, as in React,
every component it rendered keeps the output, props, state and effects it last committed, the ones it mounted
are gone, and the updates that asked for it wait, a transition's with `isPending` still true. That covers the other
components that rendered with it, and every slice of a time-sliced render. The render goes on past the
component that suspended, as React's does, so the reads of the components behind it start too. The updates render
again when one of the reads the render suspended on settles, or with the next update made outside a render; a
transition's wait apart from the others', so an urgent update meanwhile renders without them. A resource read by a
component the render mounted is kept for the render that mounts it again, and is cancelled once a render commits
without that component or its parent unmounts.
A range a scroll brings into a `V.VirtualList` waits the same way: the rows shown before the scroll stay until the
read settles.

The boundary is the nearest one above the component whose read
suspended, so a component that renders its own `V.Suspense` reveals through the boundary above it, and a component in a boundary's fallback
suspends and reveals through the boundary above that one, as React renders a fallback under the Suspense above
it. A resource that faults below an error boundary inside a Suspense has the Suspense render again, so the error
boundary catches the error inside that render and the Suspense reveals the error boundary's fallback, as React's
retry does.

A `Hooks.UseTransition` update whose render suspends a `V.Suspense` that shows its children does not swap them for
the fallback. The render is given up once it has gone on through the children behind the one that suspended, whose
reads start with its own, so the children stay as they were and `isPending` stays true; the update renders again as
each of those resources settles, and shows the children when none is left. An error that no boundary the updated
component renders catches ends such a render, and is handled once the reads ahead of it have settled. An error the
resource faults with reaches the error boundary above. The warning above is not logged for this case, and a boundary above the updated component that shows its children is not asked to render either. A boundary that shows no children yet, and an update that is
not a transition's, show the fallback. This holds when the Suspense is rendered by the component the transition
updates or by one it renders; an update made by a component below the Suspense still shows the fallback.

---

## 3. Lifecycle Mapping

Like React's functional components, Velvet adopts a hook-based lifecycle model (there are no class-component lifecycle methods).

| React | Velvet | Notes |
|-------|--------|------|
| `componentDidMount` | `Hooks.UseEffect(fn, Array.Empty<object>())` | Empty deps means it runs once on mount |
| `componentWillUnmount` | The return value of `Hooks.UseEffect` (a cleanup delegate) | Return the cleanup from the same hook. Equivalent to React |
| A callback ref, `ref={el => …}` | `refCallback:` on an element factory | Attaches in the layout commit after the reconcile pass rather than where the pass creates or patches the element, so every cleanup a pass owes runs before any setup it owes — including when the pass is spread over several frames. A read taken *during* the pass — another component's render body, an `onCreated:`, a `wrapElement:` — therefore sees what the previous pass left, as React's `ref.current` does during render. A second `refCallback:` setup is not such a read: the commit runs the setups in the order of its walk, children before the element holding them and siblings left to right, so each sees what the ones before it just wrote. A layout effect runs between them where its component sits in that walk, as the `useLayoutEffect` row of section 1-1 states; effects run after the commit and find every ref attached. A frame-budgeted flush defers the commit to the slice that completes the pass, which is also the slice the setups run in. The returned `Action` is the cleanup, run when the element leaves the tree, when the tree is disposed, when a `V.Suspense` hides it (the setup runs again when the boundary reveals it, as React 18 detaches and attaches the refs of a tree it hides), or when the callback's identity changes — that last one in the commit that attaches the new callback, where the `useLayoutEffect` row of section 1-1 places it (at the end of the pass where no layout commit follows it, ahead of every setup), so a pass's own patches still see what the old setup published; the same delegate instance across renders leaves the installed ref untouched, which is what `Ref<T>.SetElement` is for |
| `componentDidCatch(error, info)` | The boundary's own `Hooks.UseEffect`, or the root's `OnCaughtError` | See [§2-5](#2-5-suspense--error-boundary) |
| `getDerivedStateFromError(error)` | `V.ErrorBoundary(fallback, children)` or `[Component(IsErrorBoundary = true)]` + `Hooks.UseFallback` | For a root boundary directly under mount, the helper is more concise |

---

## 4. Styling Mapping

Velvet inherits the styling philosophy of **React + Tailwind CSS**.  
It excludes hand-written UXML/USS from its design and expresses all styles with utility-first classes.

### 4-1. Applying Classes

| React + Tailwind | Velvet | Notes |
|-----------------|--------|------|
| `className="p-4 bg-blue-500"` | `className: "p-4 bg-primary"` | Same utility-first approach. Design values are managed via USS token variables |
| `clsx(...)` / `classnames(...)` | `StyleClassNames.Class(...)` | Conditional class composition |
| `class-variance-authority` (cva) | `StyleRecipe` | variants + compoundVariants |
| cva's slot support | `StyleSlotRecipe` | Variant management for multiple slots |
| `theme.extend` in `tailwind.config.ts` | Theme tokens in a stylesheet of your own | [styling-colors.md](styling-colors.md#theme-tokens) |
| Tailwind JIT's `w-[120px]` | Same syntax + `StyleArbitraryValueResolver` | Arbitrary values can be used as-is |
| Fractions (`w-1/2`, `left-1/2`, `-translate-x-1/2`) | Same syntax | Resolved as an inline percent. Sizing (`w-`, `h-`, `size-`, `min-w-`, `min-h-`, `max-w-`, `max-h-`, `basis-`), position (`top-`, `right-`, `bottom-`, `left-`, `inset-`, `inset-x-`, `inset-y-`) and translate (`translate-`, `translate-x-`, `translate-y-`) take any `a/b` of whole numbers with a non-zero denominator, as Tailwind does (`left-3/2` is 150%). Position and translate also take the negated form (`-left-1/2`); position also takes `full` / `-full` (`left-full` is 100%, `-left-full` is -100%) and `auto` (`top-auto`, written inline, so it overrides a `top-4` the stylesheet supplies and leaves the element where one with no offset sits; it is not a `V.Motion` length channel). `auto` resets the offset to the engine's unset value, UI Toolkit's initial value for these properties. In a `flex` or `flex-col` container, an `absolute` element with no offset on an axis sits at the static position css-flexbox gives a child of a flex container: across the container's content edges, and along its main axis as its sole flex item (so `justify-*` and `items-*` place it, and a preceding in-flow sibling does not move it). No `block` utility exists, so CSS's block-flow static position, after the preceding siblings, does not arise. A `grid` container is a wrapping flex row ([styling-flexbox-and-gap.md](styling-flexbox-and-gap.md)), and where an `absolute` child of one sits is not claimed. `AbsoluteStaticPositionPanelTests` pins the flex cases. The logical `inset-s-`, `inset-e-`, `inset-bs-` and `inset-be-` take the fractions, `full` and `auto` an inset takes ([§4-1a](#4-1a-logical-direction-utilities)). Not supported: `1/0` |
| `hover:` / `focus:` / `active:` / `checked:` state variants | Same prefixes | Driven by the element's own pointer / focus state (the payload is an ordinary utility) |
| `dark:` theme variant | Same prefix | Driven by `VelvetTheme.IsDark` |
| `sm:` / `md:` / `lg:` / `xl:` / `2xl:` responsive variants | Same prefixes | Min-width breakpoints; evaluated against the viewport, never a container |
| `group-*` / `peer-*` relational variants | Same prefixes (incl. named `group/<name>`) | React itself has no equivalent; this is Tailwind parity |
| Stacked variants (`dark:hover:`) | Same syntax, order-independent | Applies only when every gate holds |
| CSS container queries (`@container` / `container-type: inline-size`) | `@container` (apply via `VelvetResponsive.ContainerClass`), with `@sm:`…`@7xl:`, `@min-*:`, `@max-*:` and named `@container/name` · `@md/name:` | Tailwind v4's container variants, answering the width of the nearest marked ancestor. See [styling-variants.md](styling-variants.md#container-queries--container) |

### 4-1a. Logical-direction utilities

Tailwind's logical utilities resolve against the element's inline and block axes. UI Toolkit lays out one
writing mode, left to right and top to bottom, and has no `direction` or `writing-mode`, so Velvet reads
inline-start as left, inline-end as right, block-start as top and block-end as bottom: each utility is the
physical one it equals there, and nothing flips under a right-to-left language.

| Tailwind | Resolves as |
|----------|-------------|
| `ms-*` `me-*` `mbs-*` `mbe-*` | `ml-*` `mr-*` `mt-*` `mb-*` |
| `ps-*` `pe-*` `pbs-*` `pbe-*` | `pl-*` `pr-*` `pt-*` `pb-*` |
| `start-*` or `inset-s-*`, `end-*` or `inset-e-*`, `inset-bs-*`, `inset-be-*` | `left-*` `right-*` `top-*` `bottom-*` |
| `border-s` `border-e` `border-bs` `border-be`, each with `-0` `-2` `-4` `-8` | `border-l` `border-r` `border-t` `border-b` |
| `rounded-s-*` `rounded-e-*` | `rounded-l-*` `rounded-r-*` |
| `rounded-ss-*` `rounded-se-*` `rounded-es-*` `rounded-ee-*` | `rounded-tl-*` `rounded-tr-*` `rounded-bl-*` `rounded-br-*` |

Each takes the values its physical utility takes in Velvet: the spacing scale (`ms-4`, `ms-px`), a bracket value
(`ps-[12px]`), `auto` on a margin or an inset, `full` and the fractions on an inset (`start-1/2`), the radius scale
including the bare `rounded-e`, and a minus sign on a margin or an inset (`-ms-4`, `-start-1/2`). A step the physical
utility lacks, such as `ms-4.1` or `border-s-3`, is left unresolved as it is there. Variants and the `!` modifier apply
as they do to the physical utility. A logical utility resolves as inline style, so a custom
stylesheet that redefines `--space-4` moves `ml-4` and leaves `ms-4` where it was. `--spacing` moves both `ml-4` and `ms-4`
([styling-arbitrary-lengths.md](styling-arbitrary-lengths.md#a-projects-spacing-scale)).

- **Ranking.** Two rules of one variant rank order by the property Tailwind sorts them by: a shorthand
  (`m-4`, `px-4`, `inset-0`, `rounded-lg`, `border-2`) first, then the logical property, then the edge, so
  `hover:m-4 hover:ms-2` leaves `ms-2` on the start edge and `hover:ml-8 hover:ms-4` leaves `ml-8` there. At one priority in one
  `className`, `ml-8 ms-4` gives the edge to `ml-8`, as Tailwind does:
  [styling-arbitrary-lengths.md](styling-arbitrary-lengths.md#a-shorthand-and-its-longhand) owns that order.
- **Not resolved.** `scroll-ms-*` and the other `scroll-m*` / `scroll-p*` utilities, because UI Toolkit has no
  scroll-margin or scroll-padding and the physical `scroll-ml-*` is not resolved either. `border-s-` followed by
  a color is a per-side border color, in [§4-1b](#4-1b-per-side-border-colors).

### 4-1b. Per-side border colors

| Tailwind | Colors |
|----------|--------|
| `border-t-*` `border-r-*` `border-b-*` `border-l-*` | the top, right, bottom and left side |
| `border-x-*` `border-y-*` | the left and right sides; the top and bottom sides |
| `border-s-*` `border-e-*` `border-bs-*` `border-be-*` | the left, right, top and bottom side, read as [§4-1a](#4-1a-logical-direction-utilities) reads them |

Each takes a palette name (`border-b-red-500`, `border-x-white`, `border-y-transparent`), a bracketed color
(`border-t-[#1e293b]`, `border-s-[rgb(255,0,0)]`), and either of them with an opacity modifier
(`border-b-red-500/40`, `border-e-[#ffffff]/[0.4]`). A bracketed value that is not a color stays the side's
width, so `border-t-[3px]` is unchanged. Variants and the `!` modifier apply.

- **Ranking.** A side's color wins on that side over a `border-{color}` class of the same variant rank,
  whichever is written first, as Tailwind's property order has it: `border-2 border-slate-300 border-b-red-500` and
  `border-b-red-500 border-slate-300` both leave the bottom red and the other sides slate. Two rules of one
  variant rank order by the property Tailwind sorts each by — `border-color`, then the axis, then the logical
  side, then the physical side — so `hover:border-l-[#00f] hover:border-s-red-500` leaves the left side `#00f`.
  A higher rank outranks a lower one as [styling-variants.md](styling-variants.md) describes:
  `border-b-red-500 hover:border-blue-500` is blue all round while hovered, and `!border-b-red-500` keeps the
  bottom red under it.
  Two of these at the base rank order the same way, whichever is written first: `border-b-red-500 border-[#00f]`
  leaves the bottom red, and `border-s-red-500 border-l-[#00f]` the left `#00f`.
- **Colors.** [styling-colors.md](styling-colors.md) owns which colors a side takes.

### 4-2. Styling Conventions (Important)

A core principle of Velvet styling is to **not create new `.uss` files** for a component. A stylesheet that
declares [theme tokens](styling-colors.md#theme-tokens) is the exception.  
When the bundled utilities do not cover a style, consider the following options in order of priority:

1. **Arbitrary value** — check whether you can express it with an arbitrary value such as `w-[120px]`
2. **A PR adding a utility to the Velvet package** — if it is general-purpose, propose adding a token/utility
3. **inline style (last resort)** — pass `styles: new StyleOverrides { ... }` for a value a class cannot express (a runtime texture or colour); write what `StyleOverrides` has no member for with `refCallback:` and `element.style.xxx = ...`

| React | Velvet | Notes |
|-------|--------|------|
| Don't create `.css` files beyond `globals.css` | **No new `.uss`** beyond one for theme tokens | Project convention |
| CSS Modules / styled-components | **Not adopted** | Intentionally excluded as it conflicts with the Tailwind philosophy |
| `style={{ backgroundColor: c }}` (inline) | `styles: new StyleOverrides { BackgroundColor = c }` | Covers background image, repeat and nine-slice, background colour and text colour; see [styling-backgrounds.md](styling-backgrounds.md#styleoverrides). Use as a last resort |
| `style={{ padding: 16 }}` (inline) | Class `p-4` or `p-[16px]`; for a property `StyleOverrides` has no member for, `refCallback:` + `element.style.xxx` | The imperative escape hatch. Use as a last resort |

---

## 4b. Tooling Mapping

Velvet reproduces the React-ecosystem editor tooling as Unity editor windows that drive off the
live framework — see [preview-tooling.md](preview-tooling.md) for the full guide.

| React ecosystem | Velvet | Notes |
|-----------------|--------|------|
| Storybook (a "story") | Velvet Preview window — a `[VelvetPreview]` static method returning `VNode` | **Window ▸ Velvet ▸ Preview.** Live-renders without Play Mode |
| Storybook global decorators / `preview.js` | `[VelvetPreviewSetup]` | Runs for each full story mount and is retained during args updates; returns `IDisposable` / `Action` / `void` |
| Storybook Controls / Args | The Controls addon + a story's single "args" object | Reflects the args type into live editor knobs and re-renders on edit |
| Storybook Viewport | The Viewport addon | Simulates responsive widths ([preview-tooling.md](preview-tooling.md#viewport)) |
| React DevTools | Velvet DevTools | **Window ▸ Velvet ▸ DevTools Inspector.** VNode-tree inspector + state-history time travel |
| Visual-regression snapshots (e.g. Chromatic / Storybook test-runner) | Registry-driven screenshot capture | Reuses the same `[VelvetPreview]` registry to render each story off-screen to a PNG |

---

## 5. Common Rewrite Examples

### 5-1. Counter (local state)

```csharp
// Velvet — equivalent to React's useState
[Component]
private static VNode CounterRender()
{
    var (count, setCount) = Hooks.UseState(0);
    return V.Div(
        className: "flex-col gap-2",
        children: new[]
        {
            V.Label(text: $"Count: {count}"),
            V.Button(
                text: "+1",
                onClick: () => setCount.Invoke(count + 1)),
        });
}

// Parent side
V.Component(CounterRender, key: "counter")
```

```tsx
// React equivalent
function Counter() {
  const [count, setCount] = useState(0);
  return (
    <div className="flex-col gap-2">
      <p>Count: {count}</p>
      <button onClick={() => setCount(c => c + 1)}>+1</button>
    </div>
  );
}
```

### 5-2. Shared state — Store + UseStore (Zustand style)

Move state shared across pages / components into a Store. Components subscribe to a selector via `UseStore`.

```csharp
// Store definition (Application layer)
public sealed record SettingsState(float Volume, bool MuteOnBackground);

public sealed class SettingsStore : Store<SettingsState>
{
    [Inject]
    public SettingsStore() : base(new SettingsState(1.0f, false)) { }

    public void SetVolume(float v)
        => SetState(s => s with { Volume = v });

    // Store<T> declares this abstract: what Reset() puts the state back to.
    protected override void ResetCore()
        => SetState(_ => new SettingsState(1.0f, false));
}

// Component (Presentation layer)
public static readonly ComponentContext<SettingsStore> SettingsStoreContext = ComponentContext<SettingsStore>.Create();

[Component]
private static VNode VolumeSliderRender()
{
    var store = Hooks.UseContext(SettingsStoreContext);
    // Re-render only when Volume changes
    var volume = Hooks.UseStore(store, s => s.Volume);
    return V.Slider(value: volume, onValueChanged: store.SetVolume);
}

// Provider site (once at the page root, etc.)
V.Provider(SettingsStoreContext, _settingsStore,
    children: new[] { V.Component(VolumeSliderRender, key: "slider") })
```

```tsx
// Zustand equivalent
const useSettings = create<SettingsState>(set => ({
  volume: 1.0, muteOnBackground: false,
  setVolume: (v) => set({ volume: v })
}));

function VolumeSlider() {
  const volume = useSettings(s => s.volume);
  const setVolume = useSettings(s => s.setVolume);
  return <input type="range" value={volume} onChange={e => setVolume(+e.target.value)} />;
}
```

### 5-3. List rendering with key

```csharp
// Velvet
V.List(items, item => item.Id, item =>
    V.Label(text: item.Name, key: item.Id))
```

```tsx
// React equivalent
items.map(item => <span key={item.id}>{item.name}</span>)
```

### 5-4. Context Provider + Consumer

```csharp
// Provider side
V.Provider(ThemeContext, currentTheme,
    children: new[] { V.Component(ChildRender, key: "child") })

// Consumer side (inside a static method annotated with [Component])
var theme = Hooks.UseContext(ThemeContext); // propagates Provider value changes live (React parity)
```

```tsx
// React equivalent
<ThemeContext.Provider value={theme}>
  <ChildComponent />
</ThemeContext.Provider>

// Consumer
const theme = useContext(ThemeContext); // live subscribe
```

### 5-5. Suspense + loading state

```csharp
// Velvet
V.Suspense(
    children: new[] { V.Component(DataViewRender, key: "data") },
    fallback: V.Label(text: "Loading..."))
```

```tsx
// React equivalent
<Suspense fallback={<p>Loading...</p>}>
  <DataView />
</Suspense>
```

### 5-6. Error Boundary

```csharp
// Velvet — V.ErrorBoundary helper
V.ErrorBoundary(
    fallback: ex => V.Label(text: $"An error occurred: {ex.Message}"),
    children: new[] { V.Component(SafeViewRender, key: "safe") },
    key: "boundary")

[Component]
private static VNode SafeViewRender()
{
    // ... business logic ...
    return V.Label(text: "ok");
}

// For a fallback that reads the boundary's own state, or to log side effects (equivalent to componentDidCatch), use the functional boundary pattern
[Component(IsErrorBoundary = true)]
private static VNode SafeViewBoundaryRender()
{
    Hooks.UseFallback(ex => V.Label(text: $"Error: {ex.Message}"));
    // Log descendant exceptions in the boundary's own effect (e.g. observe the ex received in UseFallback via a Store)
    return V.Component(SafeViewRender, key: "child");
}
```

```tsx
// React equivalent (Class Component)
class SafeView extends React.Component {
  static getDerivedStateFromError(error) { return { hasError: true }; }
  componentDidCatch(error, info) { console.error(error); }
  render() {
    if (this.state.hasError) return <p>An error occurred</p>;
    return this.props.children;
  }
}
```

### 5-7. UseEffect + cleanup

```csharp
// Velvet — call as a positional hook inside a static method annotated with [Component]
[Component]
private static VNode SubscribingRender()
{
    var (value, setValue) = Hooks.UseState(0);

    Hooks.UseEffect(() =>
    {
        var sub = someObservable.Subscribe(v => setValue.Invoke(v));
        return () => sub.Dispose();
    }, Array.Empty<object>()); // empty deps = once on mount

    return V.Label(text: value.ToString());
}
```

```tsx
// React equivalent
function Component() {
  const [value, setValue] = useState(0);
  useEffect(() => {
    const sub = someObservable.subscribe(v => setValue(v));
    return () => sub.unsubscribe();
  }, []);
  return <p>{value}</p>;
}
```

### 5-8. UseCallback

```csharp
// Velvet — call inside a static method annotated with [Component]
[Component]
private static VNode ClickableRender()
{
    var (clicked, setClicked) = Hooks.UseState(false);
    var handleClick = Hooks.UseCallback(() => setClicked.Invoke(true), clicked);
    return V.Button(onClick: handleClick);
}
```

```tsx
// React equivalent
const handleClick = useCallback(() => setState(s => ({ ...s, clicked: true })), [someValue]);
```

### 5-9. className + StyleRecipe variants

```csharp
// Velvet — define variants with StyleRecipe
private static readonly StyleRecipe ButtonRecipe = new StyleRecipe(
    @base: "btn rounded-full font-bold",
    variants: new Dictionary<string, Dictionary<string, string>>
    {
        ["intent"] = new() { ["primary"] = "bg-primary text-white", ["ghost"] = "bg-transparent" },
        ["size"]   = new() { ["sm"] = "h-8 text-sm", ["lg"] = "h-12 text-lg" },
    });

// Inside Render
V.Button(
    className: ButtonRecipe.Apply(("intent", "primary"), ("size", "lg")),
    text: "Save")
```

```tsx
// React + cva equivalent
const button = cva("btn rounded-full font-bold", {
  variants: {
    intent: { primary: "bg-primary text-white", ghost: "bg-transparent" },
    size:   { sm: "h-8 text-sm",               lg:  "h-12 text-lg"    },
  },
});

<button className={button({ intent: "primary", size: "lg" })}>Save</button>
```

---

## 6. Known Differences

| Kind of difference | Summary |
|-----------|------|
| Styling convention (no new USS) | Utility-first; see [§4-2](#4-2-styling-conventions-important) |
| Component declaration style | Functional only (a static method annotated with `[Component]`). Equivalent to React's functional components; class components are not adopted |

### APIs Out of Scope for This Migration Guide (documented separately)

The following domains are out of scope for this migration guide and are covered in separate documents:

- Layout features such as virtual scroll (`V.VirtualList`, equivalent to react-window — see [virtual-list.md](virtual-list.md)) and Portal (see [portals.md](portals.md))
- Animation features (equivalent to Framer Motion — see [motion.md](motion.md))
- Routing features (equivalent to React Router — see [routing.md](routing.md), and [routing-blockers.md](routing-blockers.md) for navigation blocking)

Since concrete API names stay in sync more easily with the implementation, refer to the XmlDoc / IntelliSense inside the Velvet package.

---

## Appendix: Policy on Aligning with React Behavior

[Design philosophy](design-philosophy.md) states the policy.

The differences this guide keeps from React are documented inline above. Where the tables list a Velvet-only addition — the `keySelector` `V.List` takes, the factory `V.When` takes — it sits beside the plain C# counterpart rather than replacing it.
