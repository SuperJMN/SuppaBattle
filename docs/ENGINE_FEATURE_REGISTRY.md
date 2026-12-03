# Engine Feature Registry

This document is the living registry for SuppaBattle engine capability, design
decisions, and known gaps. The target is an engine that can execute complex
turn-battle content packs without the engine knowing the source game's identity.

Status values:

- `Done`: implemented and covered by tests.
- `Partial`: implemented enough for current examples, but not complete.
- `Planned`: not implemented yet.
- `Decision`: architectural rule to preserve.
- `Local`: available in a host, private, or local artifact rather than as a
  public engine primitive.
- `Out of Core`: intentionally owned by host apps or adapters, not the battle
  kernel.

## Design Decisions

| ID | Status | Decision | Consequence |
|---|---|---|---|
| D-001 | Decision | Engine vocabulary remains ruleset-agnostic: combatants, affinities, techniques, traits, tokens, formulas, guards, atoms, phases, packs, and assets. | Public APIs do not depend on private-pack terms. |
| D-002 | Decision | Packs may be partial. Rules, techniques, combatants, localization, and presentation can ship separately. | A roster pack can reference techniques that arrive in another pack. |
| D-003 | Decision | References are soft at pack-load time. Missing technique, affinity, token, trait, stat, or asset references are not automatically fatal for partial packs. | Validation distinguishes authoring warnings from runtime errors. |
| D-004 | Decision | Mechanics are data plus native primitives, not arbitrary scripts. | Complex behavior becomes reusable atoms, guards, formulas, selectors, phases, and calculation hooks. Long-tail mechanics may opt into pack-declared script hooks run by an optional host-supplied `ICustomEffectRuntime`; Core stays dependency-free, script hooks are no-ops without a runtime, and declarative primitives remain the preferred authoring path. |
| D-005 | Decision | Localized names/descriptions live in data. | Private or original content can localize without engine branches. |
| D-006 | Decision | Visuals use declarative presentation assets and timelines. | A pack can reference sprites, effects, sounds, and reusable animation primitives. |
| D-007 | Decision | Private compatibility packs, optional audit generators, snapshots, and source-specific names remain local or ignored. | The public engine stays publishable and agnostic. |
| D-008 | Decision | Catalog traits with no reusable native behavior remain localized named data without effects. | The engine does not add one-off branches before a primitive and public test exist. |
| D-009 | Decision | Form/build-category slots should be authored only from explicit source data. | No placeholder slot is invented when a source catalog lacks that field. |
| D-010 | Decision | Progression systems such as towers, shops, training, and mastery stay outside the battle kernel. | Hosts compile progression into battle inputs and consume battle summaries without adding campaign vocabulary to Core. |
| D-011 | Decision | AI annotations are optional generic metadata, not executable pack modules. | Hosts may read roles and weights such as setup, control, hazard, defense, recovery, pivot, finisher, risk, weather, utility, stack, and refresh value while remaining pack-agnostic. |

## Pack Model

| Feature | Status | Notes |
|---|---|---|
| JSON content loading | Done | `ContentPackLoader` loads rules, tokens, traits, techniques, combatants, and presentation. |
| Partial pack loading | Done | `ruleset` and `presentation` are optional. Missing cross-pack references are allowed. |
| Pack composition | Done | `ContentPackComposer` topologically orders packs from `dependencies` (breaking ready-pack ties canonically by pack id), explicitly resolves base ruleset policies (`statSchema`, `damageModel`, `statDerivation`, `resourceExhaustion`, `switchOutCleanup`) via `DeclaredRulesetPolicies`, and applies non-destructive `"mode": "patch"` entity overlays for combatants, techniques, tokens, traits, and affinities while preserving full replacement by default. |
| Active technique loadout | Done | `techniqueIds` defines the default active technique set. |
| Technique pool | Done | `techniquePoolIds` defines the legal pool and may reference future technique packs. |
| Technique resources | Done | `baseResource` initializes tracked active-technique resources and `resourceCost` is consumed at runtime. |
| Resource exhaustion fallback | Done | `resourceExhaustion.fallbackTechniqueId` can substitute a configured fallback technique when the chosen technique and every active technique are empty. |
| Technique affinity overrides | Done | `affinityOverrides` lets a technique replace chart multipliers for specific defender affinities. |
| Stat profile definitions | Done | `statProfiles` define named per-stat multipliers and optional localized `displayNames` (`GetDisplayName(locale)`) that presets can reference through `statProfileId`. |
| Stat derivation definition | Done | `statDerivation` derives preset stats from base stats, level, individual values, effort values, and profile multipliers. |
| Trait slot definitions | Done | `traitSlots` define content-owned categories such as passive, equipment, and innate; archetypes and combatant presets (`traitsBySlot`, merged over the archetype in `CreateCombatant`) validate missing slots, missing traits, and slot/trait mismatches. |
| Localized display names | Done | `displayNames` supports locale keys such as `en` and `es` on affinities, stat profiles, trait slots, traits, tokens, techniques, combatants, and presets. |
| Localized descriptions/flavor | Partial | Techniques expose typed localized `descriptions`; trait/token/UI/log flavor is still planned. |
| Technique AI hints | Done | Optional `aiHints` expose generic strategy roles and weights for host-owned AI without pack-specific code modules. |
| Pack dependency metadata | Done | Packs can declare `version` and required or optional `dependencies` with `minVersion`; validation reports missing, outdated, or circular (`dependency-cycle`) dependencies and strict/composition validation reports ambiguous conflicting base ruleset policies (`conflicting-base-ruleset`). |
| Authoring validation | Done | `ContentPackValidator.ValidateAuthoring` reports unresolved partial-pack references (including `missing-patch-target`) and AI-hint authoring guidance as warnings/info while reporting malformed patches (`malformed-patch`) and structural errors as errors. |
| Strict validation mode | Done | `ContentPackValidator.ValidateStrict` and `ValidateComposition` report unresolved composed references, malformed patches, and dangling patch targets (`missing-patch-target`) without breaking partial pack loading. |
| Asset resolver roots | Done | `presentation.assetRoots` declares reusable base paths and assets can opt into them with `assetRootId` so hosts can resolve files outside the pack folder without copying them. |
| Pack manifest schema version | Done | Top-level integer `schemaVersion` (current: `1`, defaulting to `1` when omitted) is parsed before `ruleset`/`presentation` and validated (`unsupported-schema-version`) separately from pack `version`, `RulesetVersion`, and `ContentHash`. |
| Extensible typed properties | Done | Case-insensitive, trimmed-key `Properties` bags (`PropertyValue`: `decimal \| string \| bool`) load from JSON on `CombatantArchetypeDefinition`, `TechniqueDefinition`, `TraitDefinition`, `TokenDefinition`, and `StatProfileDefinition`, and support `"properties"` / `"removeProperties"` entity patches. Archetype, technique, trait, and token properties are readable from the battle DSL; `StatProfileDefinition.Properties` is static build/profile metadata readable by hosts and future scripts (not queried by battle DSL selectors because `CombatantState` does not retain a `StatProfileId`). |
| Pack script manifest | Done | Top-level `scripts` (`[{ "id", "path" }]`) declares pack-relative script files (rooted paths, drive letters/URI schemes, `..` and empty segments, blank or duplicate ids, and unknown entry properties are rejected at load). `LoadFile`/`LoadDirectory` read them relative to the manifest, `LoadJson(json, scriptSourceResolver)` lets hosts resolve them through virtual file systems, and plain `LoadJson(json)` leaves them unresolved. `ContentPackDefinition.Scripts` / `FindScript` expose `PackScriptDefinition(Id, Path, Source)`. Script contents participate in `ContentHash` only when scripts are declared (packs without scripts keep the raw-JSON hash). Composition unions scripts by id (later topological pack wins, output ordered by id). Validation reports `unresolved-script-source`, `missing-script`, `invalid-script`, and `invalid-script-hook`. |

## Battle Runtime

| Feature | Status | Notes |
|---|---|---|
| Deterministic turn execution | Done | Choices are planned, ordered, executed, traced, and returned as immutable results. |
| Battle replay manifests | Done | `BattleReplayManifest` captures engine version, ruleset version, content hash, seed, choices, and a deterministic SHA-256 event-log hash; `BattleReplayRunner` executes manifests and reports metadata or event-log drift. |
| Priority and action stat ordering | Done | Technique priority and stat schema action stat are data-driven. |
| Affinity chart | Done | Multipliers are data-defined, product-composed over defender affinities, and can be overridden per technique. |
| Parametric damage model | Done | Supports `powerPlusStatDelta` plus `levelScaled` stat-ratio damage with level, affinity, same-affinity bonus, critical policy, and optional deterministic damage variance (`randomDamageMin`/`randomDamageMax`). |
| Calculation traces | Done | Damage traces expose base/final values, modifiers (including `critical.multiplier` and `damage.variance`), source, target, and hit number. |
| Accuracy | Done | Base technique accuracy, per-technique bypass flags, and accuracy/evasion stages are applied during hit checks. |
| Critical hits | Done | `DamageModel` configures `defaultCriticalStage`, `criticalStageChances`, and `criticalIgnoresUnfavorableStages` (by default the critical roll happens after `ModifyDamage`, so `ModifyDamage`-phase chance rolls and critical-stage changes apply to the current hit; enabling `criticalIgnoresUnfavorableStages` evaluates the critical roll before `ModifyDamage` so base damage ignores unfavorable stages) alongside `ModifyCriticalStage` atoms. |
| Multi-hit techniques | Done | Fixed hit counts and weighted random hit-count distributions are supported through `SetHitCount` formulas (bounded defensively at 100 hits per action to prevent unbounded loops on overflowing formulas). |
| Two-turn techniques | Partial | Continuation queue plus charging/invulnerability token shapes and tag-based `BypassTokenTag` bypass/multiplier rules exist; richer interruption rules remain planned. |
| Conditional priority | Done | Guard expressions can model priority attacks that fail when the target's plan does not match. |
| Protection | Done | Guard token, consecutive failure chance, and tag-based `BypassTokenTag` bypass/damage-multiplier rules exist. |
| Entry hazards | Done | Side tokens, switch-in damage, token-stack layers with optional `TokenDefinition.MaxStacks` caps, affinity-scaled hazard formulas (`AffinityMultiplier`), and clearing are supported. |
| Side screens | Partial | Side tokens can modify incoming category damage and support tag-based `BypassTokenTag` bypass rules; multi-target scaling remains planned. |
| Relay/pass mechanics | Done | Switching, tagged token transfer (`TransferTokens`), and stat-stage transfer (`TransferStatStages`) compose cleanly with `SwitchActive` deferred switch-out cleanup in either atom ordering. |
| Self-defeat attacks | Done | `SelfFaint` atom exists. |
| No-effect messaging | Done | Zero-affinity damage and non-damaging techniques opting into `checkAffinityImmunity` emit `TechniqueHadNoEffect` without applying damage or technique `AfterAction` effects. |
| Stat stages | Done | Generic bounded stages clamp to -6..+6, affect damage stats, action ordering, accuracy, and evasion, support `ModifyStatStage`, `ResetStatStages`, `TransferStatStages`, `CopyStatStages`, and `StealPositiveStatStages`, and reset on switch-out according to `RulesetDefinition.SwitchOutCleanup`. |
| Switch-out cleanup policy | Done | `RulesetDefinition.SwitchOutCleanup` (`switchOutCleanup`, defaulting to resetting outgoing stat stages and clearing combatant tokens marked `clearOnSwitchOut: true`) runs after `SwitchOut` on voluntary/forced switches, after enclosing phase atoms for `SwitchActive` relays, and on defeated replacement without firing `SwitchOut` passives; strict/authoring validation rejects `clearOnSwitchOut: true` on non-combatant tokens. |
| Status conditions | Partial | Action locks, residuals, token clearing (including party-wide `UserBench`/`UserTeam` clearing), source-owner selectors, immunity-like guards, unified `BeforeTokenApply` interception (evaluating pure legacy blockers before stateful `BeforeTokenApply` interceptors), declarative `TokenDefinition.ExclusiveTag` (`exclusiveTag`) exclusivity (blocking conflicting and same-id re-applications across `ApplyToken` and `TransferTokens`), `OnTokenExpired` expiry hooks, and bench-aware combatant token ticking (`tickWhileBenched`, defaulting to `false`) are expressible; exact duration policies remain content work. |
| Weather-style field state | Partial | Field tokens can modify damage, action order, accuracy, upkeep, and healing; exact edge cases remain content work. |
| Terrain and rooms | Done | Field tokens can express grounded/airborne guard shapes and field-driven speed inversion via `ReverseActionOrder` in `PlanPriority` (boolean per round—multiple reversal effects do not cancel each other—inverting `ActionStat` order within each priority bracket while preserving priority brackets and deterministic sequence ties). |
| Resources | Done | Tracked active-technique resources decrement when a technique is used, block individual empty choices with `resource.empty`, execute a ruleset fallback when every active technique is empty, and support `ModifyResource` (`current`/`lastUsed`/`specific`) plus `BeforeAction` `ModifyResourceCost` modifiers. |
| Items/equipment | Partial | Equipment-style traits can heal, modify damage/action order, react after tagged hits, consume slots, and keep generic technique locks until switch-out. Broader catalog coverage remains private-pack work. |
| Abilities/passives | Partial | Passive-style traits can run switch-in, switch-out, modify-damage, after-hit, upkeep, low-health, newly-applied-token, stat-stage-change, weather, survival, and immunity effects. |
| Build/profile modifiers | Done | Presets can carry level, individual values, effort values, agnostic `statProfileId` (with localized `displayNames`), and per-slot `traitsBySlot` overrides merged over the archetype; `CreateCombatant(..., presetId)` applies them cleanly. |
| Level/stat derivation formulas | Done | Scaled stat derivation is generic and data-defined. |
| Forced switch and drag effects | Partial | `ForceSwitch` can eject an active target into the first living reserve or a deterministic random living reserve on that side, run switch-out/switch-in hooks, clear pending continuations, and cancel the outgoing actor's planned action if it would otherwise resolve from the bench. Blockers, bypass policy, and multi-combatant drag rules remain planned. |
| Multi-combatant formats | Planned | Singles first; multi-target formats require target selection and spread damage rules. |
| Dynamic battle-state properties | Done | Clonable, case-insensitive `Properties` bags (`PropertyValue`: `decimal \| string \| bool`) on `BattleState`, `BattleSideState`, `CombatantState`, and `StateToken` preserve custom runtime state across `Clone()` and token transfers (`StateToken.AddOrStack` merges incoming token properties last-write-wins) without modifying core fields. `TargetSide` property operations are strict no-ops/misses when `context.Target` is null rather than falling back to `UserSide`. |
| Minimal deterministic turn history | Done | Per-combatant `CombatantState.LastTechniqueId` (cloned in `CombatantState.Clone()`, updated after `TechniqueUsed` completes its action phases) and per-turn `BattleRuntime` damage-received records storing explicit `DamageOrigin` (`AttackerId`, `CategoryId`, `SourceTags`)—recorded uniformly inside `IBattleOperations.DealDamage` (accumulating multi-hit technique damage and resetting each round)—drive `LastTechniqueIs`, `ActorTookDamageThisTurn`, and `LastDamageReceived` with zero extra RNG draws. |
| Battle operations facade | Done | `IBattleOperations` (obtained via `BattleEngine.CreateOperations`, which operates on the supplied `BattleState` in place—clone first for speculative evaluation—and addresses combatant, side, field, and token scopes through case-insensitive `BattleTarget` / `BattleTargetScope`) centralizes battle mutations (`DealDamage` with explicit `DamageOrigin` attribution and built-in per-turn damage history recording, `Heal`, `Defeat`, `ApplyToken`, `ClearToken`, `ClearTokensByTag`, `TransferTokens`, `ModifyStatStage`, `ResetStatStages`, `TransferStatStages`, `CopyStatStages`, `StealPositiveStatStages`, `ForceSwitch`, `SetTraitSlot`, `ClearTraitSlot`, `SwapTraitSlot`, `SetAffinities`, `AddAffinity`, `ClearAffinity`, `ModifyResource`, `SetTechniqueLock`, `ClearTechniqueLock`, `SetPendingTechnique`, `SetProperty`, `ClearProperty`), deterministic RNG (`RollRandom`), `BattleEvent` emission (`EmitEvent`), and `CalculationTrace` recording (`RecordCalculation`), backed by shared actor/selector resolution and consolidated combatant eligibility. |
| Interception and proposal context seam | Done | `IProposalContext` (paired with nullable phase-specific views `IActionPlanProposal`, `IActionExecutionProposal`, `IDamageProposal`, `IStatStageProposal`, `ITokenApplicationProposal`), `IProposalInterceptor` (optional `BattleEngine` constructor seam), and explicit `EffectExecutionStage` (`ScopeModifier` before `Standard`, exposed via `BattleEngine.GetExecutionStage` and `EffectAtom.ExecutionStage`) expose proposal reading, cancellation, scaling/replacement, action-scoped overrides, trait suppression, and token-tag bypass through public types while keeping `RuleExecutionContext` internal. Declarative atoms and the public views share one internal mutation decision site (`ProposalMutations`); atoms keep their legacy formula-evaluation conditions and raw `detailId` labels (normalization and phase validation apply only at the public view boundary), so existing packs keep identical event logs, calculation traces, RNG draws and `ContentHash` (pinned by golden `LegacyBehaviourParityTests`). The interceptor runs once per stage after that stage's declarative atoms; lists assembled outside `CollectEffects` (off-field `EndRound`, `OnTokenExpired`) keep collection order for atoms, bracketed by the `ScopeModifier` and `Standard` interceptor calls. Known limits: attack damage in `ModifyDamage` cannot be cancelled (only set to 0), there is no damage redirect, and `BeforeTokenApply` cannot alter stacks/duration in place. |
| Custom effect runtime contract | Done | Optional `ICustomEffectRuntime` (`Invoke(CustomEffectInvocation, IProposalContext)`) accepted by `BattleEngine` and `BattleReplayRunner.Run` overloads. `AtomKind.InvokeScript` atoms (`EffectAtom.InvokeScript`, JSON `invokeScript` with `scriptId`, `hook`, optional `stage`) bind hooks on techniques, traits, and tokens with the usual phase, eligibility, guard, chance, suppression, bypass, and patch semantics. `RulesetDefinition.ScriptHooks` (`RulesetScriptHook`, JSON `ruleset.scriptHooks`, keyed by id and run in canonical id order without a source owner after field tokens, plus `OnTokenExpired`) binds ruleset-wide hooks. Without a runtime, hooks emit no events and draw no RNG. |
| Deterministic Lua script runtime | Done | `SuppaBattle.Scripting.LuaScriptRuntime` (built from `PackScriptDefinition`s or `FromPack`) implements `ICustomEffectRuntime` on the MIT, pure C# LuaCSharp 0.5.8 interpreter (Lua 5.2, no `Reflection.Emit`, no native binaries, `IsAotCompatible`). Scripts compile once and return a table of hook functions; each invocation re-runs the chunk in a fresh allowlisted environment (no `io`/`os`/`debug`/`package`/`require`/`load*`/`dofile`/`print`/`collectgarbage`/`coroutine`/`string.dump`/Lua patterns/`math.randomseed`/transcendental math; ASCII-only `upper`/`lower`, exact `ldexp`, invariant culture), so no state survives between hooks, clones, or replays. `math.random(m[, n])` draws once through `IBattleOperations.RollRandom`; `tostring`/`string.format` hide reference identities; the string metatable is locked. `LuaScriptRuntimeOptions` bounds each outermost invocation (`InstructionBudget`, shared with re-entrant nested hooks and charged for host string/table work, VM instructions counted in blocks of 64 and reset per outermost call; `MaxCallDepth`; `MaxStringLength` for `string`-library and `table.concat` results), and budget aborts, nested-hook failures and host faults inside operations cannot be swallowed by `pcall`/`xpcall`. Failures surface as `LuaScriptException` (`Compile`, `Runtime`, `InstructionBudgetExceeded`, `UnknownScript`, `UnknownHook`, `InvalidModule`). `ctx` exposes live read-only invocation fields, snapshot readers (`combatant`, `side`, `field`, `getProperty`, `definitionProperties`), the proposal views, trait suppression, and `ctx.ops` mirroring `IBattleOperations` (see `docs/SCRIPTING.md`). Memory is not metered yet (#43). |

## DSL Primitives

| Primitive Area | Status | Current Coverage | Expected Growth |
|---|---|---|---|
| Effect phases | Partial | Plan, before action, before accuracy, hit count, modify damage, after hit, after action, switch-in, switch-out, end-round, and unified interception/lifecycle phases (`BeforeDirectDamage`, `BeforeStatStageChange`, `BeforeTokenApply`, `OnFaint`, `OnTokenExpired`); combatant-owned effects default to active living combatants (preserving switch participants, interception recipients on `Before*` phases, and the fainting combatant on `OnFaint`) with orthogonal `triggerWhileBenched` and `triggerWhileDefeated` opt-in flags, and normal active/side/field `EndRound` passes skip sides whose active combatant is defeated. | Replacement, richer upkeep. |
| Atoms | Partial | Fail, damage-and-fail, token apply/clear, token-tag clearing, unified `BeforeTokenApply` and legacy cross-phase token-application blocking (deterministic; `chancePercent` rejected on `BlockTokenApplication` via `unsupported-blocker-chance`), proposal cancellation (`CancelProposal`), stat-stage delta scaling/inversion (`ModifyStatStageDelta`), direct damage (with optional `sourceTags`), healing, damage modifier, action-stat modifier, accuracy modifier, secondary-chance modifier (`ModifyChance`, per-hit scoped on `ModifyDamage`/`AfterHit`), base-power override (`ModifyBasePower`, which can also enable damage on non-`utility` techniques with static `Power = 0` so trait-level overrides should guard appropriately), technique affinity/offense-stat/defense-stat overrides (`OverrideTechniqueAffinity`, `OverrideOffenseStat`, `OverrideDefenseStat`), tag-based token bypass with optional damage multiplier (`BypassTokenTag`, bound to the action's target/target-side/field), field-driven action-order inversion (`ReverseActionOrder`), health-floor preservation, technique lock set/clear, property set/clear (`SetProperty`, `ClearProperty`), continuation, switch, force switch, transfer, self-faint, hit count, critical stage, stat stage, stat-stage reset/transfer/copy/positive-steal (`ResetStatStages`, `TransferStatStages`, `CopyStatStages`, `StealPositiveStatStages`—which strips positive stages from source before applying destination `ModifyStatStage` interception), resource adjustment and cost modification (`ModifyResource`, `ModifyResourceCost`), affinity mutation (`SetAffinities`, `AddAffinity`, `ClearAffinity` / JSON `removeAffinity`), trait activation, trait-slot set/clear/swap/action-suppression (`SetTraitSlot`, `ClearTraitSlot`, `SwapTraitSlot`, `SuppressTraits`); `BattleEngine.IsSupportedAtomKind` and strict/authoring `unsupported-atom-kind` validation reject unhandled atom kinds with no silent no-op enum values. | Redirects, multi-target spread. |
| Guards | Partial | Logical guards, source owner, technique tags/categories/affinities, technique-lock mismatch, planned category, acted state, affinity ids/tags (`ActorHasAffinity`, `ActorHasAffinityTag`), user/technique shared affinity (`UserSharesTechniqueAffinity`), token ids/tags, trait slots/tags (`ActorHasTraitInSlot`, `ActorHasTraitTag`, `ActiveTraitHasTag`), health fractions, newly applied action tokens, stat-stage changes, per-turn damage received (`ActorTookDamageThisTurn`), last technique used (`LastTechniqueIs`), generic formula comparison (`CompareFormula`), interception/event context (`DamageHasSourceTag`, `ProposedStatIs`, `EventTokenIs`, `EventTokenHasTag`), action-hit/damage-dealt, switch action, continuation release, property equality (`PropertyEquals`, `TechniquePropertyEquals`, `TraitPropertyEquals`). | Chance context, side/field states, format checks. |
| Formulas | Partial | Constant, arithmetic/math (`Add`, `Subtract`, `Multiply`, `Divide`, `Pow`, `Max`, `Min`, `Clamp`, `Floor`, `Ceiling`), combat-state lookups (`MaxHealth`, `CurrentHealth`, `MissingHealth`, `Level`, `Stat` with `effective` toggle, `StatStage`, `StatStageSum` with `positiveOnly`/`negativeOnly`, `AffinityMultiplier`, `TokenStacks`, `TokenRoundsActive`, `BasePower`, `DamageDealt`, `LastDamageReceived` with optional `categoryId`), proposal lookups (`ProposedDamage`, `ProposedStatStageDelta`), weighted random choices, and dynamic-first/static-fallback property lookups (`Property`, `TechniqueProperty`, `TraitProperty`). | Multi-combatant aggregates and team/bench counts. |
| Selectors | Partial | User, target, incoming, source owner, token source, opponent active, sides, field, living user bench (`UserBench`), living user team (`UserTeam`). | All opponents, all allies, random target, previous holder, fainted combatant. |
| Tags | Partial | Technique, token, affinity, trait tags. | Tag namespaces and authoring validation. |

## Presentation And Assets

| Feature | Status | Notes |
|---|---|---|
| Asset declarations | Done | Assets have id, path, kind, optional `audioCategoryId` for playable audio assets, and optional `assetRootId` for shared or host-provided roots. |
| Sequence/parallel animation steps | Done | Basic timeline structure exists. |
| Repeat animation step | Done | `repeat` runs a nested animation step a bounded number of times for rapid dash, wobble, or multi-hit authoring without duplicating JSON. |
| Feature gates | Done | `featureGate` lets packs require audio, music, animated sprites, particles, camera transforms, expensive effects, or GPU effects for a nested step and provide a validated fallback branch. |
| Wait/timing step | Done | `wait` can pause a timeline without adding a visual or audio effect. |
| Sound steps | Done | `playSound` can reference a fixed sound id; `playActorSound` can resolve an actor-scoped sound id template such as `{archetype}-cry`; both accept pack-authored `pitch`, `volume`, and `delayMs` values. |
| Actor motion/impact steps | Done | `lunge`, `shiftActor`, `returnActor`, and `shakeActor` cover basic combatant motion and hit feedback with easing where relevant. |
| Actor transform/color accents | Done | `rotateActor` and `tintActor` cover sustained wobble/spin and non-instant color overlays without source-specific effect names. |
| Projectile step | Done | `spawnProjectile` references sprite assets, actor/layout anchors, and optional rendered size. |
| Projectile barrage | Done | `projectileBarrage` can emit multiple directional particles with optional asset, stagger, spread, color, and easing. |
| Arc projectiles | Done | `arcProjectile` and `arcProjectileBarrage` support sprite-backed parabolic paths, deterministic spread, optional tangent rotation, launch windows, and layer routing. |
| Beam primitive | Done | `beam` draws a temporary procedural energy line between anchors with color, width, duration, and layer routing. |
| Trail primitive | Done | `trail` draws a procedural tapered motion streak between anchors with color, width, duration, tail length, segment count, and layer routing. |
| Flash step | Done | `flash` applies actor or field hit feedback with color, duration, anchor routing, and optional opacity. |
| Screen tint | Done | `screenTint` applies a timed full-scene color overlay with independent fade-in, hold, and fade-out phases. |
| Standard battle anchors | Done | `user`, `target`, `scene`, `userFront`, `userBack`, `userBench`, `targetFront`, `targetBack`, `targetCenter`, `targetBench`, `field`, and `projectileOrigin` load from JSON. |
| Sprite frame playback | Done | `showSpriteFrame` can display a single indexed frame from a sprite asset at an actor/layout anchor. |
| Animated sprite playback | Done | `playSpriteAnimation` can target an animated sprite asset or sprite sheet range with frame timing, optional looping, and layer routing. |
| Actor sprite playback control | Done | `setActorAnimationPaused` lets packs pause or resume an actor's mounted sprite playback without naming any source-specific status. |
| Sprite motion emitters | Done | `fallingSprites` and `orbitSprites` cover rain/hail/rockfall and orbiting weapon/status accents with reusable sprite assets. |
| Hit synchronization | Done | `syncBattleEvent` timeline cues map impact frames to runtime `BattleEventKind` values, optional source/detail filters, occurrence index, and declarative hit pause. |
| Calculation-driven presentation branching | Done | `calculationSwitch` can select a nested presentation step by comparing a named calculation modifier, enabling pack-authored damage-scale responses such as alternate sound, flash, or camera feedback. |
| Timeline token overlays | Done | `showTokenOverlay` binds a temporary visual overlay asset to a token id, target anchor, layer, duration, and loop flag with strict token/asset validation. |
| Render layer routing | Local | `SuppaBattle.Arena` maps existing `layer` hints and front/back anchors into bounded background, between-actor, front-actor, scene-overlay, and top-overlay canvases. |
| Persistent visual attachments | Local | Packs can declare token-keyed combatant, side, or field attachments with strict token/asset validation; `SuppaBattle.Arena` projects active attachments from screen state and mounts/unmounts them through renderer-owned layers during playback. |
| Sprite cluster attachments | Done | `spriteCluster` visual attachments mount multiple pack-authored sprites at relative actor offsets with optional bob motion, so persistent token visuals such as seeds, crystals, spores, or badges can follow combatant movement without replacing content effects. |
| Actor visibility/subsurface steps | Done | `setActorVisibility`, `burrowActor`, and `emergeActor` let packs hide, reveal, and clip combatants through asset-backed surface effects without source-specific move names. |
| Lifecycle choreography | Done | Actor `fadeActor`, `scaleActor` (including optional `scaleX`/`scaleY`), `blinkActor`, `resetActorVisual`, `prepareEntryPose`, and actor sound steps support pack-authored fail, KO, faint, switch-out, and switch-in timelines. |
| Camera/shake/zoom | Done | `shakeCamera` and `zoomCamera` steps can target the scene or a battle/layout anchor with declarative duration and magnitude/scale. |
| Particle emission | Done | `emitParticles` emits a referenced particle asset from a battle/layout anchor with count, spread radius, duration, particle lifetime, and layer. |
| Sparkle burst | Done | `sparkleBurst` emits procedural star particles from an anchor for healing, reward, or drain-style accents without requiring a packed sprite asset. |
| Host animation execution | Local | `SuppaBattle.Arena` consumes pack-authored technique animations during battle playback and falls back to static/procedural visuals when assets are absent or a `featureGate` is unsupported. |
| Host event-sync playback | Local | `SuppaBattle.Arena` uses `syncBattleEvent` cues to advance matching HP/log frames and token-driven visual attachment state at visual impact time, including repeated/detail-filtered sync points while the pack animation continues running. |
| Animation explorer | Local | `SuppaBattle.Arena` can play pack-authored technique animations and built-in primitive probes against selected combatant previews. |
| Pack theme metadata | Done | Presentation packs can declare `mainMenuThemeAssetId` and `battleThemeAssetId`, validated against pack assets; hosts can resolve those assets and play them in the corresponding screen context. |
| Affinity visual styles | Done | Presentation packs can declare `affinityStyles` with `accentColor` and optional `foregroundColor`; strict validation checks referenced affinities and hex colors, and hosts can use them for action UI. |
| Technique resource presentation | Done | Presentation packs can declare `techniqueResourceStyle` localized labels; hosts can show tracked technique resources without source-specific terminology. |
| Shader effects | Done | `shaderEffect` references a pack shader asset, origin/destination anchors, duration, easing, layer, and typed uniforms; packs should wrap GPU-dependent usage in `featureGate: GpuEffects` with a non-GPU fallback branch. |
| Audio categories | Done | Presentation packs can declare music, sound-effect, ambient, UI, and voice categories with volume and optional music-ducking metadata; `SuppaBattle.Arena` resolves category metadata and applies category volume while keeping battle music steady during effects. |
| Asset pack roots | Done | Presentation packs can declare asset roots and reference them from asset declarations; `SuppaBattle.Arena` resolves local and URI-style roots during pack loading. |

## Public/Private Compatibility Boundary

| Area | Status | Source Of Truth |
|---|---|---|
| Public sample pack | Done | `packs/aether-circuit/pack.json` with original content. |
| Public technique matrix | Done | `docs/TECHNIQUE_MATRIX.md` lists public technique ids, primitive shape, coverage, and gaps. |
| Public tests | Done | Tests use original/fictitious names and scan tracked files for private compatibility vocabulary. |
| Arena local compatibility pack | Local | `SuppaBattle.Arena` versions a self-contained compatibility pack for host playback smoke checks while keeping engine APIs source-agnostic. |
| Private compatibility adapters | Local | May exist on the developer machine, but are ignored or kept outside this public repo. |
| Private compatibility packs | Local | Authored or curated local packs may validate complex compatibility; optional generator snapshots are audit aids, not the roadmap source of truth. Names, assets, snapshots, and data are not tracked. |

## Host Progression Boundary

| Area | Status | Notes |
|---|---|---|
| Battle inputs from host progression | Decision | Host systems may prepare stats, levels, techniques, traits, items, resources, seeds, and presentation metadata before creating a battle. |
| Battle summaries for host progression | Planned | Needed so hosts can update mastery, rewards, retries, training checkpoints, economy, and persistence from battle results without engine-specific campaign code. |
| Tower/adventure orchestration | Out of Core | Encounter generation, shops, recruitment, save slots, retries, and training loops belong to host apps or adapter packages. |
| Mastery-style progression | Out of Core | Mastery should compile to normal battle inputs and presentation metadata; the battle runtime should not expose mastery-specific concepts. |

## Validation Policy

| Mode | Status | Purpose |
|---|---|---|
| Load-time structural validation | Partial | Parse JSON, required local fields, enum values, formula/guard shape. |
| Authoring warnings | Done | `ValidateAuthoring` downgrades unresolved `missing-*` references to warnings so partial packs can be inspected before composition. |
| Composition validation | Done | Presentation validation runs during composition; strict graph validation includes trait slots, stat profile references, and composed references through `ValidateStrict`/`ComposeStrict`. |
| Runtime validation | Done | Executing an unknown technique throws from `RulesetDefinition.GetTechnique`. |
| Public surface hygiene | Done | Tracked public files are checked for private compatibility vocabulary. |
| Replay drift detection | Done | Public replay fixtures execute manifests from a starting state and compare engine version, ruleset version, content hash, and event-log hash. |
| Host playback smoke coverage | Done | Arena tests cover pack asset resolution, non-empty battle timelines, visual cue dispatch, animation explorer behavior, selected presentation samples, and desktop nonblank battle/explorer rendering. |
| Private compatibility suite | Local | Representative private-pack tests can run locally without entering the public solution. |
