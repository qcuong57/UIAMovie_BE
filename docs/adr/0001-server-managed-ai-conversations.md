# ADR 0001: Server-managed AI conversations

- Status: Proposed
- Date: 2026-12-16

## Context

`POST /api/ai/chat` currently accepts `History` from the client. The DTO filters roles and lengths, but the server cannot prove that the supplied messages belong to the current user or to the same conversation. The client can also alter prior assistant messages and influence intent routing or provider context.

Conversation ownership is therefore not solved by further sanitizing this payload. The server must own persisted messages and resolve the principal for every conversation operation.

## Decision

Introduce two persistence entities:

### AiConversation

- `Id`: UUID primary key.
- `UserId`: nullable FK to the authenticated user.
- `GuestIdentityHash`: nullable hash of a server-issued guest identity.
- `CreatedAtUtc`, `LastMessageAtUtc`, `ExpiresAtUtc`.
- `IsDeleted` and optional `DeletedAtUtc` for user initiated deletion.
- Exactly one owner column is populated. Add a check constraint and indexes on `(UserId, LastMessageAtUtc)` and `(GuestIdentityHash, LastMessageAtUtc)`.

### AiConversationMessage

- `Id`: UUID primary key.
- `ConversationId`: FK with cascade delete.
- `Sequence`: monotonically increasing integer unique within a conversation.
- `Role`: server controlled enum/string with only `user` and `assistant` persisted.
- `Content`: bounded text after the existing input sanitizer.
- `CreatedAtUtc`.
- Index `(ConversationId, Sequence)`; do not persist prompts, provider secrets, access tokens, or retrieved private profile data.

Application owns conversation orchestration interfaces and DTOs. Infrastructure implements repositories and EF mappings. API obtains authenticated `UserId` only from claims. Guest ownership uses a cryptographically random opaque cookie (`HttpOnly`, `Secure`, `SameSite` consistent with existing cross-origin setup); only a SHA-256 hash is stored. IP is not an ownership credential.

Every read, append, list and delete query scopes by both `ConversationId` and the resolved owner. Return the same `404` for unknown and foreign conversation IDs to prevent enumeration. Never accept `UserId`, message role or history from the request.

## API migration and compatibility

Keep existing `POST /api/ai/chat` stateless temporarily for compatibility, but mark client `history` as deprecated and ignore it after the new flow is available. Add:

- `POST /api/ai/conversations` to create a new conversation and return its ID.
- `POST /api/ai/conversations/{id}/messages` with `{ "message": "..." }`; response keeps the current AI response payload and adds no required card changes.
- `GET /api/ai/conversations` for the caller's own conversation summaries.
- `GET /api/ai/conversations/{id}/messages` for bounded transcript retrieval.
- `DELETE /api/ai/conversations/{id}` for owner-only deletion.

Frontend migration: create a conversation on “new chat”, retain its ID per tab/chat, send only new user text for follow-ups, and use returned messages rather than constructing trusted history. During rollout, the legacy endpoint remains available; remove it only in a separately versioned compatibility decision.

## Limits, retention, deletion

- Preserve the current 500-character user message limit and request-size/rate-limit policy.
- Persist no more than 12 context turns for model input and apply the existing total-character budget.
- Enforce a configurable hard message count per conversation so storage cannot grow without bound.
- Proposed retention: guest conversations expire after 30 days of inactivity; authenticated conversations after 180 days of inactivity. Confirm product/legal requirements before implementation.
- A cleanup worker deletes expired conversations and cascades messages. Explicit delete soft-deletes immediately and asynchronously purges content within the same retention cleanup window; do not retain message text in logs.
- These retention periods are proposals and require owner approval before schema/config rollout.

## Concurrency

Messages are appended in a short database transaction. Serialize per-conversation requests using a database concurrency token or transaction-scoped row lock; do not use an in-process semaphore because the API is deployed with multiple instances. Allocate `Sequence` atomically. Persist the user message, run orchestration outside a long-held database transaction, then append the assistant response. Store a request/idempotency key to prevent duplicate user messages after client retries. If generation fails, retain the user message and return a retryable error without fabricating an assistant answer.

## Security

- Owner resolved from JWT claims or the protected guest cookie only.
- Guest cookie has high entropy, no client-selected owner value, bounded lifetime and rotation policy.
- Hash guest identifiers at rest; never log cookie values or raw message content.
- Apply rate limits to create, append and list endpoints, preserving guest IP limits as abuse controls only.
- Validate all message length/count limits server-side and sanitize retrieved context as untrusted data.
- Return `404` for absent and unauthorized conversation IDs.
- Ensure authenticated identity changes cannot silently claim a guest conversation. Any guest-to-user transfer must be an explicit one-time operation proving possession of the guest cookie.

## Migration plan

1. Add entities, constraints, indexes, repositories, services and migration.
2. Deploy additive endpoints while legacy endpoint still works.
3. Update frontend to use conversation IDs and stop submitting history.
4. Observe adoption and verify ownership/rate-limit behavior.
5. Deprecate and later remove client history from the legacy endpoint.

No migration is part of this ADR. Before implementation, confirm retention periods, whether guests can list/reopen conversations, and whether a guest conversation can be claimed after login.

## Consequences

Benefits: ownership is enforceable, history is server-authored, follow-ups are scoped, and cross-user history injection is removed. Costs: new tables and cleanup lifecycle, additional endpoints, frontend rollout, and concurrency/idempotency behavior that must be tested against PostgreSQL.

## Verification required before adoption

Integration tests must prove user A cannot read/write/delete user B's conversation, guests cannot cross identities, new conversations have empty history, follow-ups use only their conversation, invalid IDs return the same `404`, concurrent appends have deterministic sequence, and expiration/deletion purges messages. E2E tests must verify cookie behavior across the configured frontend origin.
