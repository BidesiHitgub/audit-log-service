# Requirements and Assumptions

## Scenario A: Core Audit Log

### 1. Payload
- Ambiguity: The spec says the payload is a "structured object" but does
  not mention its size, format, or whether the shape should vary by
  eventType.

- Assumption: The payload must be a valid JSON object. Nested fields are
  allowed. Maximum size is 64 KB. The server does not validate the shape
  per eventType.

- Reason: New event types will keep coming. If every type needs a fixed
  schema, each new type means a code change. A generic JSON object avoids
  that.

- Risk: Inconsistent or wrong data can be stored, and a very large
  payload can slow down saving and hashing.

- Mitigation: Requests above 64 KB are rejected with a 400 error.
  Per-eventType schema validation is a future improvement for production.
  
  ### 2. Authentication
- Ambiguity: The spec does not say who is allowed to write events and
  who is allowed to read them. It does not mention authentication at all.

- Assumption: Two API keys are used, sent in the X-Api-Key header.
  A writer key can add and read events. A reader key can only read.
  A missing or invalid key returns 401. A valid reader key trying to
  write returns 403.

- Reason: An audit log holds sensitive data, and open access would let
  anyone add fake entries or read private records. API keys are simple
  and enough for a prototype. JWT or OAuth would need an identity
  server, which is outside this scope.

- Risk: If a key leaks, someone can add fake events or read data. Also,
  one shared key does not show which person made a request.

- Mitigation: Keys are stored in configuration or environment
  variables, not in code. For production, JWT with per-user roles and
  key rotation would replace this.
   
 ### 3. Duplicate writes
- Ambiguity: The spec does not say what happens when a client retries a
  request. If the first response is lost, the client may send the same
  event again and it could be saved twice.

- Assumption: Every write request must send an Idempotency-Key header.
  The key is stored permanently with the record and acts as the event's
  identifier. If it is missing, the request returns 400. If the same key
  arrives again with the same data, no new record is created and the
  original record is returned with 200. If the same key arrives with
  different data, the request returns 409.

- Reason: Retries are common on unreliable networks. A duplicated event
  gives a wrong picture in an audit trail, for example one login shown
  twice. Keeping the key with the record avoids a separate cache and
  avoids duplicates after an expiry window.

- Risk: Two requests with the same key can arrive at the same moment and
  both pass the check. Also, the client must generate unique keys; a
  reused key for a different event returns 409 instead of being saved.

- Mitigation: A unique constraint on the key in the database lets only
  one insert succeed, and the other request returns the existing record.
  Clients are expected to use a GUID for each new event.