# `pbi_connect` Pre-Flight

`pbi_connect` performs connection plus model safety checks before write operations:

- verifies active connection target and model identity
- reads compatibility level and emits `compatibilityWarning` when below 1567
- reads locale/culture and emits `localeWarning` for invalid values
- evaluates schema materialization (`pendingTables` with zero user columns)
- returns sidecar endpoint metadata and request timing

## Why this matters

- prevents delayed failures in later write calls
- allows agents to branch based on deterministic pre-flight outcomes
- surfaces user-actionable `nextStep` guidance up front
