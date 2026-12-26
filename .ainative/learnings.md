# Learnings — Zharfa

Append-only log of Adjust findings (project-rules and project-config). Evidence, not rules: the rules live in `AGENTS.md`.
Reports are cited by kind and run (converge by the pass number in its report). They are not in the repository; `file:` paths are.

### 2026-12-24 — project-rules/AGENTS.md/new-fk-wedges-sync-delete
- card: zharfa-prd-phase-8
- target: project-rules → AGENTS.md
- evidence: report:pr-review-1#REQUEST-CHANGES, report:tester-4#PASS, file:db/migrations/0011_vendor_financials.sql, file:backend/Zharfa.Api/Mabna/Sync/SyncRunner.cs
- observation: A new foreign key to a synced master table had no matching detach step in the sync's delete path, so one product leaving the source made every later sync fail for both releases; the three vendor foreign keys from migration 0011 have the same gap in the vendor delete (seen in code, not reproduced) and are still unfixed.
- status: learning

### 2026-12-24 — project-rules/AGENTS.md/function-rebuilt-from-stale-migration
- card: zharfa-prd-phase-8
- target: project-rules → AGENTS.md
- evidence: report:critic-1#FAIL
- observation: Migration 0013 replaced an existing database function starting from its 0006 body instead of the newer 0007 one, silently dropping Release 1 columns and a branch while its comment said Release 1 was unchanged.
- status: learning

### 2026-12-24 — project-config/.ainative/project.yaml/unit-suite-green-sync-broken
- card: zharfa-prd-phase-8
- target: project-config → .ainative/project.yaml
- evidence: report:tester-1#FAIL, report:critic-3#PASS, metric:loops.tester=2
- observation: All 1564 unit tests passed and the critic had passed while no sync could complete in any mode, and the tester's simulator run was what found it; no test in the suite constructs the sync runner or opens a database connection.
- status: learning

### 2026-12-24 — project-config/.ainative/project.yaml/invariant-flag-fails-connectivity-test
- card: zharfa-prd-phase-8
- target: project-config → .ainative/project.yaml
- evidence: report:tester-1#FAIL, report:tester-2#FAIL, report:tester-3#PASS, report:tester-4#PASS
- observation: The backend test command always exits non-zero on the tester's host because the invariant-globalization flag breaks one connectivity test (also on master), so all four tester runs had to repeat the suite without the flag to tell the known failure from a new one.
- status: learning

### 2026-12-24 — project-config/.ainative/project.yaml/frontend-guard-not-in-validation
- card: zharfa-prd-phase-8
- target: project-config → .ainative/project.yaml
- evidence: report:tester-3#PASS
- observation: The test:trend guard added after a sales chart was shown under a purchasing title is not in the validation commands, so later runs will not execute it.
- status: learning

### 2026-12-24 — project-rules/AGENTS.md/leak-check-passed-with-names-left
- card: zharfa-prd-phase-8
- target: project-rules → AGENTS.md
- evidence: report:converge-1#tasks_appended, report:converge-2#tasks_appended, report:converge-7#tasks_appended
- observation: The real-name leak check was marked clean and then found more names in three later converge passes, because each worker built its own list of names to search for; there is no shared check with one full list.
- status: learning

### 2026-12-24 — project-rules/AGENTS.md/unverified-entity-blocks-production-sync
- card: zharfa-prd-phase-8
- target: project-rules → AGENTS.md
- evidence: report:tester-2#FAIL, file:specs/010-real-sales-data/contracts/source-map.md
- observation: The source-map contract keeps unverified sales entities off the production allowlist but also rejects the whole map when an entity is not on it, so putting an unverified entity in the production map would stop the Release 1 sync too; the tester left this open for the on-site visit.
- status: learning
