# Lua Script Hooks

`SuppaBattle.Scripting` provides `LuaScriptRuntime`, a deterministic, sandboxed
`ICustomEffectRuntime` that runs the pack scripts declared in `scripts` (see
[Versioning](VERSIONING.md#pack-scripts)) when `invokeScript` atoms or
`ruleset.scriptHooks` resolve. Declarative atoms, guards and formulas remain
the preferred authoring path; use scripts only for long-tail mechanics.

## When to Script

Scripts are the last resort, not an alternative authoring style. Before writing
one, express the mechanic with atoms, guards, formulas, selectors, properties
and interception phases. Write a script only when that is impossible, for
example a decoy with its own HP pool, reflecting or redirecting an action, or
copying a combatant's full form.

Declarative content is preferred because:

- the validator checks it when the pack loads, while a script fails only when
  it runs;
- AI lookahead runs scripts in every simulated line, so each hook costs
  decision time, which matters on low-end devices;
- it composes and patches across packs, while a script is opaque to
  composition and validation;
- its determinism does not depend on the interpreter version, budgets or the
  runtime identity recorded in replays.

Promotion rule: when the same pattern appears in several scripts, or a JSON
pack needs a mechanic that only scripts can reach (today: action redirection
and form copy), add a declarative atom or seam to the engine and retire the
scripts that duplicated it.

## Runtime

- Interpreter: [LuaCSharp](https://github.com/nuskey8/Lua-CSharp) 0.5.8
  (MIT), a pure C# Lua 5.2 interpreter with no `Reflection.Emit` and no native
  binaries. The adapter writes every binding by hand (it does not use the
  `[LuaObject]` source generator) and is marked `IsAotCompatible`. A NativeAOT
  publish of a host that uses it produces no trim or AOT warnings.
- Construction: `new LuaScriptRuntime(pack.Scripts, options)` or
  `LuaScriptRuntime.FromPack(composedPack, options)`. Scripts compile once.
  Construction fails on a blank or duplicate id (case-insensitive), on a script
  with no resolved source (`ArgumentException`), and on a syntax error
  (`LuaScriptException` with `Kind = Compile`).
- One runtime may be shared by live battles, cloned AI lookahead states and
  replays. Calls are serialized. Each invocation re-runs the compiled chunk in a
  fresh environment, so globals, upvalues and library edits never survive from
  one hook to the next.
- Every engine that plays a script-bound ruleset needs a runtime, including
  previews, AI lookahead and replays. `BattleEngine` throws when
  `RulesetDefinition.RequiresCustomEffectRuntime` is set and none is passed;
  pass `NoOpCustomEffectRuntime.Instance` only where skipping scripts is
  deliberate.

## Script Shape

A script chunk returns a table of hook functions. The engine calls
`hooks[hook](ctx)` and ignores what the hook returns.

```lua
local hooks = {}

function hooks.absorb(ctx)
  if ctx.damage.amount >= 20 then
    ctx.damage.scale(0.5, "shell.halved")
  end
end

return hooks
```

Script ids match case-insensitively. A hook name matches exactly first, then
by a unique case-insensitive match. Several case-insensitive matches count as
`UnknownHook`.

## Sandbox

Available globals: `assert`, `error`, `getmetatable`, `ipairs`, `next`,
`pairs`, `pcall`, `rawequal`, `rawget`, `rawlen`, `rawset`, `select`,
`setmetatable`, `tonumber`, `tostring`, `type`, `xpcall`, `_G` and `_VERSION`.

| Library | Available |
| --- | --- |
| `string` | `byte`, `char`, `find` (plain mode only: `string.find(s, text, init, true)`), `format`, `len`, `lower`, `rep`, `reverse`, `sub`, `upper` (`lower`/`upper` change ASCII letters only, like Lua's C locale) |
| `table` | `concat`, `insert`, `pack`, `remove`, `sort`, `unpack` |
| `math` | `abs`, `ceil`, `deg`, `floor`, `fmod`, `frexp`, `ldexp` (exact; integral exponent required), `max`, `min`, `modf`, `rad`, `sqrt`, `huge`, `pi`, `random` |
| `bit32` | all functions |

Not available: `io`, `os`, `debug`, `package`, `require`, `dofile`, `loadfile`,
`load`, `print`, `collectgarbage`, `coroutine`, `string.dump`, Lua patterns
(`string.match`, `string.gmatch`, `string.gsub`, and `string.find` without the
plain flag), `math.randomseed`, and the transcendental `math` functions, whose
results depend on the platform's libm. Patterns are excluded because LuaCSharp's
backtracking matcher cannot be interrupted, so one call could stall far past the
budget. Calling any of these raises a Lua error.

Determinism rules:

- `math.random(m)` and `math.random(m, n)` draw exactly once through
  `IBattleOperations.RollRandom`, so the draw comes from the engine's
  `IRandomSource`. `math.random()` without bounds raises an error.
- `tostring` and `string.format("%s")` show tables, functions and other
  reference values as their type name (for example `table`), never as a
  process-specific address. A `__tostring` metamethod is still honored.
- `getmetatable("")` returns `false`, so scripts cannot reach the shared string
  library.
- Table iteration order is deterministic for a given sequence of table
  operations (array part first, then hash entries in slot order). It does not
  depend on hash codes. Snapshot maps are filled in canonical key order.
- Each outermost invocation runs under the invariant culture, so number
  formatting does not depend on the device locale.
- The `^` operator delegates to `Math.Pow`. Use multiplication for values that
  must match across platforms.

## Limits and Errors

`LuaScriptRuntimeOptions`:

| Option | Default | Meaning |
| --- | --- | --- |
| `InstructionBudget` | `100000` | Instructions per outermost hook invocation. The budget covers re-running the chunk, every hook that the invocation triggers re-entrantly through `ctx.ops`, and host string or table work, charged before the work runs. The rate is one instruction per 16 characters or array slots scanned or produced. A plain `find` charges subject length × needle length, `table.concat` its exact output length, `table.unpack` the number of values it returns, and `table.sort` n × ⌈log₂ n⌉ comparisons (multiplied by element string lengths when there is no comparator). VM instructions are charged in deterministic blocks of `LuaScriptRuntime.InstructionCheckInterval` (64), and a trailing partial block is not charged. The counter resets at each outermost invocation, so accounting does not depend on earlier battles or lookahead runs. |
| `MaxCallDepth` | `128` | Lua call depth, host callbacks and metamethods included. Bounds recursion deterministically, before the platform stack limit. |
| `MaxStringLength` | `65536` | Maximum length of any string returned by a `string` library function (including results that only pass an existing string through, such as `string.sub(s, 1)`) or by `table.concat`, which is checked before its result is built. The `..` operator is limited only by `MemoryBudget`. |
| `MemoryBudget` | `4194304` | String characters (UTF-16 code units) that one outermost invocation, together with every nested hook it triggers, may create. A `..` is charged the total length of its string and number operands (numbers in their invariant form) before it runs, or, when a `__concat` metamethod takes part, the length of every intermediate join before that join is built. `string.rep`, `upper`, `lower` and `table.concat` are charged their result length before building it. The other `string` functions are charged right after, once their result has passed the `MaxStringLength` check, so an oversized `string.format` result is built and rejected by that check without being charged. The count is cumulative (discarded strings are not refunded), depends only on string lengths, and resets at each outermost invocation, so a script aborts at the same point on every device. `tostring` results and strings handed over by `ctx` are not counted. |

These options change replay behavior. `LuaScriptRuntime.Identity`
(`suppabattle-lua/<adapter version>;luacsharp/<interpreter version>;instructionBudget=…;maxCallDepth=…;maxStringLength=…;memoryBudget=…`)
records them: pass the runtime to `BattleReplayManifest.Capture`, and
`BattleReplayRunner` reports `CustomEffectRuntime` drift when a replay uses a
different adapter, interpreter or options (see `docs/VERSIONING.md`).

Failures surface to the caller of the engine as `LuaScriptException`, which
carries `Kind`, `ScriptId` and `HookName`:

| Kind | Raised when |
| --- | --- |
| `Compile` | The source has a syntax error (at construction). |
| `Runtime` | A Lua error is raised, a removed function is called, an argument is invalid, or the engine rejects an operation. |
| `InstructionBudgetExceeded` | The script call chain ran past `InstructionBudget`. The error names the hook that was running when the budget ran out. |
| `UnknownScript` | The invoked script id is not loaded. |
| `UnknownHook` | The hook is missing or ambiguous. |
| `InvalidModule` | The chunk does not return a table. |
| `MemoryBudgetExceeded` | The script call chain created more string characters than `MemoryBudget`. The error names the hook that was running when the budget ran out. |

- Budget aborts (instructions and memory) use cancellation, which `pcall` and
  `xpcall` re-throw. A runaway loop therefore cannot swallow its own abort, not
  even from inside a `__concat` metamethod.
- If a hook triggered through `ctx.ops` (a nested hook) fails for any reason,
  the whole script call chain aborts. Outer `pcall` frames cannot swallow that
  failure either.
- Engine argument errors raised directly by an operation (for example an
  unknown combatant id) are ordinary Lua errors, and `pcall` can catch them.
  Operations are not transactional: if an operation fails part-way, `pcall`
  sees the state as it was left.
- Any other exception raised by the engine or the random source inside an
  operation (for example an engine defect or `OutOfMemoryException`) aborts
  the whole chain. It reaches the caller unchanged, not as `LuaScriptException`.
- `BattleEngine.ExecuteRound` works on a clone, so an aborted round leaves the
  caller's `BattleState` untouched. The runtime stays usable after an abort.

Known limits:

- `MemoryBudget` meters string data, the only allocation a single instruction
  can make arbitrarily large. The `..` operator is metered by rewriting each
  compiled `CONCAT` instruction so that a host meter runs first: it charges the
  operands' total length and lets the native instruction run, or, when an
  operand is a table with a `__concat` metamethod, performs the Lua 5.2
  concatenation itself and charges every intermediate join before building it.
  Results, metamethod order and error messages are unchanged. Each `..` costs
  three extra VM instructions against `InstructionBudget` (four when a
  `__concat` metamethod takes part), and the meter adds one host call level
  while it runs. When a `__concat` metamethod runs, the meter's level stays on
  the stack underneath it, so recursion through `__concat` reaches
  `MaxCallDepth` about twice as fast as before. A `..` whose operands occupy
  register 255 cannot be metered and fails with `Compile`.
- Tables and stack values are not charged in characters. A VM instruction adds
  a bounded number of slots, and library functions that return many values
  (`table.unpack`, `string.byte`, `table.pack`) are charged per value against
  `InstructionBudget`, so their memory stays bounded by that budget.
- An `OutOfMemoryException` is not a metered abort. If the device runs out of
  memory inside the interpreter (not in an operation), `pcall` and `xpcall`
  can still catch it, and the outcome then depends on the device. Only the
  budgets make aborts deterministic, so keep them low enough for the weakest
  target device.
- Numbers cross the boundary as `double`. A `decimal` property read into Lua and
  written back is rounded to about 15 significant digits. The rounding is
  deterministic.

## `ctx` Reference

`ctx` and every view below are read-only proxies. Writing to one raises
`attempt to modify read-only view`. Functions accept both `view.fn(...)` and
`view:fn(...)`. Ids are matched case-insensitively by the engine. Enum
arguments accept names such as `"traitActivated"` or `"trait-activated"`.

Live fields: `phase` (for example `"beforeDirectDamage"`), `stage`
(`"standard"` or `"scopeModifier"`), `scriptId`, `hook`, `userId`, `targetId`,
`incomingCombatantId`, `techniqueId`, `sourceOwnerId`, `sourceSideId`,
`sourceTokenId`, `sourceTraitId`, `sourceSlotId`, `isSwitchAction`,
`isContinuationRelease`, `actionHit`, `damageDealt`, `hitNumber`,
`eventTokenId`, `damageOrigin` (`{ attackerId, categoryId, sourceTags }` or
`nil`) and `roundNumber`.

State readers return fresh snapshot tables. Editing a snapshot does not change
battle state. Combatant and side ids passed to `ctx.combatant`, `ctx.side` and
`ctx.getProperty` are matched like every other optional lookup in the engine:
trimmed and case-insensitive. `ctx.combatant` and `ctx.side` return `nil` for
blank or unknown ids; `ctx.getProperty` returns `nil` for unknown ids and raises a
Lua error for a blank id in its target.

| Function | Returns |
| --- | --- |
| `ctx.combatant(id)` | `{ id, archetypeId, displayName, sideId, health, maxHealth, isDefeated, isActive, affinities, techniques, stats, effectiveStats, statStages, traits, resources, techniqueLocks, tokens, properties, pendingTechniqueId, lastTechniqueId }`, or `nil` |
| `ctx.combatants()` / `ctx.sides()` | Array of ids in state order |
| `ctx.side(id)` | `{ id, activeCombatantId, tokens, properties }`, or `nil` |
| `ctx.field()` | `{ roundNumber, tokens, properties }` |
| `ctx.getProperty(target, key)` | Property value (case-insensitive key), or `nil` |
| `ctx.definitionProperties(kind, id)` | Static `properties` of a `technique`, `trait`, `token`, `archetype` or `statProfile`, or `nil` |
| `ctx.suppressTraits(combatantId?, slotId?, traitTag?)`, `ctx.isTraitSuppressed(combatantId, traitId, slotId?)` | Same as `IProposalContext` |

Each token in a snapshot has the shape
`{ id, stacks, duration, sourceOwnerId, roundsActive, properties }`.

Targets are written as `{ combatant = id }`, `{ side = id }`, `"field"` or
`{ field = true }`. Add `token = id` to address a token's properties.

`ctx.ops` mirrors `IBattleOperations`:

- `dealDamage(id, amount, sourceId?, origin?)`, `heal`, `defeat`
- `applyToken(target, tokenId, stacks?, duration?, sourceOwnerId?, sourceId?)`,
  `clearToken`, `clearTokensByTag`, `transferTokens`
- `modifyStatStage`, `resetStatStages`, `transferStatStages`, `copyStatStages`,
  `stealPositiveStatStages`, `forceSwitch(id, policy?, sourceId?)`
- `setTraitSlot`, `clearTraitSlot`, `swapTraitSlot`, `setAffinities(id, {...})`,
  `copyForm(fromId, toId, sourceId?)` (returns whether the form was copied;
  see `IBattleOperations.CopyForm` for what is copied and kept),
  `addAffinity`, `clearAffinity`, `modifyResource`, `setTechniqueLock`,
  `clearTechniqueLock`, `setPendingTechnique`
- `setProperty(target, key, value)` (value is a number, string or boolean),
  `clearProperty`
- `rollRandom(exclusiveMax)`,
  `emitEvent(kind, subjectId, targetId?, sourceId?, detailId?, value?)`

Where the engine expects an integer, a non-integral number raises an error.

Proposal views mirror the public interception seam. Each is `nil` outside the
phase where it applies:

- `ctx.actionPlan`: `priority`, `actionStat`, `reverseActionOrder`,
  `modifyPriority`, `setPriority`, `scaleActionStat`, `setActionStat`,
  `setReverseActionOrder`.
- `ctx.actionExecution`: `isBlocked`, `blockDetailId`, `accuracyMultiplier`,
  `chanceMultiplier`, `hitCount`, `criticalStage`, `resourceCost`,
  `effectiveBasePower`, technique affinity and stat-override fields;
  `blockAction`, `scaleAccuracy`, `scaleChance`, `setHitCount`,
  `modifyCriticalStage`, `modifyResourceCost`, `setResourceCost`,
  `setBasePower`, `overrideTechniqueAffinity`, `overrideOffenseStat`,
  `overrideDefenseStat`, `bypassTokenTag`, `redirectTargetId`,
  `redirectTarget(combatantId, detailId?)` (technique actions during
  `beforeAction` only, to an active living combatant; once the phase ends and
  the resource is paid, the engine emits `actionRedirected` and the rest of the
  action, including token-tag bypasses registered against the old target, uses
  the new target). Redirecting to a benched or defeated combatant raises an
  error, so check `ctx.combatant(id)` (`isActive`, `isDefeated`) first.
- `ctx.damage`: `amount`, `canCancel`, `isCancelled`, `cancelDetailId`,
  `origin`; `scale`, `setAmount`, `preserveHealthFloor`, `cancel`.
- `ctx.statStage`: `statId`, `delta`, `isCancelled`, `cancelDetailId`;
  `scaleDelta`, `setDelta`, `cancel`.
- `ctx.tokenApplication`: `tokenId`, `target`, `sourceOwnerId`,
  `isCancelled`, `cancelDetailId`; `cancel`. `sourceOwnerId` is the canonical
  id of the source owner passed to `applyToken` (the one the applied token
  records), or `nil` when the caller gave none. Declarative `applyToken`
  effects pass the owner of their source, falling back to the acting
  combatant: a technique effect reports its user; a trait or combatant-token
  effect reports the combatant that owns the trait or holds the token (not
  whoever planted that token); a side or field token effect reports the
  combatant that planted that side or field token (the acting combatant when
  it has none or the planter is not in the battle). Ids are matched ignoring
  case and surrounding whitespace and reported in their canonical form. An
  `activateTrait` effect whose target resolves to no combatant names its
  `traitActivated` event after the same owner. A token that a defender's reaction applies during the attacker's
  action therefore reports the defender even when `ctx.userId` (the combatant
  the engine attributes the application to, e.g. whoever planted the token
  whose effect is resolving) is the attacker.

## Reference Pack

`packs/aether-scripted` is an additive pack composed over `aether-circuit`.
Its scripts are small public examples of long-tail mechanics:

| Script | Bound to | Mechanic |
| --- | --- | --- |
| `decoy.lua` | `decoy-split` (`beforeAction`, `afterAction`) and the `decoy` token (`modifyDamage`, `beforeTokenApply`) | The user pays a quarter of its maximum health into a decoy. The pool lives in the token property `hp`. The decoy absorbs each hit an opponent lands on the holder (`ctx.damage.setAmount(0)`) until the pool runs out, then breaks, so later hits of a multi-hit technique reach the holder. It also cancels tokens that an opponent applies to the holder; the holder's own and allies' tokens still land. |
| `mirror.lua` | the `mirror-veiled` token (`beforeAction`) | Redirects an opponent's technique whose definition property `reflectable` is `true` back onto its user. |
| `mimic.lua` | `mimic-shift` (`afterAction`) | Calls `ctx.ops.copyForm` so the user takes the target's form; reports `actionFailed` when nothing was copied. |

The decoy charges its pool with the amount it sees when its `modifyDamage`
hook runs: after earlier modifiers, before the critical multiplier and damage
variance. A `modifyDamage` effect that runs after it can still replace the
zeroed amount. A zeroed hit skips the variance roll and makes the engine emit
`techniqueHadNoEffect`.

The decoy decides who applies a token from `ctx.tokenApplication.sourceOwnerId`,
so a token that an opponent's reaction applies while the holder is acting is
blocked as well. When there is no source owner, or it is the holder itself
(the effect of a token the holder carries records the holder), it uses
`ctx.userId` instead, so a token whose effect an opponent planted on the holder
is still blocked and one an ally planted still lands. Side and field token
effects already report the combatant that planted the side or field token.
That planter is also the source owner recorded on the applied token, so its
own `tokenSource` selectors, damage attribution and later `ctx.userId` refer
to the planter.

State that must survive between hooks (such as the decoy pool) is stored in
battle properties, never in Lua, so clones and replays see it. The pack's
multi-round battle is replayed by `ScriptedReferencePackTests` with a fresh
runtime per replay and pinned event-log hashes.
