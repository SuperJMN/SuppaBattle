# Versioning

This document is the durable reference for versioning-related behavior in
SuppaBattle. Agents should read it before changing pack loading, pack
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
| Pack manifest schema version | Planned | Content contract | Will identify JSON schema/format generations once migration tooling exists. |
| Schema snapshots and migrations | Planned | Tooling | Will support migration/version audits for authored packs. |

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
- `ContentPackValidator.ValidateComposition(packA, packB, ...)` validates both
  source-pack dependency metadata and ambiguous base-ruleset policy conflicts
  across partial source packs before composition.
- `ContentPackComposer.Compose(...)` deterministically orders source packs
  topologically from `dependencies` (including present optional dependencies),
  breaking ties among ready packs canonically by pack id (`OrdinalIgnoreCase`,
  then `Ordinal`, then original input index for duplicate ids). It resolves base
  ruleset policies (`statSchema`, `damageModel`, `statDerivation`,
  `resourceExhaustion`, `switchOutCleanup`) by explicit presence and throws
  `ContentValidationException` on dependency cycles.
  Because ready-pack ties break by canonical pack id, any permutation of an
  acyclic pack set with unique pack ids—including fan-out siblings and
  multi-root layouts—produces the exact same composed ruleset, presentation, and
  `ContentHash`. Packs that must override another pack whose id sorts later must
  declare a dependency on it.
- `ContentPackComposer.ComposeStrict(...)` runs
  `ValidateComposition(packs)` before composing (rejecting missing/outdated
  dependencies, dependency cycles, and ambiguous base-ruleset conflicts) and
  runs `ValidateStrict(composed)` on the merged output.
- Optional dependencies may be absent. If an optional dependency is present and
  has a `minVersion`, the present pack still has to satisfy that minimum, and
  it participates in topological ordering and cycle detection.

Validation issue codes:

| Code | Severity in strict mode | Meaning |
|---|---|---|
| `missing-dependency` | Error | A required dependency id is not present in the validation set. |
| `outdated-dependency` | Error | A dependency is present but below `minVersion`. |
| `dependency-cycle` | Error | Two or more packs (or a pack referencing itself) form a circular dependency chain. |
| `conflicting-base-ruleset` | Error | Multiple unrelated packs declare conflicting values for the same base ruleset policy (`statSchema`, `damageModel`, `statDerivation`, `resourceExhaustion`, or `switchOutCleanup`) without a dependency ordering. |

Paths use dependency ids or base ruleset policy names, for example:

```text
dependencies.rules-core
dependencies.rules-core.minVersion
ruleset.damageModel
```

## Host Loading

`SuppaBattle.Arena` discovers source packs, composes them, and validates two
things:

1. Source-pack dependency metadata with
   `ContentPackValidator.ValidateDependencyMetadata(sourcePacks)`.
2. The composed pack graph with `ContentPackValidator.ValidateStrict(composed)`.

Agents must preserve this split. Validating only the composed pack loses
source-pack dependency metadata because composed packs are a merged runtime view,
not a manifest of every authored child pack.

## Content Hashes

`ContentHash` is deterministic identity, not a semantic version.

- `ContentPackLoader` computes a pack hash from the raw JSON text.
- `ContentPackComposer` computes a composed hash from the composed id and
  canonically topologically ordered source pack hashes (so composed hashes are
  invariant across arbitrary directory enumeration orders).
- Changing pack metadata, including `version` or `dependencies`, changes the
  loaded pack hash because the raw JSON changed.
- Do not hand-author or manually bump `ContentHash`.
- Use `ContentHash` for replay drift and content identity checks, not for
  compatibility ranges.

## Replay Identity

Replay manifests record:

- `EngineVersion`: resolved from the runtime assembly unless explicitly supplied.
- `RulesetVersion`: supplied by the caller/host.
- `ContentHash`: supplied by the caller/host from the loaded or composed content.
- Seed, choices, and event-log hash.

Important boundaries:

- `RulesetVersion` is not automatically derived from pack `version`.
- Pack `version` can help a host choose or report pack compatibility, but replay
  drift still depends on `EngineVersion`, `RulesetVersion`, `ContentHash`, and
  event-log hash.
- If a host chooses to map pack versions into `RulesetVersion`, that mapping is
  host policy and must be documented in the host, not hidden in Core.

## Schema Versioning

Pack manifest schema versioning is not implemented yet.

Current state:

- There is no supported `schemaVersion` field.
- There are no schema snapshots.
- There are no migration-version rules.
- Controlled/private packs may be updated in place while the format is still
  pre-release.

If schema versioning is introduced, agents must update all of these in the same
change:

- Loader and validator behavior.
- Public tests for old/current/future schema behavior.
- `docs/VERSIONING.md`.
- `docs/ROADMAP.md`.
- `docs/ENGINE_FEATURE_REGISTRY.md`.
- Pack-author examples or tooling docs that mention the JSON shape.

Do not add backwards-compatibility shims unless the roadmap or user explicitly
requires them. For controlled pack formats, prefer a strict new contract over
silent compatibility paths.

## Submodules and Publication

In `SuppaBattle.Arena`, the engine and private pack collection are versioned by
Git submodule SHA:

- `external/SuppaBattle`: public engine source.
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
dotnet test external/SuppaBattle/SuppaBattle.slnx --no-restore -m:1
dotnet test SuppaBattle.Arena.slnx --no-restore -m:1
dotnet format external/SuppaBattle/SuppaBattle.slnx --verify-no-changes --no-restore
dotnet format SuppaBattle.Arena.slnx --verify-no-changes --no-restore
git diff --check
```
