# Specification Quality Checklist: Real Sales Data (Release 2, Phase 8)

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-12-19
**Feature**: [spec.md](../spec.md)

## Content Quality

- [x] No implementation details (languages, frameworks, APIs)
- [x] Focused on user value and business needs
- [x] Written for non-technical stakeholders
- [x] All mandatory sections completed

## Requirement Completeness

- [x] No [NEEDS CLARIFICATION] markers remain
- [x] Requirements are testable and unambiguous
- [x] Success criteria are measurable
- [x] Success criteria are technology-agnostic (no implementation details)
- [x] All acceptance scenarios are defined
- [x] Edge cases are identified
- [x] Scope is clearly bounded
- [x] Dependencies and assumptions identified

## Feature Readiness

- [x] All functional requirements have clear acceptance criteria
- [x] User scenarios cover primary flows
- [x] Feature meets measurable outcomes defined in Success Criteria
- [x] No implementation details leak into specification

## Notes

- All Phase 8 exit criteria in `zharfa-prd.phases.md` map to acceptance scenarios: candidate mapping and simulator data for the seven Release 2 tables (US1-1, US1-2), Sync now row counts and forced-failure retention (US2-1, US2-2), Overview sales figures with "data unavailable" for unverified items (US5-1, US5-4), net-sales reconciliation on the simulator (US4-1), full-volume sync duration (US7-1, US7-2), Release 2 data-quality issue types (US6-1), connector refusal of non-allowlisted tables and `HOST_ID()` views (US3-1, US3-2), Release 1 open items §7.7/§7.8 and vendor-balance reconcile on the same visit (US8-1, US8-2), and the on-site visit (US8-4, US8-5 — kept pending/unticked until the visit).
- Named project constraints (read-only login, SELECT-only guard, allowlist, `HOST_ID()` views, source map statuses, logical names only, `Sim*` example names) are kept because they are project rules from `AGENTS.md` and the PRD, not implementation choices.
- No clarification markers were used (operator keyword `skip`). A clarification session on 2026-12-19 settled five points (gross sales definition, per-figure availability, the `reconcile sales` command and filter, simulator vs production allowlist, Release 2 data-quality issue types); the remaining open points (sales VAT, discount treatment, return month, shared product master, per-table change markers) stay documented defaults and on-site verification items.
