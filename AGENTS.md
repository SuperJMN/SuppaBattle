# Agent Notes

This repository is the reusable SuppaBattle engine. It must remain
ruleset-agnostic and source-agnostic.

## Versioning

Read `docs/VERSIONING.md` before changing any of these areas:

- `ContentPackLoader`, `ContentPackDefinition`, or JSON pack shape.
- `ContentPackComposer`, `ContentPackValidator`, or pack dependency behavior.
- Replay manifests, content hashing, engine/ruleset identity, or deterministic
  drift checks.
- Pack tooling, generated pack output, schema snapshots, or migrations.

Important boundaries:

- Pack `version` and `dependencies` describe pack compatibility only.
- `ContentHash` is deterministic content identity, not a semantic version.
- Replay `EngineVersion`, `RulesetVersion`, and `ContentHash` are drift-detection
  values. Do not silently derive new meanings from pack `version`.
- Pack manifest `schemaVersion` (current: `1`) is implemented and validated
  separately from pack `version`, `ContentHash`, and replay versions; schema
  snapshots and migration versioning remain planned. If you bump
  `schemaVersion` or implement migrations, update `docs/VERSIONING.md`,
  `docs/ROADMAP.md`, `docs/ENGINE_FEATURE_REGISTRY.md`, and tests in the same
  change.
