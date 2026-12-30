# Specification Quality Checklist: Sales Returns and Header Tax (finish Phase 8)

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-12-30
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

- All Phase 8 completion items in the feature description map to acceptance scenarios and requirements: return lines from their own verified source table (US1, FR-001/002/010/011), header tax and with-tax total (US2, FR-004/012/019/020/027/028), reconciled simulator totals (US3, FR-017/018/025), customer-type rule and non-pharmacy line (US4, FR-005/006/022/023/024), NULL-price sales lines (US5, FR-012/013/029), real-month reconciliation and verification record/T063 sales part (US6, FR-008/026), and documentation/workflow/validation (US7, FR-017/032/033).
- No clarification markers were used (operator keyword `skip`). The 2026-12-30 clarification section records the adopted recommendations (NULL-price leniency, non-pharmacy Overview line, unusual return types count) and the confirmed accounting/owner rules, logical names, and the live-status/owner-approval boundary.
- Named project constraints (read-only login, SELECT-only guard, allowlist, `HOST_ID()` views, source-map statuses, logical names only, `Sim*` example names, forward-only migration 0015, Release 1 protection) are kept because they are project rules from `AGENTS.md`, the PRD and the governing brief, not implementation choices.
- The spec explicitly names the superseded `specs/010-real-sales-data` statements (line-level VAT item, return lines from the sales-line table, every customer treated as a pharmacy, VAT counted as unavailable, and the verified-item status updates) and leaves the Phase 8 `**Spec:**` line unchanged.
