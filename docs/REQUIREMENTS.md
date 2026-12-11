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

  ### 4. Query pagination and page size
- Ambiguity: The spec asks for pagination on large result sets, but does not say
  which kind of pagination, how many records a page holds, or how many a client
  may ask for at most.

- Assumption: Pagination uses `page` (starting at 1) and `pageSize`. The default
  page size is 50 and the maximum is 100, both read from configuration. A larger
  request is capped at the maximum. Records are returned in ascending order of
  `sequence`, with an optional `order=desc`. The response contains `items`,
  `page` and `pageSize`, and has no total count. A `page` or `pageSize` below 1
  returns 400.

- Reason: Page numbers are simple to use and simple to explain. A maximum page
  size stops one request from reading too much from the database. Ascending
  order matches the order in which the records were written.

- Risk: On a very large table a high page number is slow, because the database
  reads the earlier rows and skips them. Without a total count, a client cannot
  know in advance how many pages exist.

- Mitigation: The maximum page size and the filters keep each request small.
  A client keeps asking for pages until the list is empty or shorter than
  `pageSize`. A cursor based on `sequence` would be faster and is a future
  improvement.

  ### 5. Event time and the time range filter
- Ambiguity: The spec has one `timestamp` and says it can be supplied by the
  caller or assigned by the server. It also does not say which time the `from`
  and `to` filters use, whether the ends are included, or how long a range may be.

- Assumption: The server assigns one timestamp (`createdAt`) when it saves the
  record, and a time sent by the caller is not accepted. `from` and `to` filter
  on `createdAt`. `from` is included and `to` is not. If both are sent, `from`
  must not be after `to` and the range must not be longer than 90 days
  (configurable), otherwise the request returns 400. With only one of them, or
  none, the range is open.

- Reason: The clock of a caller can be wrong or changed on purpose, and an audit
  trail needs a time it can trust. One timestamp is also simple. Including `from`
  and excluding `to` means two ranges that follow each other never count the same
  record twice and never miss one. The 90 day limit keeps one request small.

- Risk: An event that happened earlier and was sent late shows the time it was
  received, so the log cannot be searched by the time the event really happened.
  A search over a longer period needs several requests.

- Mitigation: A caller who needs the time of the event can put it in the
  payload, but the server does not check it and the filters do not use it. The
  limit is a configuration value, so it can be raised if needed.

  ### 6. Time zone of the time filters
- Ambiguity: The spec does not say in which time zone the times are stored or
  sent. A client can send `from` and `to` with a `Z`, with an offset, or with no
  zone at all.

- Assumption: All times are stored and compared in UTC. A time with `Z` is used
  as it is, and a time with an offset is converted to UTC. A time with no zone is
  taken as UTC. Clients are asked to send times with a `Z`.

- Reason: The audit log stores UTC, so one rule gives the same result for every
  client. For a time with no zone, the only other choice is the time zone of the
  server, which differs from machine to machine. The same request would then
  return different records on different machines.

- Risk: A client that sends a local time with no zone (for example Indian time)
  gets results shifted by the difference to UTC, and nothing tells it so.

- Mitigation: The README tells clients to send a `Z`. Unit tests cover the three
  cases (UTC, offset, no zone). Rejecting a time with no zone would be stricter
  and is a possible change.

  ### 7. Chain verification
- Ambiguity: The spec asks for a `GET /audit/verify` endpoint that reports whether
  the chain is intact and, if not, the first inconsistency and its type. It does
  not say which kinds of violation exist, how a very long chain is read, or what
  the endpoint returns when the chain is broken.

- Assumption: Verification walks the chain from the first record in batches
  (size from configuration), in order of `sequence`. Five violation types are
  reported: `SEQUENCE_GAP`, `PREVIOUS_HASH_MISMATCH`, `CONTENT_HASH_MISMATCH`,
  `RECORD_HASH_MISMATCH` and `CHAIN_HEAD_MISMATCH`. The first four are checked
  record by record in this order. The walk stops at the first problem and returns
  its `sequence` and type. After the walk, the end of the chain is compared with
  the chain head (see the next entry). The response is 200 in both cases, and the
  body says whether the chain is intact. Records added while the check runs are
  not included. A reader key or a writer key can call it.

- Reason: Reading in batches keeps memory use flat on a very large table. The
  order of the checks reports the most basic problem first, for example a missing
  record before a changed field. The response is 200 because the check itself
  worked, and a broken chain is the answer to the question and not an error.

- Risk: On a very long chain one request can take long and may time out. The
  idempotency key is not part of the hash, so a change to it is not detected.

- Mitigation: The batch size is a configuration value. The idempotency key is a
  retry helper and not event content, and this is written down as a limitation
  with a test that shows it.

  ### 8. Protection against a database administrator
- Ambiguity: A hash chain alone is not enough against someone with access to the
  database. The hash formula is not secret, so such a person can change a record
  and recompute every hash after it, and the chain still looks valid. Deleting the
  last record leaves nothing that shows it was there. The spec does not say how far
  the protection should go.

- Assumption: `recordHash` is an HMAC-SHA256 made with a secret key that is kept
  in the service configuration and not in the database. Without the key, a changed
  or rebuilt record cannot get a valid `recordHash`. `contentHash` stays a plain
  SHA-256, because a retry of the same event must give the same value. A second
  table, `chain_head`, always holds exactly one row, with a keyed hash of the
  latest sequence. It is updated in the same transaction and under the same lock as
  every new record. Verification checks that the head matches the end of the
  chain, so a deleted last record is found. The service refuses to start, write or
  verify when the key is not configured.

- Reason: The key is the one thing a database administrator does not have, so it
  closes both gaps with little code: a rebuilt chain and a deleted last record.
  Keeping `contentHash` plain keeps the duplicate check simple. A single row that
  is replaced on every write is easy to explain and to test.

- Risk: Someone who knows the key can rewrite the chain and the head. Someone who
  saved an older head can delete the last record and put the old head back, which
  passes the check. The demo key in this repository is public, so it only protects
  nothing outside local development.

- Mitigation: The key comes from configuration or the environment, and the
  service does not start without it. Keeping the head outside the database, or
  signing it with a key held by another service, would close the old-head case and
  is a future improvement. Tests show both cases and are marked as known
  limitations.

  ### 9. Retention
- Ambiguity: The spec says that records older than a configurable window should
  be archivable or soft-deletable, and that verification must not report a false
  break for records that were archived on purpose. It does not say what archiving
  means, who may start it, whether archived records can still be queried, or how
  the window is counted.

- Assumption: Archiving is a soft delete. The record stays in the table and only
  its `archived_at` column is filled. A record is archived when its `createdAt` is
  older than `Retention:Days` (365 by default, configurable). `POST
  /audit/retention/run` starts it and needs a separate admin key. The admin key
  cannot write events and the writer key cannot archive. Queries hide archived
  records unless `includeArchived=true` is sent. Verification reads every record,
  archived or not. `archived_at` is not part of any hash.

- Reason: Because the record and its hashes stay where they are, the chain is
  still complete, so verification has nothing to treat as a break. Archiving hides
  data from normal queries, which is a bigger power than writing, so it gets its
  own key. A run that a person starts is simple to explain and to test.

- Risk: A soft delete does not remove the data, so it does not satisfy privacy
  needs by itself (see the redaction entry). The `archived_at` flag is not covered
  by the hash, so a change to it in the database is not detected. Retention does
  not run on its own and does not leave an audit event of who archived what.
  Anyone with the admin key can hide old records from queries.

- Mitigation: Hiding is not deleting, and `includeArchived=true` always shows the
  full history. The flag change is written down as a limitation with a test that
  shows it. A scheduled run and an audit event for each archive run are future
  improvements.

  ### 10. Redaction of sensitive payload fields
- Ambiguity: The spec says that some payload fields, for example account numbers,
  must be removable for privacy reasons without breaking the hash chain. It does
  not say which fields are sensitive, who decides that, what stays in the chain
  after removal, who may redact, or whether a removed value can ever come back.

- Assumption: The caller decides at write time. A write request may list
  `sensitiveFields`, which are dot paths into the payload such as `account.number`
  (at most 20, no empty path, no path twice, and each must lead to a string or a
  number). For every such field the payload keeps a commitment and not the value:
  `sha256:` followed by SHA-256 of salt, path and value. The salt is an HMAC of
  the secret key, the idempotency key and the path, so a retry gives the same
  commitment. The real value goes into a separate table, `sensitive_values`, in
  the same transaction as the record. Both hashes of the record are made from the
  payload with the commitments, so the chain never holds a real value.
  `POST /audit/redact` with the admin key removes the real value for a sequence
  and a path. The row stays and only gets a `redacted_at` time. Redacting twice
  returns 200 and says it was already done. An unknown sequence or path returns
  404, and a missing field returns 400. Verification is not changed. A retry of
  the same request after redaction returns the original record and does not store
  the value again. The API never returns a real value.

- Reason: The hash covers the payload, so removing a value from the payload would
  break the chain. If the payload holds only a commitment from the start, removing
  the real value from another table changes nothing that was hashed, so the chain
  stays valid and the privacy need is met. The salt makes the commitment hard to
  guess for a value with few possibilities. Taking the salt from the key keeps a
  retry equal to the first request, so it is not taken for a conflict. Letting the
  caller name the fields keeps the service free of a fixed list that would differ
  from one client to another.

- Risk: A field that was stored in plain text cannot be redacted later without
  breaking the chain, so a caller who forgets to list it has no way back. Until the
  value is redacted it is stored in the database in plain text. A person who knows
  the secret key and the idempotency key can recompute the salt and guess a value
  with few possibilities, such as an account number, from its commitment. Only
  strings and numbers can be redacted. The `redacted_at` time is not part of any
  hash, so a change to it is not detected. Redaction cannot be undone.

- Mitigation: The service refuses a request whose listed paths do not lead to a
  value, so nothing is stored by mistake. Redaction needs the admin key, which is
  separate from the writer key. The commitment alone does not show the value, and
  the secret key is kept out of the database. The limits are written down as
  limitations and tests show them. Storing the real values in another place, with
  its own access rules, and a random salt that is kept in the sensitive table,
  are future improvements.

  ### 11. Export of the records of one resource or one actor
- Ambiguity: The spec asks for an endpoint that exports all records of a
  `resourceId` or an `actorId` as a self-contained bundle, with enough chain
  metadata for the receiver to check on its own that the records were not changed
  since the export. It does not say whether both can be sent, what happens with
  archived or redacted records, how large a bundle may be, who may export, what the
  receiver needs to check it, or how far that check can go.

- Assumption: `GET /audit/export` takes exactly one of `resourceId` and
  `actorId`. Sending both or none returns 400. Any valid key can export, because an
  export only reads. Archived records are included, because an export is meant for
  audit and the history must be complete. A real sensitive value is never included,
  only its commitment. At most `Export:MaxRecords` (10000 by default) records are
  exported, and a larger result returns 400. A scope with no records returns 200
  and an empty bundle. The bundle has a format name, the time of the export, the
  scope, the record count, the records and a `bundleHash`. Each record carries its
  fields, the hashes of the main chain, and an `exportHash`. The `exportHash`
  chain is a plain SHA-256 that links the records of the bundle to each other,
  starting from the genesis value, and `bundleHash` covers the scope, the time, the
  count and the last `exportHash`. The receiver needs no secret key and no database.
  It recomputes `contentHash` of every record from the fields, the `exportHash`
  chain, the count and `bundleHash`. The algorithm is described in the README, and
  the same check is in the code as `BundleVerifier`.

- Reason: The main chain uses a secret key, so the receiver cannot check it, and
  giving the key away would let the receiver forge records. A second chain that
  uses plain SHA-256 can be recomputed by anyone, which is what "check on its own"
  needs. The records of one resource do not follow each other in the main chain
  (the sequences have gaps), so the bundle needs a chain of its own. Archived
  records are part of the history, and the commitment of a sensitive value keeps
  the bundle valid after a redaction.

- Risk: Without a signature, anyone who changes a record can recompute the
  `contentHash`, the `exportHash` chain and `bundleHash`, and the bundle still
  passes. The check can only show that a bundle is consistent, not who made it.
  The receiver also cannot know that the server left a record out, because the
  records of a scope are not numbered. The keyed `recordHash` and `previousHash`
  of the main chain are carried in the bundle, but the receiver cannot check them
  without the key. A large export is read in one request. The export is not
  recorded as an audit event.

- Mitigation: The sender should give `bundleHash` to the receiver through another
  channel, for example in a message or a ticket, and the receiver compares it with
  the one in the file. A signature of `bundleHash` with a private key kept by the
  service, checked with a public key by the receiver, would close the case of a
  rebuilt bundle and is a future improvement. The spec does not ask for a signature.
  The limit on the size of a bundle is a configuration value. Tests show each of
  these limits and mark them as known limitations.