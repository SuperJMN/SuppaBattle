# Decision Log

Durable design decisions that affect compatibility, public concepts, or future
roadmap work.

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
