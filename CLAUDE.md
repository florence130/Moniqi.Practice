# Claude Contributor Entry Point

Before making changes in this repository, read the canonical documentation set in order:

1. [AGENTS.md](AGENTS.md) — Workspace rules, safety boundaries, build/freeze discipline, and language conventions.
2. [README.md](README.md) — Quick start, cleaned repository layout, supported duties, and build commands.
3. [Sources/DEVELOPMENT.md](Sources/DEVELOPMENT.md) — System architecture, module/interface boundaries (`Sim` vs `Native/Implementations`), 21-job combat & AI pipeline, IPC protocol (`Native/Shared/ControlProtocol/`), and developer cookbook.
4. [Sources/DEVELOPMENT-HANDOFF.md](Sources/DEVELOPMENT-HANDOFF.md) — Current verified binary identities, all-21-job BiS numerical tables (Lv.70 / Lv.90 / Lv.100), dated chronological changelog (`2026-10-22` → `2026-12-11`), and explicit deprecation/removal ledger.
5. [Sources/ACTIVE-DEVELOPMENT-PLAN.md](Sources/ACTIVE-DEVELOPMENT-PLAN.md) — Permanent **Shared encounter core and acceptance** contract (§1) and active verification gates (§2).
6. [Native/Runtime/AGENTS.md](Native/Runtime/AGENTS.md) — Core simulation loop, `SimObjects` ownership rules, `*Ai.cs` zero-comment convention, and headless testing rules.

Follow the explicit scope of the user's current request, coordinate single-owner builds and single-`testhost` test runs, and update the structured sections of `Sources/DEVELOPMENT-HANDOFF.md` in place with exact timestamps, modified modules, and binary/test SHA-256 receipts.
