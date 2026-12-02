# Team guidelines

Every agent reads this file. The reviewer enforces it. Keep it short and specific:
rules an agent can check, not values it has to guess at.

## Coding rules
- (example) TypeScript strict mode; no `any` without a comment explaining why.
- (example) No new dependencies without saying why in the handoff note.
- (example) Every bug fix comes with a test that fails without the fix.

## Architecture and strategy
- (example) HTTP handlers stay thin; business logic lives in `src/services/`.
- (example) Prefer extending an existing module over adding a new one.

## Definition of done
- Tests pass with the project test command.
- No commented-out code, debug prints, or TODOs without an issue link.
- Public behaviour changes are reflected in docs/README.

## Out of bounds
- (example) Never touch `migrations/` that have already shipped.
- (example) Never commit secrets or `.env` files.
