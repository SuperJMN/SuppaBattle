# Agent Workflow

This index holds what every session needs and names the workflow document to
read when an activity applies; read only those your task touches. `AGENTS.md`
owns the project's principles. Each rule lives in one document, and the
others point to it.

| Read when you | Document |
| --- | --- |
| choose, claim, publish or clean up an issue, run batch, carry a roadmap, or need the labels | `docs/workflow/Claiming.md` |

## Code navigation

- Find definitions, literals, every spelling of a name, tests and
  documentation with `git grep`, bounded: `git grep -n -m <n> <pattern> --
  <path>`.
- The engine lives in `src/`: `SuppaBattle.Core` (battle state and rules),
  `SuppaBattle.Content` (pack loading, composition and validation),
  `SuppaBattle.Presentation` and `SuppaBattle.Scripting` (Lua). Its tests are
  in `tests/SuppaBattle.Tests/`, sample packs in `packs/`, and contracts in
  `docs/` (`VERSIONING.md`, `ENGINE_FEATURE_REGISTRY.md`, `MECHANICS_MATRIX.md`,
  `SCRIPTING.md`, `DECISIONS.md`).
- The host that consumes the engine, `/home/jmn/Repos/SuppaBattle.Arena`
  (engine as the `external/SuppaBattle` submodule), shows how a public API is
  used: read it before changing one.

## Testing

- Focused run while developing: `dotnet test tests/SuppaBattle.Tests/SuppaBattle.Tests.csproj
  --filter "FullyQualifiedName~<Class>" --blame-hang-timeout 60s
  --blame-hang-dump-type none`.
- The merge gate, which `issue.py` runs: `dotnet build SuppaBattle.slnx -c
  Release --nologo && dotnet test SuppaBattle.slnx -c Release --nologo
  --no-build --blame-hang-timeout 5m --blame-hang-dump-type none`, with
  `LC_ALL=C`. Also run `dotnet format SuppaBattle.slnx --verify-no-changes
  --include <changed .cs files>` (the whole solution has older whitespace).
- Tests use xUnit and FluentAssertions. Write them by Khorikov's principles
  (the `dotnet-testing-khorikov` skill): observable behaviour, real in-memory
  collaborators, one scenario per test, concrete expected values rather than
  mirrored production logic; a test that depends on RNG or order asserts that
  its precondition happened.
- A change that could alter the count or order of `BattleEvent`s, the RNG
  draw order or the `ContentHash` of an existing pack adds a replay
  regression test against values captured from `origin/master`, unless the
  change is meant to alter them; its pull request body then has a "Replay &
  Versioning Impact" section (ContentHash drift and why, affected packs,
  EngineVersion, RulesetVersion or enum ordinal changes).

## Mechanisms

Recovering by reading text, or by guessing, a datum the system already had is
a defect, however small the patch that does it: an exception's message,
generated code or names parsed back, a heuristic such as "the first match".
The datum travels as data instead. For a new mechanism, look first at how a
well-established reference in the same domain does it; a design that departs
from it is justified in the issue. Existing code is not precedent: a
mechanism a change extends is judged as a new one.
The engine is ruleset- and source-agnostic (`docs/DECISIONS.md`):
code, tests, docs, commits and pull requests never use the vocabulary
of a franchise or of a private pack (creature, technique or ability names),
and `AgnosticApiTests` forbids the substring `move` in public C# names
(prefer `Delete*` or `Clear*` to `Remove*`). A new JSON field that would
otherwise be a silent no-op is validated; string-keyed maps normalize their
keys on store and lookup.

## Reporting

A report says what changed, what was verified and what the user must decide,
naming issues, pull requests and files, in the user's language. Commits, pull
requests, issues and their comments are in English. A subagent's brief
repeats those rules, because its report reaches the user through its parent.

A defect or test gap that review finds within the issue's scope is fixed in
the same pull request. A finding within the scope of another open issue goes
to that issue with `python3 $TMP/issue.py note <issue> --from <n> --body-file
<file>`, never into its body. Outside both, a follow-up issue takes only a
regression of an earlier change; data loss, corruption or a crash; a defect
that a user, a sample or a test of the repository shows; two internal paths
that do the same thing (name both), a path nothing uses or a mechanism that
"Mechanisms" calls a defect; or a product question for the owner. It says why
in one sentence and, for a defect, how it reproduces, and gets a `priority:*`
label. Any other defect outside the scope gets one line in the pull request
body under "Not filed", where a later change to that code finds it.
