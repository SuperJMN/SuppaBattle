# Decision Log

Durable design decisions that affect compatibility, public concepts, or future
roadmap work.

## 2026-12-26: The Engine Is SuppaBattle And The Game Is Spritefury

Context:

- The engine and the game that uses it were both called Spritefury, but the
  engine can serve other turn-based games.

Decision:

- The engine, its projects and its namespaces are named `SuppaBattle`.
- Spritefury is the name of the game, whose projects keep `Spritefury.Arena.*`.

Consequences:

- Hosts change their project references and `using` directives. Pack content,
  `ContentHash`, saved replays and the `suppabattle-lua` identity do not change.

## 2026-05-26: Versioning Surfaces Stay Separate

Context:

- The engine now has pack `version` and `dependencies` metadata.
- Replay manifests already record `EngineVersion`, `RulesetVersion`, and
  `ContentHash`.
- Future pack schema snapshots and migration versioning are still planned.
- Collapsing these into one field would make compatibility checks, replay drift,
  and schema evolution ambiguous.

Decision:

- Pack `version` describes one content pack's compatibility metadata.
- Pack `dependencies` describe required or optional pack-level requirements.
- `ContentHash` remains deterministic content identity and is never
  hand-authored.
- Replay `EngineVersion`, `RulesetVersion`, and `ContentHash` remain replay
  drift inputs. `RulesetVersion` is caller-owned and is not automatically
  derived from pack `version`.
- Pack manifest schema versioning remains unimplemented until schema snapshots
  and migration rules are deliberately added.
- The canonical operational reference is `docs/VERSIONING.md`.

Consequences:

- Hosts can validate pack compatibility without weakening replay drift checks.
- Agents must update versioning docs, roadmap, registry, and tests when changing
  any of these contracts.
- Adding a `schemaVersion` field or migration behavior requires an explicit
  roadmap-backed change, not an incidental loader tweak.

## 2026-05-19: Contact-Sensitive Effects Use Content Tags

Context:

- Some compatibility catalogs distinguish direct-contact interactions from
  broad technique categories.
- Category checks alone cannot represent special contact, ranged non-contact, or
  other catalog-specific interaction flags.
- Public engine code must remain agnostic and must not encode one private pack's
  vocabulary.

Decision:

- SuppaBattle.Core and SuppaBattle.Content keep the generic
  `TechniqueDefinition.Tags` and `TechniqueHasTag` guard surface.
- Compatibility adapters may import contact metadata as a content-defined tag
  such as `interaction:contact`.
- Trait or equipment reactions should guard on that content tag instead of
  inferring contact from a category id.

Consequences:

- Public packs can model contact-sensitive reactions without new engine nouns.
- If a private source lacks explicit contact metadata, record that compatibility
  gap instead of guessing from category.
- Exact catalog mappings stay in private/local compatibility assets, not in
  tracked public docs or tests.

## 2026-05-20: Progression Systems Stay Outside The Battle Kernel

Context:

- Some host games add progression modes such as towers, training loops, mastery,
  recruitment, shops, economy, or encounter generation around a reusable battle
  runtime.
- Those systems can change a combatant's prepared stats, loadout, rewards, or
  presentation profile before a battle starts, but they are not battle rules.
- Mixing progression concepts into the kernel would make the public engine less
  reusable and would force every ruleset to inherit one host game's campaign
  vocabulary.

Decision:

- SuppaBattle.Core models only battle execution: rulesets, combatants, choices,
  effects, calculations, event traces, and battle-local presentation cues.
- Progression systems live in host/adventure layers or private compatibility
  adapters. They may prepare combatants, select techniques, assign traits/items,
  inject metadata for presentation, choose encounters, and consume battle
  summaries after completion.
- Mastery-like systems should be represented as host-owned progression data that
  compiles into normal battle inputs, such as derived stats, technique unlocks,
  trait assignments, battle seed policy, or presentation metadata. The battle
  engine must not know the word "mastery."
- Tower-like systems should orchestrate battle sessions, persistence, rewards,
  retries, shops, recruitment, and training outside the battle kernel.

Consequences:

- The roadmap can target complete battle modeling without absorbing adventure
  state management.
- A host may reproduce a tower/mastery mode by combining pack data, pre-battle
  preparation, post-battle result handling, and presentation metadata.
- If a progression feature needs a new kernel primitive, the primitive must be
  described in battle-agnostic terms and justified by battle execution itself.

## 2026-05-24: AI Strategy Hints Are Generic Pack Metadata

Context:

- Host games need competent opponents without requiring every pack to ship an
  executable AI module.
- Pure one-turn simulation can undervalue long-horizon moves such as setup,
  protection, hazards, control, recovery, pivoting, and risk management.
- Public engine and host vocabulary must stay source-agnostic.

Decision:

- Techniques may expose optional `aiHints` with generic `roles` and numeric
  `weights`.
- `aiHints` are plain content data. They do not execute code and do not register
  pack-specific strategy modules.
- Authoring validation may report unknown roles/weights, redundant roles,
  candidate techniques, and coverage summaries as warnings or info; strict
  runtime validation remains focused on executable rules and references.
- Hosts may interpret generic roles such as `setup`, `control`, `hazard`,
  `defense`, `recovery`, `pivot`, `finisher`, `risk`, `weather`, and
  `utility`, plus small numeric weights for opening, health, reserve,
  stack, and refresh value.

Consequences:

- Existing packs remain playable without hints because host AI can still rely on
  simulation.
- Richer packs can teach host AI strategic intent without leaking private or
  source-specific vocabulary into Core.
- If future AI needs combatant-level or token-level hints, add them as optional
  generic metadata rather than host callbacks or scripts.
