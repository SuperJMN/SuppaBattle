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

<!-- batch-flow:begin -->
## Working in this repository

The live user request or issue defines the task. Current source and
executable tests describe implemented behaviour.

Before choosing or starting an issue, follow `docs/workflow/Claiming.md`
"Choosing and claiming work": other sessions share this machine, and
`tools/agent/issue.py` claims, publishes and cleans up an issue's work. Put
scratch files in a fresh directory of your own (`mktemp -d -p <session temp
dir>`, inside `$TMP` once claimed). In a worktree, run `git` as a plain
command with literal paths and write scripts or message bodies as files
rather than inline shell text.

Report to the user briefly, in the user's language and plain words; commits,
pull requests, issues and their comments are in English. Credit no AI agent
in anything published. `docs/AgentWorkflow.md` is the index of the workflow:
it holds what every session needs and names the document under
`docs/workflow/` to read when an activity applies. Change the rules of those
documents, of the agents in `.claude/agents/` and of the skills in
`.claude/skills/` in a change of their own, not inside a feature change.
Keep the rules few and short: a change of rules adds one only for a failure
that neither review nor a tool catches, and removes what it replaces.
<!-- batch-flow:end -->
