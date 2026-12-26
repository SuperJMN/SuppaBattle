# SuppaBattle

SuppaBattle is a ruleset-agnostic turn battle runtime. Its public API avoids
reference-game-specific terms and models combat through content-defined
combatants, affinities, techniques, traits, state tokens, formulas, guards,
phases, and presentation assets.

## Projects

- `SuppaBattle.Core`: deterministic turn runtime, battle state, effect atoms,
  formulas, guards, calculation traces, battle events, and replay manifests.
- `SuppaBattle.Content`: JSON content-pack loader, pack composition, strict
  composed-pack validation, and stable content hashing.
- `SuppaBattle.Presentation`: declarative animation and asset definitions.
- `SuppaBattle.Scripting`: optional deterministic, sandboxed Lua runtime
  (`LuaScriptRuntime`) for pack-declared script hooks.
- `SuppaBattle.Tests`: acceptance tests for the public content surface.

## Documentation

- [Engine Feature Registry](docs/ENGINE_FEATURE_REGISTRY.md): living status of
  mechanics, pack model, presentation primitives, validation, and decisions.
- [Roadmap](docs/ROADMAP.md): milestone plan for a generic engine that can load
  complex original packs and private compatibility packs.
- [Mechanics Matrix](docs/MECHANICS_MATRIX.md): reusable primitive coverage.
- [Technique Matrix](docs/TECHNIQUE_MATRIX.md): durable public technique matrix
  for the original reference pack.
- [Decision Log](docs/DECISIONS.md): durable compatibility and design decisions.
- [Versioning](docs/VERSIONING.md): pack versions, dependencies, content hashes,
  replay identity, schema-versioning status, and agent checklist.
- [Lua Script Hooks](docs/SCRIPTING.md): sandbox, limits, and the `ctx` API of
  the optional Lua script runtime.

## Pluggable Packs

Packs are folders with a `pack.json` entrypoint:

```text
packs/aether-circuit/
  pack.json
  combatants/...       # optional host-resolved assets
  effects/...          # optional host-resolved assets
```

The loader supports both `ContentPackLoader.LoadFile(path)` and
`ContentPackLoader.LoadDirectory(directory)`. Packs may be partial: rules,
techniques, combatant archetypes, localization, animations, and assets can be
loaded separately and merged with `ContentPackComposer`. Overlay packs can also
declare `"mode": "patch"` on entries in `ruleset.combatants`,
`ruleset.techniques`, `ruleset.tokens`, `ruleset.traits`, and
`ruleset.affinities` to patch existing entities non-destructively instead of
replacing them; see [Versioning](docs/VERSIONING.md) for the patch keys,
ordering rules, and validation codes.

Combatant archetypes use `techniqueIds` for their active/default loadout and
`techniquePoolIds` for the full legal pool. References are soft at pack-load
time, so a roster pack may reference techniques that will arrive in another pack.
During authoring, hosts can call `ContentPackValidator.ValidateAuthoring` to
surface unresolved technique, affinity, token, trait, stat, or asset references
as warnings while partial packs are still being assembled. After composition,
hosts can call `ContentPackValidator.ValidateStrict` or
`ContentPackComposer.ComposeStrict` to reject those unresolved references.

`packs/aether-circuit/pack.json` is the public reference pack. It defines
original combatants and representative mechanics such as guarding, conditional
priority, entry hazards, charge/release attacks, relay transfer, multi-hit,
critical boost, and self-defeat attacks. Every combatant carries an `innate`
trait defined in the pack (without effects for now), so the pack, and the
`packs/aether-scripted` pack composed over it, pass `ValidateStrict` and
`ComposeStrict`.

Private/local compatibility outputs belong in ignored pack folders and must not
be published with the engine.

## Current DSL Surface

The current implementation supports:

- data-defined affinity charts, per-technique affinity overrides, and damage
  models;
- accuracy checks with per-technique bypass flags and no-effect messages for
  zero-affinity damage;
- arbitrary trait slots and state tokens scoped to combatant, side, field, or
  battle;
- content-defined trait slot declarations for categories such as passives,
  equipment, and innate traits, with strict slot/assignment validation;
- localized display names through `displayNames` and technique text through
  `descriptions`;
- optional technique `aiHints` with generic strategy roles and weights for
  host-owned AI;
- partial packs and composed packs;
- default active techniques plus broader technique pools;
- technique `baseResource` and `resourceCost` with runtime consumption;
- ruleset-level resource exhaustion fallback when every active technique is
  empty;
- typed combatant level/default stats, base stats, presets, stat-profile aliases,
  and effort values;
- content-defined stat profiles (with localized `displayNames`) and stat
  derivation for preset combatant creation from base stats, level, individual
  values, effort values, and preset `traitsBySlot` overrides;
- authoring validation that reports unresolved partial-pack references as
  warnings while preserving strict composed-pack errors;
- guarded atoms for action failure, token application, direct damage, healing,
  tagged token-application blocking, self defeat, active-switching, transferable
  tokens, continuations, multi-hit, critical stage changes, stat stage changes,
  temporary accuracy changes, and health-floor survival;
- generic technique locks for content-defined commitment items or effects;
- bounded stat stages that affect damage stats, action ordering, accuracy, and
  evasion;
- source-owner scoped status tokens for residual damage, damage modifiers,
  action-stat modifiers, action blocking, and token clearing;
- trait effects across switch-in, switch-out, before-accuracy, after-hit,
  modify-damage, plan-priority, after-action, and end-round phases;
- trait guards for low-health/full-health fractions, tokens newly applied during
  the current action, actor/active trait tags, and stat-stage changes;
- volatile-condition tokens including token-origin healing and switch-action
  guards;
- field weather-style tokens for damage modifiers, residuals, affinity-tag
  immunities, replacement, dependent trait effects, and temporary accuracy
  modifiers;
- field terrain-style tokens with grounded and airborne guards;
- side tokens for screen-style incoming damage modifiers, layered switch-in
  hazards, and clear-token removal effects;
- guarded formulas for constants, max health, token stacks, division, powers,
  max, and damage dealt during the current action;
- battle replay manifests that record engine/ruleset/content identity, seed,
  turn choices, and a deterministic event-log hash;
- replay runner verification that re-executes manifests and reports metadata or
  event-log drift;
- pack manifest `schemaVersion` (current: `1`), pack `version`, and dependency
  metadata with validation for unsupported schema versions and missing,
  outdated, or circular required packs;
- presentation JSON with asset roots, main-menu and battle theme asset ids,
  sequence, parallel, sound, projectile, flash, sprite-frame, animated-sprite,
  battle-event sync, camera-shake, camera-zoom, token-overlay, and
  particle-emission steps, plus standard actor/layout anchors.

Core never executes script text. Packs may opt into script hooks that run
through a host-supplied `ICustomEffectRuntime`, such as the sandboxed Lua
runtime in `SuppaBattle.Scripting`. A ruleset with script bindings sets
`RulesetDefinition.RequiresCustomEffectRuntime`, and `BattleEngine` refuses to
run it without a runtime; pass `NoOpCustomEffectRuntime.Instance` to skip
scripts on purpose. Mechanics that need new behavior should
still prefer new native atoms or guard/formula primitives.

## Validation

Run:

```bash
dotnet test SuppaBattle.slnx -m:1
```

The public tests intentionally use original names from `aether-circuit` and
small fictitious test fixtures. Private compatibility packs may exist locally,
but their names, assets, data, generators, and snapshots are not part of this
project's public surface.

## License

SuppaBattle is available under the [MIT license](LICENSE).
