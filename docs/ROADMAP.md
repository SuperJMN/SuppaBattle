# Roadmap

This roadmap tracks the path from the current agnostic battle kernel to a
complete data-pack engine. Keep it current whenever a mechanic, pack schema rule,
or presentation primitive lands.

## Strategic Goal: Complete Battle Modeling

The engine target is complete battle execution, not campaign progression.
Progression systems can prepare combatants before a battle and consume battle
summaries afterward, but they must not add campaign-specific concepts to the
kernel.

Priority order:

1. **Private compatibility packs and harness**: maintain private authored or
   curated compatibility packs, validate them against `ContentPackValidator`,
   and keep exact catalog names/assets/snapshots outside the public repo.
   Reference-derived generators may remain local audit tools, but they are no
   longer the roadmap source of truth.
2. **Determinism and replay contract**: record `EngineVersion`,
   `RulesetVersion`, `ContentHash`, seed, choices, and event-log hash, then
   replay manifests to detect metadata or event-log drift.
3. **Core battle gaps**: close mechanics that are battle semantics, especially
   resource exhaustion fallbacks, random hit distributions, status application
   policy, reflection/redirection, first-class continuation/replacement hooks,
   forced switch/drag, multi-target/spread rules, and fuller weather/terrain/side
   lifecycles.
4. **Presentation parity**: build the adapter from pack/state/events/calculation
   traces into a battle-screen timeline, then add high-fidelity primitives only
   when the adapter needs them.
5. **Authoring and migration tooling**: add warnings, locale coverage,
   dependency metadata, schema snapshots, migration versioning, and concise pack
   author examples.

Current reference-pack gap snapshot:

- `P1 / Private compatibility authoring`: the current private compatibility
  packs already cover a broad battle catalog: affinities, stat schema, localized
  techniques, combatant presets, resources, traits, items, statuses, field/side
  tokens, presentation assets, and AI hints. New compatibility work should
  prefer authored source packs or overlays plus targeted reusable engine
  primitives. Generator output is useful historical context, not a required
  authoring path.
- `Done in SuppaBattle.Arena / Host preset wiring`: combatant presets
  and profile/build modifiers are exported, engine-supported, exposed by the
  host team-selection model, and passed into combatant creation by quick-battle
  and team setup flows so profile-derived stats are exercised in real battles.
- `Done in SuppaBattle.Arena / Resource fallback`: the private compatibility
  ruleset wires its fallback technique into
  `resourceExhaustion.fallbackTechniqueId`, and the Arena pack transcript
  coverage verifies that all-active-empty resources execute the configured
  fallback instead of failing with `resource.empty`.
- `P3 / Continuation and bypass semantics`: two-turn invulnerability is
  expressible as charge plus queued continuation, but exact vulnerable-source
  bypass tables and damage multipliers still require a reusable primitive.
- `P3 / Targeting and formats`: current targeting is singles-first. Full
  compatibility still needs selectors and rules for all-opponents, all-allies,
  random/previous/fainted targets, spread damage, and multi-combatant formats.
- `P3 / Status and field policy`: common statuses, terrain, weather, screens,
  hazards (including affinity-scaled hazards and `maxStacks`-capped layers),
  guards, token-application blockers, and opt-in non-damaging affinity
  immunity (`checkAffinityImmunity`) exist, while exclusivity, broader status
  immunity policy, substitute-like action blockers, reflection/redirection,
  side-screen bypass rules, forced-switch blockers, and richer drag policies
  remain the main battle-semantics gaps.
- `P3 / Traits and equipment`: current traits/items can already cover several
  passive and equipment behaviors, but catalog-wide parity should keep
  data-only traits documented until a generic atom, guard, formula, phase, or
  selector can express the behavior without a source-specific branch.
- `P4 / Presentation`: pack-authored presentation covers the main playback
  primitives used by the host, including trails, sprite-cluster token
  attachments, and feature-gated shader effects, plus declarative audio
  categories, sound timing offsets, and volume.
- `Out of Core`: adventure/tower maps, shops, recruitment, mastery/training
  loops, economy, and reward screens remain host progression systems. They
  should compile into battle inputs and consume battle summaries rather than
  expanding the battle kernel.

Host progression boundary:

- A tower, training loop, shop, recruitment system, or mastery-like progression
  layer belongs outside Core.
- Such a host layer may derive stats, unlock techniques, choose loadouts,
  choose presets/builds, assign traits/items, set resources, select encounters,
  choose seeds, and attach presentation metadata before battle creation.
- After battle completion, the host layer may read a battle summary to update
  rewards, retries, economy, persistence, training checkpoints, or mastery-like
  progress.
- If progression needs new engine support, the support must be framed as a
  battle-agnostic primitive, not as tower or mastery vocabulary.

## Milestone 0: Current Baseline

Status: `Done`

- Core deterministic battle loop.
- Data-defined affinities, stat schema, damage model, techniques, tokens, traits,
  formulas, guards, phases, and basic effect atoms.
- Localized `displayNames` on affinities, techniques, tokens, traits, and
  combatant archetypes.
- Localized technique `descriptions`.
- `techniqueIds` for active/default loadouts.
- `techniquePoolIds` for legal pools with soft references.
- Typed combatant `baseStats`, presets, agnostic stat profile aliases, and effort
  values.
- Partial pack loading.
- Pack composition with `ContentPackComposer` plus strict composed validation
  through `ContentPackValidator` and `ComposeStrict`.
- Reference `aether-circuit` pack with original content and representative
  mechanics.

## Milestone 1: Pack Model And Public Sample Pack

Status: `Done`

- Public pack format covers rules, affinities, techniques, combatants,
  localization, animations, and assets.
- Public `aether-circuit` pack validates pluggable original combatants and
  representative combat mechanics without code registration.
- Generated or private compatibility outputs are ignored and must stay outside
  the public surface.
- Public docs and tests describe compatibility generically as private or external
  packs.

## Milestone 2: Ruleset Fidelity

Status: `Done`

Implemented:

- Added `levelScaled` damage beside `powerPlusStatDelta`: level-scaled base
  damage, stat ratio, affinity effectiveness, and same-affinity bonus.
- Added per-technique affinity overrides.
- Added `baseResource` loading and runtime `resourceCost` consumption for active
  techniques, including action failure when tracked resources are empty.
- Added presentation-authored technique resource labels so hosts can surface
  remaining uses without baking source-specific terminology into the engine.
- Added per-technique accuracy bypass flags and no-effect messaging for
  zero-affinity damage.
- Added bounded stat stages with `modifyStatStage` atoms; stages affect damage
  stats, action ordering, accuracy, and evasion.
- Added content-defined `statProfiles` (with optional localized `displayNames`),
  `statDerivation`, preset level, individual values, effort values, and preset
  `traitsBySlot` overrides merged over archetype slots. Preset combatant
  creation can now derive playable stats and passive/equipment loadouts from
  base stats plus profile/build data without source-specific vocabulary.

## Milestone 3: Status, Field, And Side Systems

Status: `Done`

Implemented:

- Added reusable major-status primitives as data-defined combatant tokens. The
  core supports source-owner selectors/guards, damage modifiers, action-stat
  modifiers, token clearing, and end-round token effects.
- Added reusable volatile-condition primitives for action blocking, self damage,
  token-source healing, continuation states, trapping, and invulnerability.
- Added field-token support for weather-style damage modifiers and residuals.
- Added side-screen and layered-hazard support using side tokens, source-side
  guards, side/field token stack formulas, and clear-token atoms.
- Added terrain-style field-token support with grounded/airborne guards.

## Milestone 4: Trait, Equipment, And Build Slots

Status: `Partial`

Implemented:

- Added content-defined `traitSlots` with strict validation for slot ids,
  missing traits, and trait-to-slot mismatches.
- Added trait-compatible phases for switch-in, switch-out, before accuracy,
  after hit, damage modification, action-stat modification, after action, and
  end-round upkeep.
- Added reusable trait atoms for activation messages, slot consumption, and
  token-by-tag clearing.
- Added reusable guards for low/full health fractions, active trait tags, tokens
  newly received during the current action, and stat-stage changes.
- Added generic technique locks that remember a selected technique until
  switch-out.
- Added immediate consumable cleanup through action-phase trait-slot clearing
  plus token-tag clearing.
- Locked the catalog-data policy: traits without reusable native behavior
  remain localized named data with no effects until a primitive and public test
  exist.

Remaining:

- `Partial`: richer equipment/passive catalogs remain private-pack work until a
  reusable primitive is justified. Add only generic guards, atoms, selectors, or
  formulas that multiple battle rules can reuse.
- `Blocked`: form or build-category slots require explicit source data. Do not
  invent placeholders.

## Milestone 5: Technique Catalog Completeness

Status: `Partial`

Implemented:

- Current public mechanics are represented as techniques with ids, localized
  names/descriptions, affinity, category, power, accuracy, priority, resource
  cost, targeting, tags, and effects.
- Added `damageDealt` and `max` formulas so drain, recoil, and minimum-1
  damage/healing shapes can be expressed compositionally through existing `heal`
  and `dealDamage` atoms.
- Critical-stage handling now supports ruleset-configured `defaultCriticalStage`,
  `criticalStageChances`, and `criticalIgnoresUnfavorableStages` alongside
  `ModifyCriticalStage` atoms, plus optional deterministic damage variance
  (`randomDamageMin` / `randomDamageMax`) and opt-in non-damaging affinity
  immunity (`checkAffinityImmunity`).
- Multi-hit techniques can now use weighted random hit-count formulas as well
  as fixed hit counts.
- Added public regression coverage for damage-based healing, recoil,
  max-health self recovery, base critical chance, guard, conditional priority,
  hazards, charge/release, relay, fixed/random multi-hit, forced critical, and
  self-defeat shapes.
- Added ruleset-level resource exhaustion fallback: if the chosen active
  technique is empty and every active technique is empty, the engine can execute
  a configured fallback technique and emit a `ResourceFallbackUsed` event.
- Added a `ForceSwitch` atom so a technique, token, or trait can eject an active
  target into the first living reserve, or a deterministic random living reserve,
  on that side, fire switch-out/switch-in hooks, cancel the outgoing actor's
  pending continuation, and prevent that actor's already planned action from
  resolving from the bench.
- Added a generic `BlockTokenApplication` atom so combatant, side, field, or
  trait effects can prevent newly applied tokens by tag without hardcoding a
  status or source ruleset policy.
- Added optional technique-level `aiHints` with generic roles and numeric weights
  so host-owned AI can value setup, defense, hazards, control, recovery, risk,
  weather, utility, stack value, and refresh value without loading pack-specific
  strategy code.
- Added authoring validation for AI hint coverage, unknown roles/weights,
  redundant roles, and unannotated strategic candidates.
- `SuppaBattle.Arena` now consumes those generic hints through a host-owned
  Utility AI with `Casual`, `FairTense`, and `Expert` profiles, bounded
  lookahead, battle memory, switch evaluation, and anti-redundancy for already
  active hazards/setup-style state.
- Added a public technique matrix at `docs/TECHNIQUE_MATRIX.md`.

Remaining:

- `High`: richer resource exhaustion policies beyond all-active-empty fallback
  actions remain incomplete.
- `High`: status application needs a fuller generic pipeline for exclusivity,
  immunity policy, richer blocker bypass rules, substitute-like action blockers,
  reflection, and redirection.
- `High`: first-class continuation and replacement hooks are still needed for
  richer charge/release bypasses, delayed effects, interruption/cancel policies,
  faint replacement policies, forced-switch blockers, and richer drag effects.
- `High`: source-specific bypasses and multi-target spread rules remain gaps.
- `Medium`: richer ability/item catalogs should be driven by private pack data
  and should add native primitives only when data composition is not
  enough.
- `Medium`: richer strategic annotations may expand beyond technique-level hints
  only when a host AI needs more generic context; source-specific strategy
  modules stay out of the public engine.
- `Blocked`: any exact compatibility rule that requires source-specific data not
  present locally should be documented as a private pack gap, not invented in the
  engine.

## Milestone 6: Presentation Completeness

Status: `Partial`

Implemented:

- Asset declarations with id, path, and kind.
- Sequence and parallel animation steps.
- Wait/timing steps.
- Sound, projectile, and flash steps, including optional pack-authored flash opacity.
- Actor motion and impact steps: lunge, shift, return, and shake.
- Directional projectile barrage steps for multi-particle travel effects.
- Standard battle/layout anchors: `user`, `target`, `scene`, `userFront`,
  `userBack`, `userBench`, `targetFront`, `targetBack`, `targetCenter`,
  `targetBench`, `field`, and `projectileOrigin`.
- JSON loader coverage for layout anchors in projectile and flash steps.
- Sprite frame playback and animated sprite playback steps.
- `syncBattleEvent` timeline cues for impact-frame alignment with runtime battle
  events, including declarative hit-pause duration.
- Camera shake and zoom steps for scene-wide and anchor-focused impact emphasis.
- Timeline token overlays with strict token and asset reference validation.
- Particle emission steps with strict particle asset reference validation.
- Sparkle burst steps for procedural healing or reward-style accents.
- `SuppaBattle.Arena` can execute pack-authored technique animations during
  battle playback, including audio, actor/camera movement, projectiles, sprite
  effects, token overlays, particles, sparkle bursts, and static/procedural
  fallbacks when assets are absent.
- `SuppaBattle.Arena` uses `syncBattleEvent` cues to let matching HP/log frames
  advance at the declared impact point while the visual cue continues running.
- `SuppaBattle.Arena` now plans multiple GUI-side `syncBattleEvent` points per
  technique, honors event `detailId` filters, and advances token-driven visual
  attachment state on the matching timeline frame.
- `SuppaBattle.Arena` includes an animation explorer for pack-authored technique
  animations and built-in primitive probes.
- `SuppaBattle.Arena` keeps a self-contained local compatibility pack with
  rules, roster, techniques, assets, and presentation child packs for repeatable
  host playback checks.
- `SuppaBattle.Arena` routes existing presentation `layer` hints through a
  bounded renderer-owned stack for background, between-actor, front-actor,
  scene-overlay, and top-overlay effects, with front/back anchors resolving
  side-aware position and depth.
- Presentation packs can declare persistent `visualAttachments` keyed to
  combatant, side, or field tokens, with strict token/asset validation.
- `SuppaBattle.Arena` exposes combatant, side, and field tokens in battle screen
  state and projects active pack-authored visual attachments from that state.
- `SuppaBattle.Arena` mounts projected persistent visual attachments into the
  renderer-owned layer stack during playback, updates them as token state
  changes, and keeps actor-bound attachments positioned with actor motion.
- Lifecycle transform primitives now cover actor fade, uniform or axis-specific
  scale (`scaleX`/`scaleY`), blink, visual reset, and prepare-entry pose. The
  public sample pack includes generic `faint`, `switch-out`, and `switch-in`
  animations using those primitives.
- Actor visibility and subsurface primitives cover `setActorVisibility`,
  `burrowActor`, and `emergeActor`, including asset-backed surface effects and
  host-side clipping for two-phase airborne or underground choreography.
- Actor sprite playback control now covers `setActorAnimationPaused`, allowing
  pack-authored token feedback to pause or resume a combatant sprite without
  source-specific engine branches.
- `SuppaBattle.Arena` uses pack-authored or generic lifecycle cues for KO,
  switch-out, and switch-in presentation frames.
- Packs can also author generic `fail` and `ko` choreography, with
  `playActorSound` resolving actor-specific sound assets from the selected
  combatant archetype.
- The reference-app scan has been promoted into agnostic presentation
  primitives for `repeat`, `rotateActor`, `tintActor`, `screenTint`, `beam`,
  `arcProjectile`, `arcProjectileBarrage`, `fallingSprites`, and
  `orbitSprites`, actor visibility, actor sprite playback control, and actor
  subsurface movement, with loader coverage, Arena explorer probes, and host
  playback support.
- A local compatibility presentation pack now uses those primitives for beam,
  hazard, weather, falling-impact, orbiting-status, and repeated-movement
  choreography examples.
- Packs can wrap timeline fragments in `featureGate` steps for audio, music,
  animated sprites, particles, camera transforms, expensive effects, and GPU
  effects. Fallback branches are validated like primary branches, and
  `SuppaBattle.Arena` executes the supported branch or degrades with a
  deduplicated warning.
- Packs can author procedural `trail` steps for non-GPU motion streaks and
  feature-gated `shaderEffect` steps for pack-provided Skia shaders. Shader
  effects must keep declarative non-GPU fallback branches; `SuppaBattle.Arena`
  executes both paths and includes local compatibility examples.
- Presentation packs can declare audio categories for music, sound effects, UI,
  ambient, and voice-style playback. Sound steps can carry pack-authored
  `volume` and `delayMs`, assets can opt into categories through
  `audioCategoryId`, and `SuppaBattle.Arena` applies category volume while
  keeping battle music at its configured level during sound effects.
- Presentation packs can declare reusable `assetRoots` and assign assets to
  those roots with `assetRootId`, allowing host-resolved shared or external
  asset folders without copying files into each pack.
- Presentation packs can declare affinity-level visual styles with accent and
  foreground colors, and `SuppaBattle.Arena` uses them to tint technique action
  buttons without encoding source-specific type names in the host.
- `SuppaBattle.Arena` desktop smoke tests now cover local pack asset resolution,
  non-empty battle timelines, and nonblank BattleView/AnimationExplorerView
  rendering through the Avalonia headless renderer.

Remaining:

- `High`: preserve the primitive boundary by separating `target`, `layer`,
  `lifetime`, and `visual` concepts. New primitives should be reusable across
  packs and techniques; source-specific vocabulary, one-off effect names, and
  arbitrary renderer escape hatches stay out of the public engine surface.
- `Medium`: richer adaptive music transitions, crossfades, or stem-style events
  remain host-policy work until a pack needs them.

Host GUI-parity progress in `SuppaBattle.Arena`:

1. `Done in SuppaBattle.Arena`: add a generic battle screen state with active
   combatants, HP, actions, log, outcome, and front/back assets.
2. `Done in SuppaBattle.Arena`: add an async battle session that chooses an
   action, locks controls during playback, and returns presentation steps
   instead of only a final `TurnResult`.
3. `Done in SuppaBattle.Arena`: build a presentation builder from `BattleEvent`
   plus `CalculationTrace` into HP/log/KO/damage steps with static fallbacks.
4. `Done in SuppaBattle.Arena`: make the Avalonia battle scene execute
   pack-authored `PresentationDefinition` primitives instead of only rendering
   the static HP/log timeline.
5. `Done in SuppaBattle.Arena`: add an animation explorer that can play
   technique animations and primitive probes against arbitrary combatant
   previews.
6. `Done in SuppaBattle.Arena`: connect `syncBattleEvent` cues to host HP/log
   frame progression so impact timing is driven by event occurrence, not only by
   frame order.
7. `Done in SuppaBattle.Arena`: split the current single effect canvas into
   bounded generic render layers and route existing `layer` hints/anchors
   through them.
8. `Done in SuppaBattle.Arena`: project combatant, side, and field tokens into
   pack-authored persistent visual attachments and mount/unmount them through
   renderer-owned layers during playback.
9. `Done in SuppaBattle.Arena`: add lifecycle transform primitives and use them
   for faint, knockout, switch-out, and switch-in presentation frames.
10. `Done in SuppaBattle.Arena`: add reference-derived presentation primitives
   for repeat, actor rotation/tint, screen tint, beams, arc projectiles,
   falling sprites, orbiting sprites, actor visibility, and actor subsurface
   movement before richer shader variants.
11. `Done in SuppaBattle.Arena`: broaden GUI-side sync coverage for
   repeated/detail-filtered events and non-HP updates.
12. `Done in SuppaBattle.Arena`: formalize feature flags and fallback policy
   for audio, animated sprites, particles, camera transforms, and expensive
   effects.
13. `Done in SuppaBattle.Arena`: add desktop smoke tests for asset resolution,
   non-empty timelines, and nonblank battle/explorer rendering.
14. `Done in SuppaBattle.Arena`: add trails and shader effect primitives with
   explicit non-GPU fallbacks and feature flags.
15. `Done in SuppaBattle.Arena`: add sound/music asset categories, embedded
   sound timing hooks, and category volume while keeping host music steady
   during effects.
16. `Done in SuppaBattle.Arena`: add asset-root metadata so packs can reference
   shared or host-provided asset folders without copying files.
17. `Next`: revisit adaptive music transitions only when
   private parity or authoring tooling needs a concrete reusable contract.

## Milestone 7: Tooling And Validation

Status: `Partial`

Implemented:

- Strict composed-pack validation reports errors for unresolved techniques,
  affinities, tokens, trait slots, traits, stat refs, and asset ids.
- Authoring validation reports unresolved partial-pack references as warnings
  without making the pack invalid.
- Public tests scan tracked files for private compatibility vocabulary.
- Battle replay manifests capture engine version, ruleset version, content hash,
  optional custom-effect runtime identity, seed, turn choices, and a
  deterministic event-log hash.
- Battle replay runner fixtures execute manifests from a starting state and
  report engine-version, ruleset-version, content-hash, custom-effect-runtime
  identity, and event-log drift.
- Replacements of a defeated active combatant are replay steps of their own
  (`BattleReplayStepKind.Replacement`, `BattleReplayManifest.CaptureReplacement`),
  so hosts can replay whole matches step by step.
- `BattleReplayManifestJson` owns the canonical persisted JSON shape of replay
  manifests and turn choices, so hosts embed it instead of copying it.
- `SuppaBattle.Arena` can load container pack roots with ordered child packs,
  compose them into one session, and resolve presentation assets relative to the
  declaring child pack or its declared asset roots.
- Packs can declare a top-level integer manifest `schemaVersion` (current: `1`,
  defaulting to `1` when omitted) validated separately from pack `version`,
  `RulesetVersion`, and `ContentHash`; unsupported old or future schema versions
  fail at load time and via `unsupported-schema-version` validation.
- Packs can declare `version` plus required or optional dependencies with
  `minVersion`; `ContentPackComposer` orders packs topologically with canonical
  pack-id tie-breaking (so arbitrary load orders compose identically), resolves
  base ruleset policies (`statSchema`, `damageModel`, `statDerivation`,
  `resourceExhaustion`, `switchOutCleanup`) via explicit presence tracking
  (`DeclaredRulesetPolicies`), and supports non-destructive `"mode": "patch"`
  entity overlays for combatants, techniques, tokens, traits, and affinities
  (preserving full replacement by default); validation reports missing,
  outdated, or circular (`dependency-cycle`) dependencies, ambiguous conflicting
  base rulesets (`conflicting-base-ruleset`), malformed patches
  (`malformed-patch`), and dangling patch targets (`missing-patch-target`)
  before play.
- Packs can declare top-level `scripts` (pack-relative files whose contents
  feed `ContentHash` and replay drift detection; packs without scripts keep
  their raw-JSON hash) and bind them through `invokeScript` atoms on
  techniques, traits, and tokens or id-keyed `ruleset.scriptHooks`. Hooks run
  through an `ICustomEffectRuntime` passed to `BattleEngine` /
  `BattleReplayRunner`; both throw when `RulesetDefinition.RequiresCustomEffectRuntime`
  is set and no runtime is passed (`NoOpCustomEffectRuntime` skips scripts on
  purpose). Validation reports
  `unresolved-script-source`, `missing-script`, `invalid-script`, and
  `invalid-script-hook`. `SuppaBattle.Scripting` provides `LuaScriptRuntime`, a
  deterministic sandboxed Lua 5.2 adapter (pure C# LuaCSharp interpreter,
  AOT-compatible) with per-hook instruction and string memory budgets, engine-routed
  `math.random`, stateless per-invocation environments, read-only state
  snapshots, proposal views, and `IBattleOperations` bindings (see
  `docs/SCRIPTING.md`). The public `packs/aether-scripted` reference pack
  (composed over `aether-circuit`) proves long-tail mechanics through Lua hooks:
  a decoy with its own health pool that absorbs hits and blocks opposing
  tokens, reflection of utility techniques through
  `IActionExecutionProposal.RedirectTarget`, and full form copy through
  `IBattleOperations.CopyForm`; its multi-round scripted battle replays through
  `BattleReplayRunner` with zero drift against golden event-log hashes.
- `SuppaBattle.Arena` versions a self-contained local compatibility pack for
  repeatable host-level playback checks.
- `SuppaBattle.Arena` desktop smoke tests cover local pack asset resolution,
  non-empty battle timelines, and nonblank battle/explorer rendering.

Remaining:

- `High`: dedicated private compatibility validation and drift snapshots for
  authored compatibility packs or overlays in ignored local artifacts or a
  separate private repo. Arena's local compatibility pack is a useful host smoke
  target, not the full private suite.
- `Medium`: broken locale coverage.
- `Medium`: schema snapshots and migration versioning.
- `Medium`: pack-author docs with examples for a new combatant, a new technique,
  and a new visual primitive.

## Milestone 8: Private Compatibility Parity

Status: `Planned`

Goal: prove the public engine can model a full, current, production-sized battle
ruleset without public source-specific vocabulary.

Priority order:

1. Maintain private authored compatibility packs or overlays for affinities,
   stat schema, combatants, presets, techniques, resources, traits, items,
   statuses, field/side states, presentation assets, and localization.
   Reference-derived generators may be used for one-off audits, but should not
   be required for normal pack evolution.
2. Run strict composed validation and report every unresolved reference or
   unsupported mechanic as a concrete gap.
3. Build a private parity suite with representative battle transcripts: resource
   exhaustion, status blocking/reflection, hazards, screens, weather/terrain,
   switch/faint replacement, continuations, held items, passives, multi-hit, and
   high-fidelity presentation cues.
4. Promote only reusable gaps into public roadmap work. Keep catalog-specific
   names, assets, generated snapshots, and exact compatibility data private.

Exit criteria:

- A private authored or composed compatibility pack can represent the current
  battle catalog without handwritten engine branches or generator-only hidden
  transforms.
- Known deviations are either public reusable primitives to implement or private
  source-data/authoring gaps documented alongside the pack.
- Battle replay manifests can reproduce representative parity fixtures.

## Host Progression And Campaign Layers

Status: `Out of Core`

These systems are important for complete games, but they are not battle-kernel
requirements:

- Tower or adventure maps, floors, steps, retries, shops, recruitment, economy,
  persistence, and training loops.
- Mastery-like progression, potential ranks, contribution tracking, reward
  notifications, and balance telemetry.
- Host UI flows for roster picking, move configuration, reward screens, and
  responsive layouts.

Recommended modeling:

1. Store progression state in the host app or a host-specific pack layer.
2. Compile progression into battle inputs: effective stats, levels, selected
   techniques, unlocked technique pools, traits/items, resources, random seed
   policy, and presentation metadata.
3. Execute the battle through SuppaBattle.Core without campaign concepts.
4. Consume a battle summary to update progression: participants, winner,
   defeated combatants, resources, rewards, retries, training checkpoints, and
   telemetry.
5. Keep optional visual flair, such as mastery rank badges or aura metadata, in
   presentation metadata consumed by the host renderer rather than in combat
   calculations.

## Open Questions

- Whether UI text/message localization should be part of content packs or a
  separate localization pack.
- Whether unresolved references should be warnings by default and errors only in
  strict composed validation.
- Which adaptive music transition model belongs in the public presentation
  contract versus host-specific playback policy.
- How much of the host progression/battle-summary contract belongs in a shared
  package versus each host application.
