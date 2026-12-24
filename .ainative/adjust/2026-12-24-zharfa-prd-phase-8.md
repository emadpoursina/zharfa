# Adjust — zharfa-prd-phase-8

- flow: flow_20261219102037_aa16f9
- path: feature
- terminal: merged (closed_at: 2026-12-24T16:16:31Z)
- evidence: card-data, reports, bundle:flow_20261219102037_aa16f9 (partial: worker event streams only)
- reports seen: 37 (with FRICTION: 0)
- learnings appended: 7

The missing FRICTION lines mean friction is unknown, not absent. Another 14 worker launches left no report.
Reports are cited by kind and run. They are not in the repository.

## Learnings (this run)

Details are in `.ainative/learnings.md`.

- `project-rules/AGENTS.md/new-fk-wedges-sync-delete`
- `project-rules/AGENTS.md/function-rebuilt-from-stale-migration`
- `project-config/.ainative/project.yaml/unit-suite-green-sync-broken`
- `project-config/.ainative/project.yaml/invariant-flag-fails-connectivity-test`
- `project-config/.ainative/project.yaml/frontend-guard-not-in-validation`
- `project-rules/AGENTS.md/leak-check-passed-with-names-left`
- `project-rules/AGENTS.md/unverified-entity-blocks-production-sync`

No proposals: every finding has been seen on one card only, and a proposal needs two.

## Upstream (AiNative)

### harness/harness:pi-harness/provider-errors-kill-launches
- card: zharfa/zharfa-prd-phase-8
- target: harness → harness:pi-harness
- evidence: card:zharfa/zharfa-prd-phase-8, report:worker launches (14 of 42 without a report)
- observation: 14 of 42 worker launches ended without a report (13 provider connection errors after the built-in retries ran out, 1 usage limit), with about 66 minutes spent in those launches; plan never returned a valid report in three launches and the run continued from the files on disk, and two failed implement launches left partial edits that the next launch had to detect.
- recurrence: 1 — merged upstream log only (no log exists yet; this card is the only sighting)

### ainative/skill:speckit-orchestrate/return-templates-omit-friction
- card: zharfa/zharfa-prd-phase-8
- target: ainative → skill:speckit-orchestrate
- evidence: card:zharfa/zharfa-prd-phase-8, report:all kinds (0 of 37 with FRICTION)
- observation: None of the 37 reports has a FRICTION line and none of the 42 worker prompts mentions one; the feature loop doc requires the line everywhere, but the orchestrator's return templates for route, implement, converge, tester and pr-reviewer omit it, while the feature-stage and critic templates include it and their reports lacked it too, so the template gap is not the whole cause.
- recurrence: 1 — merged upstream log only (no log exists yet; this card is the only sighting)

### ainative/doc:systems/feature-loop.md/main-path-first-run-by-tester
- card: zharfa/zharfa-prd-phase-8
- target: ainative → doc:systems/feature-loop.md
- evidence: card:zharfa/zharfa-prd-phase-8, report:converge, report:critic, report:tester, metric:loops.tester=2
- observation: The feature's main path was first run in tester run 1, where every attempt failed, after three converged verdicts and a critic PASS on its third and last allowed pass; the critic rule limits it to review without executing code.
- recurrence: 1 — merged upstream log only (no log exists yet; this card is the only sighting)

### ainative/skill:speckit-orchestrate/evidence-sha-stale-after-reship
- card: zharfa/zharfa-prd-phase-8
- target: ainative → skill:speckit-orchestrate
- evidence: card:zharfa/zharfa-prd-phase-8, report:tester, report:pr-review
- observation: After the PR fix was pushed, the re-review found evidence rows run on the fixed tree but still stamped with the earlier commit, although the ship step calls for restamping; the reviewer had to prove equivalence by comparing diffs.
- recurrence: 1 — merged upstream log only (no log exists yet; this card is the only sighting)

### harness/harness:pi-harness/usage-missing-from-report
- card: zharfa/zharfa-prd-phase-8
- target: harness → harness:pi-harness
- evidence: card:zharfa/zharfa-prd-phase-8, metric:tokens=unknown, metric:cost_usd=unknown
- observation: Token and cost metrics were recorded as unknown although the worker event streams hold usage for each message; the final report file has no usage field, while the harness skill names that file as the source.
- recurrence: 1 — merged upstream log only (no log exists yet; this card is the only sighting)
