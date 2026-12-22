# ADR-076: Zero-setup development, SQLite first

**Status:** accepted · 2026-12-22

A new project runs with the .NET SDK alone: SQLite, local content, one command.
PostgreSQL is the choice for hosted servers.

**Why.** Every prerequisite loses new users.

**Consequences.** Telemetry uses standard OpenTelemetry APIs, so any collector or
the Aspire dashboard can show it. Aspire is not required.
