# Versioning

This document is the durable reference for versioning-related behavior in
Spritefury. Agents should read it before changing pack loading, pack
composition, validation, replay manifests, schema evolution, pack tooling, or
generated pack output.

## Versioning Surfaces

| Surface | Status | Owner | Purpose |
|---|---|---|---|
| Pack `version` | Done | Pack metadata | Declares the semantic version of one content pack. |
| Pack `dependencies` | Done | Pack metadata | Declares required or optional pack-level compatibility requirements. |
| `ContentHash` | Done | Loader/composer | Deterministic content identity for drift detection. |
| Replay `EngineVersion` | Done | Core runtime | Records the runtime implementation version used by a replay manifest. |
| Replay `RulesetVersion` | Done | Host/caller | Records caller-owned ruleset identity for replay manifests. |
| Replay `CustomEffectRuntimeIdentity` | Done | Script runtime adapter | Records the identity (implementation, version and behaviour-relevant options) of the custom-effect runtime that played a scripted battle. |
| Pack manifest `schemaVersion` | Done | Content contract | Identifies the `pack.json` manifest format generation (`1`); separate from pack `version`, `RulesetVersion`, and `ContentHash`. |
| Schema snapshots and migrations | Planned | Tooling | Will support migration/version audits for authored packs across future schema generations. |

Do not collapse these concepts into one field. They answer different questions.

## Pack Version Metadata

Packs may declare a top-level `version`:

```json
{
  "id": "roster-pack",
  "version": "1.2.0"
}
```

Rules:

- The loader exposes this as `ContentPackDefinition.Version`.
- If `version` is omitted, the loader uses `0.0.0`.
- Prefer SemVer-like values such as `1.2.0`.
- Version comparison first uses `System.Version`; if parsing fails, validation
  falls back to ordinal case-insensitive string comparison. Avoid non-SemVer
  values unless a future contract explicitly requires them.
- Pack `version` is pack compatibility metadata. It is not a NuGet package
  version, app version, replay ruleset version, or content hash.

## Pack Dependencies

Packs may declare top-level dependencies:

```json
{
  "id": "roster-pack",
  "version": "1.2.0",
  "dependencies": [
    { "id": "rules-core", "minVersion": "1.1.0" },
    { "id": "optional-audio", "minVersion": "2.0.0", "optional": true }
  ]
}
```

Fields:

| Field | Required | Meaning |
|---|---:|---|
| `id` | Yes | Required pack id. |
| `minVersion` | No | Minimum acceptable `version` for the required pack. |
| `optional` | No | If `true`, a missing dependency is allowed. Defaults to `false`. |

Validation behavior:

- `ContentPackValidator.ValidateAuthoring(pack)` reports missing required
  dependencies as warnings, because a single partial pack may be authored before
  its dependency pack is present.
- `ContentPackValidator.ValidateStrict(pack)` reports missing required
  dependencies as errors for that validation set.
- `ContentPackValidator.ValidateStrict(packA, packB, ...)` validates references
  and dependency metadata across the provided pack set.
- `ContentPackValidator.ValidateDependencyMetadata(packA, packB, ...)` validates
  only dependency metadata (missing/outdated dependencies and circular
  dependencies) across source packs. Hosts use this when partial packs are
  composed first and strict graph validation runs on the composed output.
- `ContentPackValidator.ValidateComposition(packA, packB, ...)` validates
  source-pack dependency metadata, ambiguous base-ruleset policy conflicts, and
  entity patch structure/targets across partial source packs before composition.
- `ContentPackComposer.Compose(...)` deterministically orders source packs
  topologically from `dependencies` (including present optional dependencies),
  breaking ties among ready packs canonically by pack id (`OrdinalIgnoreCase`,
  then `Ordinal`, then original input index for duplicate ids). It resolves base
  ruleset policies (`statSchema`, `damageModel`, `statDerivation`,
  `resourceExhaustion`, `switchOutCleanup`) by explicit presence, applies
  declarative `"mode": "patch"` entity patches (for affinities, tokens, traits,
  techniques, and combatants) in topological order while preserving any
  unapplied patches on the composed pack, and throws
  `ContentValidationException` on dependency cycles.
  Because ready-pack ties break by canonical pack id, any permutation of an
  acyclic pack set with unique pack ids—including fan-out siblings and
  multi-root layouts—produces the exact same composed ruleset, presentation, and
  `ContentHash`. Packs that must override or patch another pack whose id sorts
  later must declare a dependency on it. Composed packs also carry forward
  unresolved external dependencies (retaining the strictest `minVersion` and
  treating required as stricter than optional) so staged bundles preserve their
  ordering relative to base packs composed later.
- `ContentPackComposer.OrderForComposition(sources, packSelector)` returns
  arbitrary host-side sources in exactly the order `Compose` applies their packs
  (same implementation, throwing `ContentValidationException` on cycles), and
  `TryOrderForComposition(...)` returns `false` instead of throwing. Hosts that
  resolve pack-relative files (assets, host catalogs) must use it so a later
  source overrides an earlier one with the same precedence as the composed
  content and `ContentHash`.
- `ContentPackComposer.ComposeStrict(...)` runs
  `ValidateComposition(packs)` before composing (rejecting missing/outdated
  dependencies, dependency cycles, ambiguous base-ruleset conflicts, and
  malformed or dangling entity patches) and runs `ValidateStrict(composed)` on
  the merged output.
- Optional dependencies may be absent. If an optional dependency is present and
  has a `minVersion`, the present pack still has to satisfy that minimum, and
  it participates in topological ordering and cycle detection.

Validation issue codes:

| Code | Severity in strict mode | Meaning |
|---|---|---|
| `unsupported-schema-version` | Error | A pack declares a manifest `schemaVersion` outside the supported range (`1..1`) in strict, authoring, or composition validation. |
| `missing-dependency` | Error | A required dependency id is not present in the validation set. |
| `outdated-dependency` | Error | A dependency is present but below `minVersion`. |
| `dependency-cycle` | Error | Two or more packs (or a pack referencing itself) form a circular dependency chain. |
| `conflicting-base-ruleset` | Error | Multiple unrelated packs declare conflicting values for the same base ruleset policy (`statSchema`, `damageModel`, `statDerivation`, `resourceExhaustion`, or `switchOutCleanup`) without a dependency ordering. |
| `malformed-patch` | Error | An entity patch (`"mode": "patch"`) declares no operations, blank ids/keys, conflicting replace + incremental ops, conflicting add + remove of the same id/key, or duplicate/conflicting preset patch ids (error in both authoring and strict modes). |
| `unresolved-script-source` | Error | A declared script's source could not be resolved (missing file, no resolver supplied to `LoadJson`, or a programmatic `PackScriptDefinition` with `null` source). Not downgraded in authoring mode. |
| `missing-script` | Error | An `invokeScript` atom or ruleset script hook references a script id not declared by any pack in the validation set (downgraded to a warning in `ValidateAuthoring`). |
| `invalid-script` | Error | A programmatically built pack declares a blank or duplicate (case-insensitive) script id or a blank script path. |
| `invalid-script-hook` | Error | An `invokeScript` atom has a blank `scriptId`/`hook` or unknown stage, or a non-`invokeScript` atom carries script fields. |
| `missing-patch-target` | Error | An entity patch (or combatant `patchPresets` entry) targets an entity or preset id not defined by any preceding pack in topological order (downgraded to a warning in single-pack `ValidateAuthoring`). |

Paths use dependency ids, base ruleset policy names, or patched entity paths, for example:

```text
dependencies.rules-core
dependencies.rules-core.minVersion
ruleset.damageModel
ruleset.combatants.volt-runner
ruleset.combatants.volt-runner.patchPresets.skirmisher
```

## Entity Patches (`"mode": "patch"`)

Entries in `ruleset.affinities`, `ruleset.tokens`, `ruleset.traits`,
`ruleset.techniques`, and `ruleset.combatants` default to full replacement
(`"mode": "replace"` or omitted `"mode"`). Setting `"mode": "patch"` (enum
values are parsed case-insensitively like other pack enums, while JSON property
names are strictly case-sensitive) patches an existing entity defined by a
preceding pack in topological order without duplicating the full entity:

- **Scalar fields** (`displayName`, `scope`, `slotId`, `categoryId`, `power`,
  `accuracy`, `priority`, `resourceCost`, `targeting`, `checkAffinityImmunity`,
  `bypassAccuracyCheck`, `tickWhileBenched`, `clearOnSwitchOut`, preset
  `displayName`) override when present and are preserved when omitted.
- **Nullable scalar fields** (`affinityId`, `baseResource`, `portraitAssetId`,
  token `maxStacks` / `exclusiveTag`, and preset `statProfileId` / `level`)
  accept explicit `null` to clear the value on the base entity.
- **Map fields** (`displayNames`, `descriptions`, `traitsBySlot`, `stats`,
  `baseStats`, `affinityOverrides`, `properties`, `aiHints.weights`, and preset
  `individualValues` / `effortValues` / `traitsBySlot`) merge key-by-key
  case-insensitively. Keys can be removed with `removeDisplayNames`,
  `removeDescriptions`, `removeTraitsBySlot`, `removeStats`, `removeBaseStats`,
  `removeAffinityOverrides`, `removeProperties`, `aiHints.removeWeights`,
  `removeIndividualValues`, and `removeEffortValues` (plus `removeTraitsBySlot`
  inside `patchPresets`).
  Maps are always merged rather than wholly replaced.
- **List fields** (`tags`, `affinityIds`, `techniqueIds`, `techniquePoolIds`,
  `aiHints.roles`, and preset `techniqueIds`) support incremental `add<Field>` /
  `remove<Field>` (removing matches case-insensitively, then appending new items
  without duplicates) or full list replacement via `<field>` (mutually exclusive
  with incremental operations in the same patch).
- **Effect lists** (`effects` on techniques, tokens, and traits) support
  non-destructive append via `addEffects` or full replacement via `effects`
  (mutually exclusive in the same patch).
- **Combatant presets** support full replacement via `presets` or incremental
  operations applied in fixed order: `removePresetIds` -> `patchPresets`
  (in-place field/technique/stat-map patching by preset `id`) -> `addPresets`
  (upsert by preset `id`). A preset added by `addPresets` in the same patch
  cannot also be targeted by `patchPresets` or `removePresetIds`.
- **Implicit combatant defaults**: when a base combatant omits `techniquePoolIds`
  or `baseStats`, explicit-vs-implicit presence is tracked via declared metadata
  (`CombatantArchetypeDefinition.HasExplicitBaseStats` /
  `HasExplicitTechniquePoolIds`) rather than reference identity, and those
  fields stay derived from `techniqueIds` and `stats` across both flat and
  staged compositions: incremental `addTechniquePoolIds` /
  `removeTechniquePoolIds` or `baseStats` patches are applied as deltas on top
  of the composed `techniqueIds` / `stats`, so independent loadout/pool or
  `stats`/`baseStats` overlays compose identically regardless of pack-id
  ordering or staging boundaries. Composed packs carry forward any deferred
  `baseStats` and `techniquePoolIds` deltas in memory alongside the materialized
  combatant values so intermediate composed packs remain directly playable while
  later composition stages continue replaying those deltas until an explicit
  full `techniquePoolIds` replacement decouples the pool or a full combatant
  replacement resets the combatant. Because this deferred-delta metadata is
  in-memory composition state (not part of the JSON format or `ContentHash`),
  packs reconstructed outside `ContentPackComposer` or cloned with a replaced
  `Ruleset` fall back to `HasExplicitBaseStats` /
  `HasExplicitTechniquePoolIds`.

## Host Loading

`Spritefury.Arena` discovers source packs, composes them, and validates two
things:

1. Source-pack dependency metadata with
   `ContentPackValidator.ValidateDependencyMetadata(sourcePacks)`.
2. The composed pack graph with `ContentPackValidator.ValidateStrict(composed)`.

Agents must preserve this split. Validating only the composed pack loses
source-pack dependency metadata for internally satisfied dependencies and
`minVersion` checks because composed packs carry forward only unresolved
external dependencies (so `ValidateStrict(composed)` can still report
`missing-dependency` for absent external packs, but does not re-check internal
child-pack dependency versions).

## Content Hashes

`ContentHash` is deterministic identity, not a semantic version.

- `ContentPackLoader` computes a pack hash from the raw JSON text.
- `ContentPackComposer` computes a composed hash from the composed id and
  canonically topologically ordered source pack hashes (so composed hashes are
  invariant across arbitrary directory enumeration orders).
- Packs that declare `scripts` (see below) hash a canonical document holding the
  raw-JSON hash plus each script's id, normalized path, and source hash
  (`null` when unresolved), ordered by script id. Packs without scripts, or with
  an empty `scripts` array, keep the plain raw-JSON hash, so existing hashes are
  unchanged.
- Changing pack metadata, including `version` or `dependencies`, changes the
  loaded pack hash because the raw JSON changed. Editing the decoded text of a
  declared script file (including line endings) changes the loaded hash and
  therefore the composed hash, so `BattleReplayRunner` reports `ContentHash`
  drift.
- Do not hand-author or manually bump `ContentHash`.
- Use `ContentHash` for replay drift and content identity checks, not for
  compatibility ranges.

## Pack Scripts

Packs may declare script files for optional custom effect hooks:

```json
{
  "id": "scripted-pack",
  "scripts": [ { "id": "decoy", "path": "scripts/decoy.lua" } ]
}
```

Rules:

- Each entry accepts only `id` and `path`. Ids are trimmed, case-insensitive,
  and unique within a pack. Paths must be lexically relative to the pack
  directory: rooted paths, drive letters/URI schemes (`:`), `..` segments, empty
  segments, and segments with leading/trailing whitespace are rejected at load.
  Containment is checked on the declared path only; symbolic links are not
  resolved. Script text is hashed as decoded text re-encoded as UTF-8, so a
  byte-order mark or a re-encoding that keeps the same text does not change the
  hash. Paths are normalized to `/` separators
  without `.` segments.
- `ContentPackLoader.LoadFile` / `LoadDirectory` read scripts relative to the
  manifest. `LoadJson(json, scriptSourceResolver)` passes each normalized path to
  a host resolver. `LoadJson(json)` leaves sources unresolved. Unresolved sources
  load as `PackScriptDefinition.Source == null` and are reported by
  `unresolved-script-source`.
- Composition unions scripts across source packs; a later pack in topological
  order replaces a script with the same id. Composed scripts are ordered by id
  so flat and staged compositions match. The composed `ContentHash` keeps its
  existing derivation from source-pack hashes, which already cover script
  contents.
- `invokeScript` atoms accept `scriptId`, `hook`, and optional `stage`
  (`standard` or `scopeModifier`); other atom kinds reject those properties at
  load. Ruleset `scriptHooks` run every time an on-field phase resolves (an
  `endRound` hook runs once per active living combatant's pass, like field
  tokens) and on `onTokenExpired`, but not in the off-field `endRound` pass.
- The script language and sandbox are owned by the optional
  `ICustomEffectRuntime` adapter supplied by the host; Core never executes
  script text. Replays of scripted battles must pass an equivalent runtime
  to `BattleReplayRunner.Run`; it throws when the ruleset requires a runtime
  (`RulesetDefinition.RequiresCustomEffectRuntime`) and none is passed, and
  `NoOpCustomEffectRuntime.Instance` replays without scripts on purpose (the
  event-log hash then drifts). The bundled Lua adapter
  (`Spritefury.Scripting.LuaScriptRuntime`, see `SCRIPTING.md`) keeps no state
  between invocations, so one instance can be reused across battles and
  replays. Its options are part of replay behavior, so its
  `ICustomEffectRuntime.Identity` records them (see Replay Identity).

## Replay Identity

Replay manifests record:

- `EngineVersion`: resolved from the runtime assembly unless explicitly supplied.
- `RulesetVersion`: supplied by the caller/host.
- `ContentHash`: supplied by the caller/host from the loaded or composed content.
- `CustomEffectRuntimeIdentity`: `ICustomEffectRuntime.Identity` of the runtime
  passed to `BattleReplayManifest.Capture(..., customEffectRuntime)`, or `null`
  when no runtime is passed (unscripted battles keep unchanged manifests).
- Seed, choices, and event-log hash.
- `StepKind`: the engine call the manifest replays. `Round` (the default, so
  manifests built before step kinds existed stay rounds) replays
  `BattleEngine.ExecuteRound`; `Replacement`, captured with
  `BattleReplayManifest.CaptureReplacement`, replays
  `BattleEngine.ReplaceDefeatedActiveCombatant` from a single
  `TurnChoice.Switch(outgoing, incoming)` choice whose outgoing combatant (matched
  trimmed and case-insensitively, like other optional combatant lookups) must be
  its side's active. A replacement draws from its own seeded random source and
  can run `SwitchIn` effects and script hooks, so it is a replay step of its own.
  Malformed replacement manifests (not exactly one switch with an incoming id,
  unknown or inactive outgoing combatant) and undefined step kinds throw
  `InvalidOperationException` instead of reporting drift. Each manifest replays
  one step from the state passed to the runner; chaining steps into a whole
  match (and any host-owned state changes between them) is the host's job.
  `BattleEngine.StartBattle` has no step kind: it takes no choices, so a host
  that uses it runs it again from its own recorded configuration and seed.

`BattleReplayRunner` reports each differing value as its own
`BattleReplayMismatchKind`, in this order: `EngineVersion`, `RulesetVersion`,
`ContentHash`, `CustomEffectRuntime`, `EventLogHash`. `CustomEffectRuntime`
compares the manifest identity with the replay runtime's identity (`null`
without a runtime) ordinally; it was appended to the enum, so existing ordinals
are unchanged, and it is the only kind whose `Expected`/`Actual` may be `null`.

Runtime identity rules:

- The identity is an opaque string owned by the runtime adapter. It covers the
  adapter implementation and version and every option that can change hook
  behavior. Script sources are not part of it: `ContentHash` already covers them.
- `ICustomEffectRuntime.Identity` defaults to `null` (unidentified). Such a
  runtime records no identity, so runtime drift between two unidentified
  runtimes surfaces only through `EventLogHash`.
- `NoOpCustomEffectRuntime` reports `no-op`, so replaying a scripted manifest
  without its scripts shows `CustomEffectRuntime` drift next to `EventLogHash`.
- `LuaScriptRuntime` reports
  `suppabattle-lua/<Spritefury.Scripting informational version>;luacsharp/<LuaCSharp version>;instructionBudget=<n>;maxCallDepth=<n>;maxStringLength=<n>;memoryBudget=<n>`
  (invariant culture). The adapter version is resolved like `EngineVersion`
  (assembly informational version, which includes the source revision when the
  build embeds it), so rebuilding at a new commit reports `CustomEffectRuntime`
  drift next to `EngineVersion` drift. The `suppabattle-lua` prefix is an
  opaque replay identifier that predates the rename to Spritefury and stays
  unchanged so the rename itself is not drift. A new option that can change hook
  behavior must be added to this canonical form.
- A manifest captured without an identity and replayed with an identified
  runtime reports `CustomEffectRuntime` drift (`Expected` is `null`): the
  recording runtime is unknown. Hosts pass the same runtime to the engine and to
  `Capture`.

Important boundaries:

- `RulesetVersion` is not automatically derived from pack `version`.
- Pack `version` can help a host choose or report pack compatibility, but replay
  drift still depends on `EngineVersion`, `RulesetVersion`, `ContentHash`, and
  event-log hash.
- If a host chooses to map pack versions into `RulesetVersion`, that mapping is
  host policy and must be documented in the host, not hidden in Core.

### Persisted Manifest Shape

`BattleReplayManifestJson` owns the canonical JSON shape of a
`BattleReplayManifest` and its `TurnChoice` list. Hosts that save replays embed
it (`Write`/`Read`) instead of copying the shape:

```json
{"stepKind":"round","engineVersion":"…","rulesetVersion":"…","contentHash":"…",
 "customEffectRuntimeIdentity":null,"seed":9,
 "choices":[{"kind":"useTechnique","userId":"…","techniqueId":"…","targetId":"…",
             "incomingCombatantId":null,"targetSideId":null}],
 "eventLogHash":"…"}
```

- Enumerations are written by camelCase name, never by ordinal; the property
  order is fixed, so a manifest always produces the same text.
- Writing rejects null parts, ill-formed UTF-16 strings and undefined
  enumeration values; reading is strict (wrong value kinds, ill-formed
  strings, integers outside 32 bits, unknown, repeated or missing properties
  and unknown enumeration names throw `InvalidDataException` naming the JSON
  path).
- The shape carries no version of its own: a host that embeds it versions its
  enclosing document.

Evolution rules:

- A property added to `BattleReplayManifest` or `TurnChoice` joins the shape in
  the same change. It is always written and read as optional, its absence
  meaning the value that reproduces manifests written before it existed (as the
  `Round` default of `StepKind` does). Documents saved before the property
  existed therefore stay readable; older engines reject documents that carry it.
- A new `TurnChoiceKind` or `BattleReplayStepKind` value gets its own camelCase
  name in the same change.
- Renaming, removing or changing the meaning of a property or enumeration name
  breaks the shape and needs a versioned reader, so hosts can keep reading the
  documents they already saved.
- Guard tests round-trip a manifest and a choice whose public properties all
  differ from those of a minimal instance (so a new property, whatever its
  initial value, must be set in the sample), and every defined enumeration
  value, so a property or value the shape misses fails the engine tests.

## Schema Versioning

Packs may declare a top-level integer `schemaVersion` identifying the `pack.json`
manifest format generation:

```json
{
  "id": "roster-pack",
  "schemaVersion": 1,
  "version": "1.2.0"
}
```

Rules:

- `ContentPackDefinition.MinimumSupportedSchemaVersion` and
  `ContentPackDefinition.CurrentSchemaVersion` are currently `1`.
- The loader exposes this as `ContentPackDefinition.SchemaVersion`.
- If `schemaVersion` is omitted, `ContentPackLoader.LoadJson` defaults to
  `ContentPackDefinition.CurrentSchemaVersion` (`1`) so existing packs and their
  `ContentHash` remain unchanged.
- `schemaVersion` is checked before `ruleset` and `presentation` are parsed, so
  manifests declaring an unsupported future generation fail immediately with a
  clear `ContentValidationException` rather than secondary shape errors.
- Explicit `null`, non-integer JSON values, versions below
  `MinimumSupportedSchemaVersion` (`< 1`), and unsupported future versions
  (`> CurrentSchemaVersion`) are rejected by `ContentPackLoader.LoadJson`.
- `ContentPackLoader.CheckSchemaVersion(json)` applies the same rules without
  loading the pack and without throwing: it returns a `PackSchemaVersionCheck`
  whose `Status` is `Supported`, `Unreadable` (not a JSON object; loading
  reports the real error), `NotAnInteger`, `BelowMinimum`, or `AboveMaximum`,
  and whose `ToValidationIssue()` yields the `unsupported-schema-version` error
  (path `schemaVersion`, same message `LoadJson` throws). Hosts use it to report
  and skip unsupported manifests instead of re-implementing the range.
- For programmatically constructed `ContentPackDefinition` instances,
  `ContentPackValidator.ValidateStrict`, `ValidateAuthoring`, and
  `ValidateComposition` report `unsupported-schema-version` errors at path
  `schemaVersion`, and `ContentPackComposer.Compose` / `ComposeStrict` reject
  packs with unsupported schema versions.
- `schemaVersion` is strictly separate from pack `version` (semantic content
  version), `ContentHash` (deterministic raw/composed content hash), and replay
  `EngineVersion` / `RulesetVersion`. Adding `"schemaVersion": 1` to raw JSON
  changes that file's `ContentHash` only because the raw JSON bytes changed.
- Schema snapshots and multi-generation migration rules are still planned. When
  a breaking format generation (`schemaVersion: 2`) or migration tooling is
  introduced, agents must update all of these in the same change:

  - Loader and validator behavior.
  - Public tests for old/current/future schema behavior.
  - `docs/VERSIONING.md`.
  - `docs/ROADMAP.md`.
  - `docs/ENGINE_FEATURE_REGISTRY.md`.
  - Pack-author examples or tooling docs that mention the JSON shape.

Do not add silent compatibility shims across breaking schema generations unless
the roadmap or user explicitly requires them. For controlled pack formats,
prefer an explicit schema version bump and strict contract over silent
compatibility paths.

## Public API Compatibility (pre-1.0)

The engine is consumed as source (Git submodule), not as a binary package.
Until a 1.0 release, binary-breaking changes to public constructors, method
signatures (including new optional parameters), records, and interfaces are
acceptable when callers keep compiling or are updated in the same change.
Reviewers should not flag such changes as defects. Behavioral contracts still
apply: replay parity, `ContentHash` stability for unchanged packs, and pack JSON
compatibility follow the rules in this document.

## Submodules and Publication

In `Spritefury.Arena`, the engine and private pack collection are versioned by
Git submodule SHA:

- `external/Spritefury`: public engine source.
- `packs`: private local pack collection.

When work changes a submodule and the Arena superproject:

1. Commit and publish the changed submodule first.
2. Then commit and publish the Arena superproject pointer.
3. Verify remote alignment before calling the publication complete.

This is repository versioning, not pack metadata. Do not try to represent Git
submodule state with pack `version`.

## Agent Checklist

When changing version-related behavior:

- Add or update tests before production code.
- Keep pack version metadata, content hashes, replay identity, and schema
  versioning separate.
- Update `docs/VERSIONING.md` whenever any versioning rule changes.
- Update `docs/ROADMAP.md` and `docs/ENGINE_FEATURE_REGISTRY.md` when status
  changes from planned to implemented.
- For Arena host changes, make sure source-pack dependency validation remains
  visible in `LoadedPackSession.ValidationIssues`.
- Run the relevant serial validation commands before finishing:

```bash
dotnet test external/Spritefury/Spritefury.slnx --no-restore -m:1
dotnet test Spritefury.Arena.slnx --no-restore -m:1
dotnet format external/Spritefury/Spritefury.slnx --verify-no-changes --no-restore
dotnet format Spritefury.Arena.slnx --verify-no-changes --no-restore
git diff --check
```
