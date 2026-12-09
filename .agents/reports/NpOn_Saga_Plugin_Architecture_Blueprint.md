# NpOn.Saga Plugin-First Architecture Blueprint & Multi-Engine Live Verification Report

> **Document Status:** Expert Architecture Blueprint (Non-Mutating Review — `0` Production Files Modified)  
> **Target Repository:** `d:\LeDucPr\NpOn.Net-V2` (Branch: `driver`, .NET 10)  
> **Reference Baseline:** `D:\LeDucPr\facare-aiot-backend` (`HCare.Saga`, `SagaAttribute.cs`, `HCare.RabbitMqExtMs`)  
> **Live Verification Result:** **7 / 7 PASS** (`45.3061 Seconds`, isolated standalone harness `NpOn.Saga.VerificationHarness` against real PostgreSQL 18.3, ClickHouse 26.3.9.8, ScyllaDB 2026.1.0, MongoDB 8.2.7, MySQL 9.7.0, DuckDB 1.5.6.1, SQLite 10.0.15, and RabbitMQ 3.13.7; MSSQL & YugaByteDB covered via static analysis)  
> **Report Path:** `.agents/reports/NpOn_Saga_Plugin_Architecture_Blueprint.md`  
> **Date:** 2026-12-08

---

## Executive Summary

**`NpOn.Saga`** (*Hệ thống giao dịch phân tán không khóa của NpOn.Net-V2*) currently exists in `d:\LeDucPr\NpOn.Net-V2\Common\Extensions\NpOn.Saga\` as **10 foundational files** containing in-memory primitives (`SagaKeyHasher`, `SagaAuditChannel`, `SagaInboxEntityState`, `SagaEntityAudit`, `SagaConcurrencyConflictException`, `SagaPreExecutionContext<T>`) and an architecture specification (`ARCHITECTURE.md`), with **zero production wiring** across `MicroServices\*`, `Controllers\*`, or UDAL (`Unified Data Access Layer` — *Tầng truy cập dữ liệu hợp nhất*) drivers. Concurrently, `AuthenticationService` (`MicroServices\Account\Service\NpOn.AccountService\Services\AuthenticationService.cs`) dispatches `AccountSaveLoginEvent` and `AccountSaveLogoutEvent` via an in-memory-only `RabbitMqProducer` (`Common\Infrastructures\NpOn.RabbitMqExtMs\Senders\RabbitMqProducer.cs`) that drops events permanently after **2 failed attempts (200 ms)** during a RabbitMQ outage — issuing valid JWTs to clients while losing the corresponding `acc_srv_account_login` database session.

By contrast, the reference implementation in `D:\LeDucPr\facare-aiot-backend` (`Common\Extensions\HCare.Saga`) demonstrates a clean **Plugin-First Saga Architecture** (*Kiến trúc Saga ưu tiên trình cắm*): declarative entity attributes (`[Saga]`, `[SagaVersion]`, `[SagaIgnore]`), **Dynamic IL Emit** (*Sinh mã trung gian IL động lúc chạy*) metadata compilation (`SagaDomainMetadata`), canonical lock/guard ordering to eliminate PostgreSQL `40P01` deadlocks, fluent `baseRepository.WithSaga(...)` service extensions, `SagaOutboxRelayWorker` (`FOR UPDATE SKIP LOCKED`), and non-blocking `SagaAuditFlushWorker` (`NpgsqlBinaryImporter`).

This blueprint synthesizes the `facare-aiot-backend` plugin-first model into **`NpOn.Net-V2`** while introducing **six architectural upgrades beyond the baseline** (solving live defects discovered in both repositories) and backing every claim with **7/7 live multi-engine verification tests** (`45.3061 Seconds`):

1. **Resilient Lazy Async `IRabbitMqConnection` + Bounded `AbortAsync()` Teardown & Atomic Channel Pool**: Fixes `HCare`'s synchronous constructor startup crash, single non-recovering `IChannel`, and `AddQueue` bug, **and** resolves a critical `RabbitMQ.Client 7.1.2` outage discovery where `ConnectionFactory.AutomaticRecoveryEnabled = true` blocks `CreateConnectionAsync` for **`65–126s`** on an unreachable broker (`126.5s` in initial TC-01 runs) plus unguarded `DisposeAsync()` stalls, pool-count TOCTOU race, and sync `.GetAwaiter().GetResult()` in `RabbitMqConnection.cs:38,105,111,123,197-209,475-479`. Setting `AutomaticRecoveryEnabled = false` + `CancellationTokenSource(1500)` + explicit lazy reconnect + `BoundedAbortConnectionAsync`/`BoundedAbortChannelAsync` (`500 ms`) + atomic `Interlocked` + `ConcurrentBag<IChannel>` (`publisherConfirmationsEnabled: true`, `publisherConfirmationTrackingEnabled: true`, `mandatory: true` + `BasicReturnAsync`) cut `TC-01` outage teardown from **`126.5s` to `1.51s`** (`29s` total).
2. **Persistent Transactional Inbox (`saga_inbox_entity_state` + `saga_inbox_dead_letter`)**: Wires causality-guard state (`EvaluateTransitionWithRetry`) directly to PostgreSQL consumers with full `composite_key` collision equality checks (`ConflictRejected` `409/ABORTED`), bounded retry, Dead Letter Queue (**DLQ** — *Hàng đợi thư chết*) quarantine, and `ReplayDeadLetterAsync` un-quarantine workflow.
3. **True Column-Level Pre/Post Delta Extraction via `MERGE ... RETURNING` + IL Delta Comparator**: Replaces `HCare`'s full post-write snapshot (`SagaTransactionBuilder` / `SagaMergeFusionEngine`) with SQL `MERGE ... RETURNING` / `ON CONFLICT ... RETURNING (xmax = 0)` + `IS DISTINCT FROM` DB-computed deltas (required whenever server-computed `[SagaMergeRule]` transforms such as `IncrementOnUpdate` or `PreserveExistingWhenNull` run) and skips `version_id` bump and `saga_outbox` emission on true `EMergeClassification.NoOp`.
4. **Scoped DI + `ISagaRuntimeAccessor` (`AsyncLocal` Fallback)**: Replaces process-global mutable static `SagaRuntimeRegistry` with scoped/DI-safe resolution to eliminate cross-test and multi-tenant leakage.
5. **Canonical DDL Migration (`V001__saga_core.sql`)**: Reconciles the schema drift between `Test\init_saga_schema.sql` (`VARCHAR(64)`), `ARCHITECTURE.md` (`INT2`), and `HCare.Saga` (`[TableLoader]` `VARCHAR(128)`), adding `idx_verify_outbox_causal` (`entity_type, key_hash, outbox_id`) and `PENDING_DLQ` status support.
6. **Unified `IBulkCapableFactoryWrapper` Contract across 7+ UDAL Engines + MongoDB**: Standardizes `.WithSaga(...)`, bulk ingestion, `MERGE` classification, OCC predicates, and read-side reconciliation (`ClickHouse ReplacingMergeTree(version, is_deleted)` + `FINAL`, `ScyllaDB Paxos LWT` + `last_saga_id` idempotency, `MongoDB BulkWriteAsync`, `PostgreSQL`/`YugaByteDB`, `MSSQL`, `MySQL`, `DuckDB`).

### Live Verification Summary (7 / 7 PASS — `45.3061 Seconds`)

| Test ID | Scenario Verified | Target Engines / Brokers | Key Empirical Metric / Outcome |
| :--- | :--- | :--- | :--- |
| **TC-01** | RabbitMQ outage & `AccountSaveLoginEvent` recovery | PostgreSQL 18.3, RabbitMQ 3.13.7 (`docker stop`/`start`) | `29 s` total; Baseline dropped `5/5` (`0` DB rows); Outbox committed `5/5` in `168 ms`, bounded `AbortAsync` teardown took **`1,511 ms`** (down from `126.5s`), reconnected (`ReconnectCount=2`, `PooledChannels=1`), and drained `5/5` confirmed mandatory publishes (`0%` loss) |
| **TC-02** | Inbox idempotency, collision guard, causality DLQ & un-quarantine | PostgreSQL 18.3 | `827 ms`; `v=1` `Applied`, dup `v=1` `DuplicateDropped`, stale base `ConflictRejected (409/ABORTED)`, synthetic `composite_key` collision rejected (`409/ABORTED`), `v=5` deferred `2x` -> `DeadLetter (422/FAILED_PRECONDITION)`, gap `v=2..4` filled & `ReplayDeadLetterAsync` un-quarantined (`is_quarantined=FALSE`, `RESOLVED`) |
| **TC-03** | OCC rollback, 64-bit lock ordering & Scylla LWT `last_saga_id` | PostgreSQL 18.3, ScyllaDB 2026.1.0 | `4 s`; PG: `1` winner (`v=2`), `3` rolled back (`0` leaked outbox, `409/ABORTED`), OCC retry `v=2 -> v=3`, `0` `40P01` deadlocks across `20` opposing 64-bit `pg_advisory_xact_lock` TXs; Scylla LWT: `1` `[applied]=true` (`last_saga_id`), `3` `[applied]=false` (`version=2`) |
| **TC-04** | Stale claim recovery, head-of-line causal order & `PENDING_DLQ` | PostgreSQL 18.3, RabbitMQ 3.13.7 | `1 s`; Stale `>120s` claim (`OutboxId=136`) recovered to `NEW` (`retry_count=1`); head-of-line causal ordering blocked `v2` on `v1` failure; attempts `1..4` stamped `FAILED` + `OutboxRelayTransientFailure (536)`; max-retry channel drop kept `OutboxId=139` in `PENDING_DLQ`, then drained to DLQ & promoted to `DEAD_LETTER (532)` |
| **TC-05** | `MERGE ... RETURNING` delta extraction & isolated audit sink failure | PostgreSQL 18.3 (`NpgsqlBinaryImporter`) | `767 ms`; Audit outage emitted `AuditSinkPartialFailure (534 / HTTP 207 / PARTIAL_FAILURE)` while `9/9` business `MERGE` + Outbox succeeded (`1` `NoOp` skipped `version_id` bump & outbox); recovery flushed `9/9` DB-computed deltas (`5` Inserted, `4` Updated, `balance: 1000->1250`, `[SagaMask]`/`[SagaIgnore]` enforced) |
| **TC-06** | 7-Engine read-side reconciliation & ClickHouse `FINAL` | PG, ClickHouse 26.3, ScyllaDB, MongoDB 8.2, MySQL 9.7, DuckDB 1.5, SQLite 10 | `7 s`; `MultiEngineReconciler` returned `ReconciliationDivergence (533 / 409 / DATA_LOSS)` on ClickHouse raw non-`FINAL` (`35` rows, `VerSum=70`); all `7` engines including ClickHouse `FINAL` matched `Rows=10`, `VersionSum=30`, `Checksum=0x9D16849930B208B4` |
| **TC-07** | Per-field IL Emit & Exact-Allocation vs Zero-Alloc benchmarks | .NET 10 `DynamicMethod` + `ArrayPool<object?>.Shared` | `70 ms`; Verified `EmitVersionTokenGetter` (`Guid`, `long?`, `short`, `NotSupportedException` on `string`), structural `byte[]` `SequenceEqual`, `TEnum`/`Nullable<TEnum>` `Int32` boxing, public fields (`Ldfld`); Pooled **`320,077 ops/sec`** (`G0=0, G1=0, G2=0`, `80.00 B/iter`), Zero-Alloc **`5,088,282 ops/sec`** (`G0=0, G1=0, G2=0`, `ExactAlloc=0 B`) |

---

## Codebase Traceability & `AGENTS.md` Standards Compliance

Every design element in this blueprint adheres strictly to `d:\LeDucPr\NpOn.Net-V2\AGENTS.md`:

| `AGENTS.md` Mandate | Compliance Verification & Design Alignment | Verified Repository Citations |
| :--- | :--- | :--- |
| **Dynamic IL Emit (No Hot-Path Reflection)** (§3) | All attribute inspection (`[Saga]`, `[SagaVersion]`, `[SagaIgnore]`, `[SagaMask]`, `[SagaMergeRule]`) happens **once per type** on cold path; hot-path row extraction, structural delta comparison (`SequenceEqual`), `Enum.GetUnderlyingType` boxing, public field loads (`OpCodes.Ldfld`), and `EmitVersionTokenGetter` / `EmitUnboxedNumericVersionGetter` execute via cached `DynamicMethod` delegates in `WrapperCacheStore` with strict IL stack balancing (`Box`, `Unbox_Any`, `Castclass`, `Pop`). | `Common\Extensions\NpOn.BaseDbFactory\Bulk\BulkDomainRowExtractor.cs:16-344`, `Common\Infrastructures\NpOn.PostgresExtCm\Results\PostgresMappingExtensions.cs:10-293`, `Common\Extensions\NpOn.ICommonDb\DbResults\Extensions\NpOnWrapperResultToObjectExtensions.cs:11-924`, `HCare.Saga\SagaDomainMetadata.cs:16-347` |
| **Central Package Management (CPM)** (§5) | All NuGet package versions reside exclusively in `Directory.Packages.props` (`1-147`). New Saga/RabbitMQ extensions in `NpOn.Saga.csproj` MUST omit `Version="..."` attributes. | `Directory.Packages.props:1-147`, `Common\Extensions\NpOn.Saga\NpOn.Saga.csproj:19-22` |
| **Strongly-Typed Enums & Zero Magic Numbers** (§9) | All states, error contracts, mask modes, and merge rules use strongly-typed `enum` types with English `[Display(Name = "...")]` attributes (`NoOp`, `Inserted`, `Updated`, `New`, `Processing`, `Published`, `DeadLetter`, `ConcurrencyConflict`, `BrokerUnavailable`, etc.). Zero naked integer literals (`0`, `1`, `2`, `-1`) in domain/relay logic. | `Common\Extensions\NpOn.CommonEnums\EMergeClassification.cs:9-25`, `ESagaStatus.cs:8-30`, `ESagaInboxProcessingResult.cs:8-27`, `EErrorCode.cs:3-51`, `HCare.Saga\ESagaOutboxStatus.cs:8-63` |
| **`IndexerMode` UUID v7** (§11) | Primary keys, `SagaId`, `AuditId`, and `MessageId` default to RFC 9562 time-ordered UUID v7 via `IndexerMode.CreateSagaId()`, `IndexerMode.CreateAuditId()`, and `IndexerMode.CreateGuid()`, eliminating PostgreSQL B-Tree page splits. | `Common\Extensions\NpOn.Saga\SagaEntityAudit.cs:13`, `SagaAuditBatch.cs:10`, `Common\Infrastructures\NpOn.RabbitMqExtMs\Senders\RabbitMqProducer.cs:47` |
| **Database Driver Parity** (§10) | `NpOn.Saga` and UDAL extensions maintain symmetric correctness, null-safety (`row.IsNull(c)`), OCC/LWT semantics, and Zero-GC-leak verification across PostgreSQL, YugaByteDB, MSSQL, MySQL, ClickHouse (`FINAL`), Cassandra/ScyllaDB (`22` CQL types), DuckDB, and MongoDB. | `Common\Infrastructures\NpOn.CassandraExtCm\Connections\CassandraDriver.cs:315-373`, `CassandraWrapperResult.cs:261`, `Common\Infrastructures\NpOn.PostgresExtCm\Connections\PostgresDriver.cs:182-343` |
| **Strict Layer Boundaries** (`architecture-analysis`) | `Controllers/NpOn.SSO` remains free of DB drivers (`0` violations verified); microservices access DBs strictly via Unified UDAL and expose Code-First/Schema-First gRPC contracts. | `Controllers\` (`0` Npgsql/SqlConnection/MySql/Mongo references), `Common\Applications\NpOn.CommonApplication\CommonProgram.cs:18-388` |

---

## Section R1 — Codebase Gap Analysis & Superior Design Proposals

### R1.1 Side-by-Side Gap Matrix: `NpOn.Net-V2` vs `facare-aiot-backend`

| Architectural Dimension | `d:\LeDucPr\NpOn.Net-V2` (Current State) | `D:\LeDucPr\facare-aiot-backend` (`HCare.Saga` Baseline) | Identified Gap & Target Resolution |
| :--- | :--- | :--- | :--- |
| **Saga Core & Runtime Workers** | **10 files** in `Common\Extensions\NpOn.Saga`: only `SagaKeyHasher`, `SagaAuditChannel`, `SagaInboxEntityState`, `SagaEntityAudit`, `SagaAuditBatch`, `SagaConcurrencyConflictException`, `SagaPreExecutionContext<T>`, `ESagaEntityType`, `ARCHITECTURE.md`. **0 references** from `MicroServices\*` or `Controllers\*`. | **17 files** in `Common\Extensions\HCare.Saga`: adds `SagaServiceCollectionExtensions`, `SagaRuntimeRegistry`, `SagaTransactionBuilder`, `SagaDomainMetadata`, `SagaOptimisticConcurrencyExecutor`, `SagaOutboxRelayWorker`, `SagaOutboxEvent`, `ESagaOutboxStatus`, `SagaAuditFlushWorker`. | `NpOn.Saga` lacks execution, DI, OCC, Outbox relay, and Audit flush runtime. Port and upgrade the full engine into `NpOn.Saga`. |
| **Declarative Domain Attributes** | Only `[TableLoader]`, `[Pk]`, `[Field]` (`NpOn.HandleFlow\Attributes\`, `NpOn.CommonBaseDomain\Attributes\FieldAttribute.cs`). No Saga attributes exist. | `[Saga(AutoOcc = true)]`, `[SagaVersion("version_id")]`, `[SagaIgnore]`, `ISagaDomain`, `ISagaVersionedDomain`, `ISagaUuidVersionedDomain` (`HCare.CommonBaseDomain\Attributes\SagaAttribute.cs:10-38`, `ISagaDomain.cs:7-24`). | Add `[Saga]`, `[SagaVersion]`, `[SagaIgnore]` **plus** `[SagaMask]` and `[SagaMergeRule]` + `[SagaOutbox]` for per-field IL Emit behavior. |
| **DI & Fluent Extension API** | Only `NpOnDbTransactionPipeline` (`NpOn.CommonScope`), which ignores `ExecuteWithTransaction` command statuses (`:48`) and has no OCC/Outbox/Audit hooks. | `services.AddHCareSaga(...)` (`SagaServiceCollectionExtensions.cs:17-61`) + `baseRepository.WithSaga(...)` / `.WithSagaRetryAsync(...)` (`SagaTransactionBuilder.cs:19-67`) backed by static `SagaRuntimeRegistry`. | Adopt fluent `.WithSaga(...)` unified on `IBulkCapableFactoryWrapper` (with `IPostgresFactoryWrapper` overload) & modular `.AddNpOnSaga().WithPostgreSqlOutbox()...` extensions; replace static `SagaRuntimeRegistry` with scoped `ISagaRuntimeAccessor`. |
| **Dynamic IL Emit Coverage** | Strong row/stream IL Emit in `PostgresMappingExtensions`, `PostgresDriver.QueryAsync<T>`, `NpOnWrapperResultToObjectExtensions`, `BulkDomainRowExtractor`. **Gaps**: `DomainMetadataCache.cs:49-70` & non-Postgres `BaseDomain*Extensions` use `PropertyInfo.GetValue` reflection; `JsonModeWithCache.cs:105,215` uses `DeclaredOnly` (skips inherited properties). | `SagaDomainMetadata.cs:16-347` emits `EmitPropertyGetter` and `EmitSnapshotExtractor` via `DynamicMethod`; `BaseDomainPostgresExtensions.cs:32-462` uses IL Emit; `DomainMetadataCache.cs` remains legacy reflection. | Build unified per-field `CompiledSagaMetadata` (`EmitPooledRowExtractor`, `EmitDeltaExtractor` with structural `SequenceEqual`, `EmitMaskedSnapshotExtractor`, `EmitVersionTokenGetter`, `EmitUnboxedNumericVersionGetter`, `Enum.GetUnderlyingType` boxing, public field `OpCodes.Ldfld`) using `ArrayPool<object?>.Shared` and fix `DeclaredOnly` + reflection leaks. |
| **Outbox Relay Worker** | Does not exist in production (`Test\test-saga-broker-outage.ps1` and `SagaPostgresStressTests.cs` simulate SQL manually). | `SagaOutboxRelayWorker : BackgroundService` (`SagaOutboxRelayWorker.cs:18-459`): `FOR UPDATE SKIP LOCKED`, `BatchSize=100`, `PollIntervalMs=250`, `MaxRetryCount=5`, `StaleProcessingRecoverySeconds=120`, DLX/DLQ. | Implement `SagaOutboxRelayWorker` in `NpOn.Saga` with per-`(entity_type, key_hash)` head-of-line causal ordering (`NOT EXISTS`), `PENDING_DLQ` invariant preservation, and singleton `IRabbitMqConnection.RentPublishChannelAsync()` (confirm-enabled + `mandatory: true`). |
| **Transactional Inbox** | `SagaInboxEntityState` (`SagaInboxEntityState.cs:9-74`) defines pure in-memory `EvaluateTransitionWithRetry`, never persisted or called by any consumer. | `SagaInboxEntityState` (`SagaInboxEntityState.cs:9-64`) also lacks PostgreSQL persistence and consumer wiring. | **Superior upgrade**: Implement `IPostgresSagaInboxStore` + `ISagaInboxProcessor` persisting to `saga_inbox_entity_state` with `composite_key` hash-collision guard, bounded retry, `saga_inbox_dead_letter` quarantine, and `ReplayDeadLetterAsync` un-quarantine workflow. |
| **Audit Pipeline & Delta Extraction** | `SagaAuditChannel` (`SagaAuditChannel.cs:9-71`, note `IsCompleted` never set in `Complete()`) + `SagaMergeFusionEngine.FuseSingle` (`SagaPreExecutionContext.cs:54-100`). No flush worker exists. | `SagaAuditFlushWorker` (`SagaAuditFlushWorker.cs:11-198`) flushes via `BulkCopy` (`NpgsqlBinaryImporter`) + optional ClickHouse archival. **Flaw**: `SagaTransactionBuilder` writes full post-snapshot into `ChangedFieldsJson` rather than column delta! | Implement `SagaAuditFlushWorker` with chronological front re-queue (`LinkedList.AddFirst`) on partial sink outages **and** true SQL `MERGE ... RETURNING` / `ON CONFLICT ... RETURNING` pre/post delta extraction (`NoOp` skips `version_id` bump and `saga_outbox` / audit). |
| **RabbitMQ Connection & `AccountSaveLoginEvent`** | `RabbitMqConnection.cs:24-44` catches startup connect error, adds `RentPublishChannelAsync()` (`:171-195`) + `ReconnectedAsync` + DLX/DLQ, **but** constructor blocks synchronously (`:38`), `CreateConnection()` (`:105,111,123`) calls unbounded `DisposeAsync()`, `ReturnPublishChannel` (`:197-209`) has a lockless `_publishChannelPool.Count < MaxPublishChannelPoolSize` TOCTOU race (`:202`) + sync `channel.Dispose()` (`:208`), `Dispose(bool)` (`:475-479`) calls blocking `.GetAwaiter().GetResult()`, and `AutomaticRecoveryEnabled = true` (`:29`) stalls `CreateConnectionAsync` `65–126s` when unreachable; `RabbitMqProducer.cs:14,144-147` drops `AccountSaveLoginEvent` after 2 attempts (`200 ms`). | `RabbitMqConnection.cs:27` crashes host on startup if RabbitMQ is down (`GetAwaiter().GetResult()` uncaught); single `IChannel` with no reconnect/pooling; `AddQueue` (`:94`) inverted `if (_queueProperties.ContainsKey(_routingKey))`; `RabbitMqProducer.cs:10-47` uses unobserved `Task.Run` fire-and-forget. | Fix `NpOn.RabbitMqConnection`: `AutomaticRecoveryEnabled = false` + `CancellationTokenSource(1500)` + explicit lazy reconnect, `BoundedAbortConnectionAsync`/`BoundedAbortChannelAsync` (`500 ms`), atomic `Interlocked` + `ConcurrentBag<IChannel>` channel pool, and replace `RabbitMqProducer.AddEvent` in `AuthenticationService` with Transactional Outbox (`acc_srv_account` + `saga_outbox`). |
| **Database DDL & `entity_type` Alignment** | `Test\init_saga_schema.sql` uses `entity_type VARCHAR(64)` while `NpOn.Saga\ARCHITECTURE.md:399` and `ESagaEntityType` specify `INT2` (`short`). `SagaAuditChannel` & `SagaEntityAudit` use `ESagaEntityType`. | No `.sql` migration scripts in repo; C# queries use `VARCHAR(128)` (`[TableLoader]` table name) in `saga_outbox.entity_type` and `saga_entity_audit.entity_type_id`. | Provide canonical `V001__saga_core.sql` standardizing `entity_type VARCHAR(128)` + `key_hash BIGINT` (`SagaKeyHasher.Hash64`) + `composite_key` + `idx_verify_outbox_causal` (`entity_type, key_hash, outbox_id`) + `PENDING_DLQ` status. |
| **UDAL Multi-Engine `MERGE`** | 7 bulk-capable engines (`Postgres`, `YugaBytePg`, `Mssql`, `MySql`, `ClickHouse`, `Cassandra/ScyllaDB`, `DuckDB`) + `MongoDB` (`MongoDbDriver`), plus `UniversalDataTransferDialect` (16 `EDb` dialects). **Gap**: `BulkMerge` only returns boolean `SetSuccess()` — no `RETURNING`/`OUTPUT`, no OCC guard, and `BulkCopy`/`BulkMerge` are missing from `IDbFactoryWrapper`. | Primarily PostgreSQL + ClickHouse archival (`HCare.PostgresFactory`, `HCare.ClickHouseFactory`). | Introduce `IBulkCapableFactoryWrapper` / `ISagaMergeCapableWrapper` returning `MergeOutcomeBatch` (classified `Inserted`/`Updated`/`NoOp`/`Conflict` + deltas) across all 7+ engines. |

### R1.2 Six Superior Design Proposals Beyond `facare-aiot-backend` Baseline

1. **Resilient Lazy Async `IRabbitMqConnection` with Atomic Channel Pool & Bounded `AbortAsync()` Teardown**
   - *Problem in `HCare` & `NpOn`*: `HCare.RabbitMqConnection` crashes on startup when RabbitMQ is offline and loses its single `IChannel` permanently after transient disconnects. `NpOn.RabbitMqConnection` improved this with `EnsureConnectedAsync()` and `_publishChannelPool`, **but** still blocks the constructor (`RabbitMqConnection.cs:38`), calls unguarded `DisposeAsync()` (`:105,111,123`), has a pool-count TOCTOU race (`_publishChannelPool.Count < MaxPublishChannelPoolSize` at `:202`) + synchronous `channel.Dispose()` (`:208`), calls blocking `CloseAsync().GetAwaiter().GetResult()` in `Dispose(bool)` (`:475-479`), and sets `AutomaticRecoveryEnabled = true` (`:29`). Live probing of **`RabbitMQ.Client 7.1.2`** during **TC-01** proved that `ConnectionFactory.AutomaticRecoveryEnabled = true` (`AutorecoveringConnection`) blocks `CreateConnectionAsync` for **`65–126s`** when the broker container is stopped (`126.5s` outage teardown in initial runs).
   - *Superior Design*: Remove synchronous `CreateConnection().GetAwaiter().GetResult()` from the constructor; configure `AutomaticRecoveryEnabled = false` + `TopologyRecoveryEnabled = false` + `CancellationTokenSource(1500)` on `CreateConnectionAsync`; drive reconnection via explicit lazy `EnsureConnectedAsync()` + background warm-up; cap stale teardown via `BoundedAbortConnectionAsync` (`connection.AbortAsync(TimeSpan.FromMilliseconds(500))`) and `BoundedAbortChannelAsync` (`500 ms` `Task.WhenAny`); manage the `ConcurrentBag<IChannel>` publish pool with atomic `Interlocked.Increment`/`Decrement` (`_pooledChannelCount`) and `CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true)`; publish with `mandatory: true` + `BasicReturnAsync` handling. Empirically cut `TC-01` outage teardown from **`126.5s` to `1.51s`** (`1,511 ms`).
   - *Trade-off*: First publish after a cold boot incurs one async handshake (~5–15 ms) if background warm-up has not finished, in exchange for **zero startup failure** and **sub-2-second failover**.

2. **Persistent Transactional Inbox (`composite_key` Guard + Un-Quarantine Replay) Wired into Consumers**
   - *Problem in `HCare` & `NpOn`*: Both repos define `SagaInboxEntityState` in memory only; neither persists Inbox state, guards against 64-bit `key_hash` collisions, or un-quarantines entities once missing causal events arrive.
   - *Superior Design*: Introduce `ISagaInboxStore` (`PostgreSQL` primary: `INSERT ... ON CONFLICT (entity_type, key_hash) DO NOTHING` + `SELECT ... FOR UPDATE`) and `SagaInboxConsumerDecorator<TEvent>` wrapping `RabbitMqConsumer<T>` / `KafkaConsumer<T>`. Enforce full `composite_key` string equality (rejecting 64-bit hash collisions with `ConflictRejected` `409/ABORTED`); drop duplicates (`post_version <= last_applied_version`) idempotently; defer causal gaps (`pre_version > last_applied_version`) with bounded retry (`maxRetries = 3`) before quarantining into `saga_inbox_dead_letter` (`422/FAILED_PRECONDITION`); and expose `ReplayDeadLetterAsync` + `allowQuarantinedGapFill` to apply arrived missing versions and un-quarantine (`is_quarantined = FALSE`, `status = 'RESOLVED'`).

3. **True Column-Level Pre/Post Delta Extraction (`MERGE ... RETURNING` + IL Comparator)**
   - *Problem in `HCare`*: `SagaTransactionBuilder` passes `JsonMode.ToJson(snapshot)` into `SagaMergeFusionEngine.FuseSingle`, storing the **entire serialized object** in `changed_fields` (violating `saga-and-audit/SKILL.md §6` Delta-Only standard). Moreover, computing deltas in RAM from `postDomains` breaks whenever server-computed `[SagaMergeRule]` transforms (`IncrementOnUpdate`, `PreserveExistingWhenNull`) mutate values inside SQL.
   - *Superior Design*:
     - **DB-computed `MERGE ... RETURNING` / `ON CONFLICT ... RETURNING`**: Use a PostgreSQL `WITH pre AS (...), upserted AS (INSERT ... ON CONFLICT DO UPDATE SET ... WHERE (<change_predicates>) RETURNING (xmax = 0) AS is_insert, ...)` CTE (or MSSQL `MERGE ... OUTPUT $action, DELETED.*, INSERTED.*`) so post-write values reflect true server-computed state (`target.col + EXCLUDED.col`, `COALESCE(...)`).
     - **In-memory IL-compiled `DeltaExtractor<T>`** (run over DB-returned `preEntity` and `postEntity`, or pre/post RAM snapshots when no server-computed rule applies): zero-reflection `DynamicMethod` with structural `SequenceEqual` (`byte[]`, `ReadOnlyMemory<byte>`, `T[]`), obeying `[SagaIgnore]` and `[SagaMask]`. When `WHERE (<change_predicates>)` evaluates false (true `NoOp`, e.g., only `[SagaIgnore]` fields or zero increments), `hasUpsert == false`, skipping `version_id` bump, skipping `saga_outbox` emission, and classifying as `EMergeClassification.NoOp` (`0` Audit I/O).

4. **Scoped DI + `ISagaRuntimeAccessor` (`AsyncLocal` Fallback) Instead of Global Static `SagaRuntimeRegistry`**
   - *Problem in `HCare`*: `SagaRuntimeRegistry.cs:10-47` stores `Executor`, `AuditChannel`, and `LoggerFactory` in global static fields. In parallel integration tests (`TestServer`) or multi-tenant hosts, one host overwrites another's registry.
   - *Superior Design*: Register `ISagaRuntimeContext` as Scoped/Singleton in DI, bind `AsyncLocal<ISagaRuntimeContext?>` in an HTTP/gRPC/Worker scope middleware/filter, and accept explicit `executor`/`auditChannel` parameters on `WithSaga(...)` with `ISagaRuntimeAccessor` fallback.

5. **Canonical DDL Migration (`V001__saga_core.sql`) Reconciling `entity_type`, Causal Indexes & `PENDING_DLQ`**
   - *Problem*: `Test\init_saga_schema.sql` uses `entity_type VARCHAR(64)`, `NpOn.Saga\ARCHITECTURE.md` uses `INT2`, and `HCare.Saga` uses `VARCHAR(128)` (`[TableLoader]` table name).
   - *Superior Design*: Standardize `entity_type VARCHAR(128)` across `saga_outbox`, `saga_inbox_entity_state`, `saga_inbox_dead_letter`, and `saga_entity_audit` (matching `[TableLoader]` plugin discovery), include `key_hash BIGINT` (`SagaKeyHasher.Hash64`) + `composite_key VARCHAR(128)` for collision-safe lookups, add `idx_verify_outbox_causal (entity_type, key_hash, outbox_id)` for head-of-line causal ordering, and support `'PENDING_DLQ'` in `saga_outbox.status` so `DEAD_LETTER == DLQ` holds across mid-publish broker drops.

6. **Unified `IBulkCapableFactoryWrapper` Contract Across All 7+ UDAL Engines**
   - *Problem*: `IDbFactoryWrapper` (`Common\Extensions\NpOn.BaseDbFactory\Generics\IDbFactoryWrapper.cs:7-22`) lacks `BulkCopy` / `BulkMerge` / `MergeWithAudit`, forcing callers to cast to engine-specific `IPostgresFactoryWrapper`, `IMssqlFactoryWrapper`, etc.
   - *Superior Design*: Define capability interfaces `IBulkCapableFactoryWrapper` and `ISagaMergeCapableWrapper` implemented by PostgreSQL (including `IPostgresFactoryWrapper`), YugaByteDB, MSSQL, MySQL, ClickHouse, Cassandra/ScyllaDB, DuckDB, and MongoDB adapters, returning `SagaMergeBatchResult` (`InsertedCount`, `UpdatedCount`, `NoOpCount`, `ConflictCount`, `AuditRecords`), and expose `.WithSaga(...)` directly on `IBulkCapableFactoryWrapper`.

---

## Section R2 — Plugin-First Static Extension API (`.MethodName(...)`) & Per-Field IL Emit Architecture

### R2.1 Declarative Domain & Per-Field Attributes (`Common.Extensions.NpOn.CommonBaseDomain.Attributes`)

```csharp
namespace Common.Extensions.NpOn.CommonBaseDomain.Attributes;

/// <summary>Marks a domain entity as Saga-managed for OCC, Outbox, and Delta Audit.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class SagaAttribute : Attribute
{
    public bool AutoOcc { get; set; } = true;
    public bool EmitOutboxByDefault { get; set; } = true;
    public bool EmitAuditByDefault { get; set; } = true;
}

/// <summary>Designates the optimistic concurrency version property or public field (long, int, short, Guid, or Nullable&lt;T&gt;).</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
public sealed class SagaVersionAttribute(string columnName = "version_id") : Attribute
{
    public string ColumnName { get; } = string.IsNullOrWhiteSpace(columnName) ? "version_id" : columnName.Trim();
}

/// <summary>Excludes sensitive or bulky fields/properties from Outbox snapshots and Delta Audit payloads.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
public sealed class SagaIgnoreAttribute : Attribute;

/// <summary>Strongly-typed masking modes for PII fields emitted into Audit/Outbox.</summary>
public enum ESagaMaskMode : short
{
    [Display(Name = "None")] None = 0,
    [Display(Name = "Keep Last 4")] KeepLast4 = 1,
    [Display(Name = "Redact All")] RedactAll = 2
}

/// <summary>Applies deterministic PII masking during IL-emitted snapshot and delta extraction.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
public sealed class SagaMaskAttribute(ESagaMaskMode maskMode = ESagaMaskMode.KeepLast4) : Attribute
{
    public ESagaMaskMode MaskMode { get; } = maskMode;
}

/// <summary>Strongly-typed per-field conflict/merge semantics during UDAL MERGE.</summary>
public enum ESagaMergeRule : short
{
    [Display(Name = "Overwrite")] Overwrite = 0,
    [Display(Name = "Preserve Existing When Null")] PreserveExistingWhenNull = 1,
    [Display(Name = "Increment On Update")] IncrementOnUpdate = 2,
    [Display(Name = "Immutable On Update")] ImmutableOnUpdate = 3
}

/// <summary>Configures per-column MERGE behavior compiled into SQL/CQL/MQL builders.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
public sealed class SagaMergeRuleAttribute(ESagaMergeRule rule = ESagaMergeRule.Overwrite) : Attribute
{
    public ESagaMergeRule Rule { get; } = rule;
}

/// <summary>Overrides Outbox event naming and routing key template for a domain class.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class SagaOutboxAttribute(string eventPrefix) : Attribute
{
    public string EventPrefix { get; } = eventPrefix;
}
```

### R2.2 Composable Static DI & Host Builder Extension API (`.MethodName(...)`)

Services and microservice `Program.cs` hosts compose only the capabilities they require through fluent builder extensions:

```csharp
namespace Common.Extensions.NpOn.Saga;

public interface ISagaPluginBuilder
{
    IServiceCollection Services { get; }
}

public interface ISagaFieldPlugin
{
    string PluginName { get; }
    bool CanHandle(SagaColumnDescriptor column);
    object? Transform(SagaColumnDescriptor column, object? rawValue);
}

public static class NpOnSagaServiceCollectionExtensions
{
    public static ISagaPluginBuilder AddNpOnSaga(
        this IServiceCollection services,
        Action<NpOnSagaCoreOptions>? configure = null)
        => /* registers ISagaRuntimeAccessor, SagaOptimisticConcurrencyExecutor, CompiledSagaMetadata warmers */;

    public static ISagaPluginBuilder WithPostgreSqlOutbox(
        this ISagaPluginBuilder builder,
        Action<SagaOutboxOptions>? configure = null) => builder;

    public static ISagaPluginBuilder WithPostgreSqlInbox(
        this ISagaPluginBuilder builder,
        Action<SagaInboxOptions>? configure = null) => builder;

    public static ISagaPluginBuilder WithResilientRabbitMq(
        this ISagaPluginBuilder builder,
        Action<RabbitMqResilienceOptions>? configure = null)
        => /* binds singleton lazy IRabbitMqConnection (AutomaticRecoveryEnabled=false, CTS(1500), BoundedAbortAsync 500ms, atomic Interlocked + ConcurrentBag<IChannel> confirm pool) */;

    public static ISagaPluginBuilder WithSagaOutboxRelay(
        this ISagaPluginBuilder builder,
        Action<SagaOutboxRelayOptions>? configure = null)
        => /* registers SagaOutboxRelayWorker : BackgroundService injecting singleton IRabbitMqConnection */;

    public static ISagaPluginBuilder WithDeltaAudit(
        this ISagaPluginBuilder builder,
        Action<SagaAuditFlushOptions>? configure = null)
        => /* registers bounded SagaAuditChannel(50_000) + SagaAuditFlushWorker (NpgsqlBinaryImporter) */;

    public static ISagaPluginBuilder WithClickHouseAuditArchival(
        this ISagaPluginBuilder builder,
        Action<ClickHouseArchivalOptions>? configure = null)
        => /* registers fail-open ClickHouseBulkCopy sink for ReplacingMergeTree(version) archival */;

    public static ISagaPluginBuilder WithFieldPlugin<TPlugin>(this ISagaPluginBuilder builder)
        where TPlugin : class, ISagaFieldPlugin
        => /* registers custom per-field metadata transformer */;
}
```

**Example Host Composition (`MicroServices\Account\Service\NpOn.AccountService\Program.cs`):**

```csharp
services.AddNpOnSaga(opt => opt.DefaultMaxOccRetries = 3)
    .WithPostgreSqlOutbox()
    .WithPostgreSqlInbox(opt => opt.MaxRetryBeforeDeadLetter = 3)
    .WithResilientRabbitMq(opt => opt.TeardownTimeoutMs = 500)
    .WithSagaOutboxRelay(opt =>
    {
        opt.ExchangeName = "NpOn.AccountService.Saga";
        opt.DeadLetterExchangeName = "NpOn.AccountService.Saga.DLX";
        opt.DeadLetterQueueName = "NpOn.AccountService.Saga.DLQ";
        opt.PollIntervalMs = 200;
        opt.StaleProcessingRecoverySeconds = 120;
    })
    .WithDeltaAudit(opt => opt.FlushIntervalMs = 50)
    .WithClickHouseAuditArchival(opt => opt.FailOpen = true);
```

### R2.3 Fluent Repository & Execution Pipeline Extension API

To unify `WithSaga(...)` across all UDAL engines (matching §R4.2 `IBulkCapableFactoryWrapper`) while preserving zero-cast ergonomics for PostgreSQL-first services (`IPostgresFactoryWrapper : IBulkCapableFactoryWrapper`), `SagaRepositoryExtensions` exposes primary extensions on `IBulkCapableFactoryWrapper` alongside `IPostgresFactoryWrapper` overloads:

```csharp
namespace Common.Extensions.NpOn.Saga;

public static class SagaRepositoryExtensions
{
    // Primary unified UDAL plugin entry point (PostgreSQL, YugaByteDB, MSSQL, MySQL, ClickHouse, ScyllaDB, DuckDB, MongoDB)
    public static SagaTransactionBuilder WithSaga(
        this IBulkCapableFactoryWrapper repository,
        Guid? actorId = null,
        ISagaRuntimeAccessor? runtimeAccessor = null);

    public static SagaTransactionBuilder WithSaga(
        this IBulkCapableFactoryWrapper repository,
        string? actorId,
        ISagaRuntimeAccessor? runtimeAccessor = null);

    // Typed PostgreSQL overloads (delegating to IBulkCapableFactoryWrapper + Postgres advisory lock / RETURNING extensions)
    public static SagaTransactionBuilder WithSaga(
        this IPostgresFactoryWrapper repository,
        Guid? actorId = null,
        ISagaRuntimeAccessor? runtimeAccessor = null);

    public static SagaTransactionBuilder WithSaga(
        this IPostgresFactoryWrapper repository,
        string? actorId,
        ISagaRuntimeAccessor? runtimeAccessor = null);

    public static Task<CommonResponse> WithOccRetryAsync(
        this IBulkCapableFactoryWrapper repository,
        CommonResponse response,
        Func<CancellationToken, Task> operation,
        int maxRetries = 3,
        CancellationToken cancellationToken = default);

    public static Task<CommonResponse> WithOccRetryAsync(
        this IPostgresFactoryWrapper repository,
        CommonResponse response,
        Func<CancellationToken, Task> operation,
        int maxRetries = 3,
        CancellationToken cancellationToken = default);
}

public sealed class SagaTransactionBuilder
{
    // Canonical 64-bit pg_advisory_xact_lock(SagaKeyHasher.Hash64(key)) ordering (never 32-bit hashtext)
    public SagaTransactionBuilder WithLock(params string[] lockKeys);
    public Task<SagaTransactionBuilder> TrackAsync<TDomain>(Guid pkValue, CancellationToken ct = default) where TDomain : BaseDomain;
    public SagaTransactionBuilder TrackVersions<TDomain>(IEnumerable<TDomain> domains) where TDomain : BaseDomain;
    public SagaTransactionBuilder ForEntity<TDomain>(Guid pkValue) where TDomain : BaseDomain;
    public SagaTransactionBuilder Merge<TDomain>(IReadOnlyList<TDomain> domains, bool isUseDefaultWhenNull = false) where TDomain : BaseDomain;
    public SagaTransactionBuilder MergeWithDeltaAudit<TDomain>(IReadOnlyList<TDomain> preSnapshots, IReadOnlyList<TDomain> postDomains) where TDomain : BaseDomain;
    public SagaTransactionBuilder PublishOutboxEvent<TEvent>(string entityType, string entityKey, TEvent @event, long preVersion = 0, long postVersion = 1);
    public SagaTransactionBuilder WithoutOutbox();
    public Task<SagaCommitResult> CommitAsync(CommonResponse response, string? conflictFailMessage = null, CancellationToken ct = default);
    public Task<SagaCommitResult> CommitOrThrowAsync(CancellationToken ct = default);
}
```

### R2.4 Before vs. After Refactoring: `AuthenticationService` (`AccountSaveLoginEvent`)

**Before (`MicroServices\Account\Service\NpOn.AccountService\Services\AuthenticationService.cs:73-99, 253-259, 284-308, 395-401`):**
- `Signup` executes `baseRepository.Add([account])` (`:75`), re-queries DB (`:81-85`), builds JWT, then calls `rabbitMqProducer.AddEvent(new RabbitMqEvent<AccountSaveLoginEvent>(...))` (`:93-96`).
- `Login` builds JWT, fires hardcoded `TrackerTest2WayRequestCommand { Action = "CC" }` (`:238-241`), then calls `rabbitMqProducer.AddEvent(...)` (`:253-256`) **with zero local DB write**. If RabbitMQ is offline > 200 ms, `RabbitMqProducer.PublishAsync` (`:144-147`) drops `AccountSaveLoginEvent` silently.

**After (Plugin-First `.WithSaga(...)` — Zero RabbitMQ/SQL Boilerplate in Business Service):**

```csharp
// Signup: Account insert + AccountSaveLoginEvent committed atomically in ONE Postgres transaction
Account account = new(command);
AccountLoginRModel loginModel = CreateToken(account.ToReadModel(), command.AuthType);
AccountSaveLoginEvent loginEvent = loginModel.ToLoginEvent();

await baseRepository
    .WithSaga(account.Id)
    .Merge([account], isUseDefaultWhenNull: true)
    .PublishOutboxEvent("acc_srv_account_login", loginModel.SessionId, loginEvent, preVersion: 0, postVersion: 1)
    .CommitAsync(response, "account.signup.conflict");

// Login: Even without mutating acc_srv_account, session event is durably persisted to saga_outbox
await baseRepository
    .WithSaga(accountRModel.Id)
    .PublishOutboxEvent("acc_srv_account_login", accountLoginRModel.SessionId, accountLoginRModel.ToLoginEvent())
    .CommitAsync(response, "account.login.outboxFail");
```

Business logic contains **zero** `IRabbitMqProducer`, **zero** raw SQL, **zero** manual `CommandBuilder`, and **zero** `SagaOutboxEvent` construction — while guaranteeing **0% `AccountSaveLoginEvent` loss** even when RabbitMQ is stopped.

### R2.5 Per-Field Dynamic IL Emit Compilation Pipeline (Pooled `320,077 ops/sec`, Pure Zero-Alloc `5,088,282 ops/sec`)

To satisfy `AGENTS.md §3` (prohibiting Reflection on hot paths and preserving IL Evaluation Stack balance), `CompiledSagaMetadata.Resolve<TDomain>()` inspects both **public instance properties** (`PropertyInfo`, emitted via `OpCodes.Callvirt`/`OpCodes.Call`) and **non-compiler-generated public instance fields** (`FieldInfo`, emitted via `OpCodes.Ldfld` — supporting `[Field]`/`[SagaIgnore]` on public fields) **strictly once on first access** (`ConcurrentDictionary<Type, CompiledSagaMetadata>` / `WrapperCacheStore`) and compiles five specialized `DynamicMethod` delegates:

1. **`EmitPooledRowExtractor` (`Action<object, object?[]>`):** Populates a caller-rented `ArrayPool<object?>.Shared` buffer (`object?[]`) directly via `OpCodes.Castclass` -> `EmitMemberLoad` (`Callvirt`/`Call`/`Ldfld`) -> `EmitBoxValueForDbOrPool` -> `OpCodes.Stelem_Ref`. For `TEnum` and `Nullable<TEnum>`, `EmitBoxValueForDbOrPool` explicitly converts and boxes using `Enum.GetUnderlyingType` (matching `Common\Extensions\NpOn.BaseDbFactory\Bulk\BulkDomainRowExtractor.cs:278-305` so every DB driver receives a primitive integer rather than a boxed enum object).
2. **`EmitDeltaExtractor` (`Action<object, object, List<SagaFieldDelta>>`):** Emits an unrolled member-by-member comparison loop over non-`[SagaIgnore]` properties and public fields:
   - Reads `oldVal` and `newVal` from pre- and post-domain instances via `EmitMemberLoad`.
   - Uses **structural `SequenceEqual`** for `byte[]` (`MemoryExtensions.SequenceEqual`), `ReadOnlyMemory<byte>` (`MemoryExtensions.SequenceEqual`), and 1D arrays `T[]` (`Enumerable.SequenceEqual`) — eliminating false-positive deltas on distinct array instances with identical contents — and `EqualityComparer<T>.Default.Equals` for all other types.
   - Branches (`OpCodes.Brtrue`) over unchanged columns.
   - When changed, pushes `columnName`, `oldVal`, `newVal`, and compile-time constant `(int)column.MaskMode` (`OpCodes.Ldc_I4`), then calls `RecordDelta(...)` (which enforces `[SagaMask(KeepLast4 | RedactAll)]` without runtime reflection).
3. **`EmitMaskedSnapshotExtractor` (`Action<object, Dictionary<string, object?>>`):** Emits direct property/field reads excluding `[SagaIgnore]`, applying `EmitBoxValueForDbOrPool` (`Enum.GetUnderlyingType`) and baking `[SagaMask]` constants directly into the IL stream.
4. **`EmitVersionTokenGetter` (`Func<object, object?>`) & `EmitBoxedMemberGetter` (`[Pk]`):** `EmitVersionTokenGetter` validates `[SagaVersion]` member types **at cold-path compile time** (`IsSupportedVersionType`: `long`, `int`, `short`, `long?`, `int?`, `short?`, `Guid`, `Guid?`) and immediately throws **`NotSupportedException`** for unsupported types (e.g., `string`), preventing silent CLR stack corruption. Validated `int`/`short` values widen via `OpCodes.Conv_I8` before `OpCodes.Box`; `Nullable<T>` branches cleanly on `HasValue` (`Ldnull` vs `Box`).
5. **`EmitUnboxedNumericVersionGetter` (`Func<object, long>`):** Emits a dedicated unboxed getter for non-nullable numeric versions (`long`, `int`, `short`) with zero boxing (`OpCodes.Conv_I8` -> `OpCodes.Ret`), maintaining exact evaluation stack depth (`0` leftover items at `OpCodes.Ret`).

**Allocation Transparency (`GC.GetAllocatedBytesForCurrentThread()` vs Ephemeral Gen0):**
- **Pooled `object?[]` Driver Boundary (`PooledRowExtractor` + `DeltaExtractor`):** `10,000` iterations in `31.242 ms` (**`320,077 ops/sec`**), **`G0=0, G1=0, G2=0`**, and exact managed allocation = **`800,000 B` (`80.00 B/iter`)** — strictly caused by `OpCodes.Box` of value-type fields (`Guid + 2xInt64`) into the `object?[]` driver buffer boundary (masked from `G0` only because `0.80 MB` fits below .NET 10's ephemeral Gen0 threshold).
- **Pure Zero-Allocation Unboxed IL Path (`EmitUnboxedNumericVersionGetter` + `DeltaExtractor` no-change + Span `SagaKeyHasher.Hash64`):** `10,000` iterations in `1.965 ms` (**`5,088,282 ops/sec`**), **`G0=0, G1=0, G2=0`**, and **`ExactAlloc = 0 B`**.

#### Mermaid Diagram (a): Plugin-First Static Extension & Singleton RabbitMQ Startup DI Topology

```mermaid
flowchart LR
    Host["Microservice Host Startup<br/>CommonProgram / AccountService"] -->|"services.AddNpOnSaga()"| Core["ISagaPluginBuilder<br/>NpOn.Saga Core DI"]
    Core -->|".WithPostgreSqlOutbox()"| OutboxStore["IPostgresSagaOutboxStore<br/>saga_outbox"]
    Core -->|".WithPostgreSqlInbox()"| InboxStore["IPostgresSagaInboxStore<br/>saga_inbox_entity_state + DLQ"]
    Core -->|".WithDeltaAudit()"| AuditChan["SagaAuditChannel<br/>Bounded 50,000 + AuditFlushWorker"]
    Core -->|".WithClickHouseAuditArchival()"| ChArch["ClickHouseBulkCopy Sink<br/>ReplacingMergeTree(version)"]
    Core -->|".WithResilientRabbitMq()"| RmqConn["Singleton IRabbitMqConnection<br/>AutoRecovery=false + BoundedAbortAsync + Pool"]
    Core -->|".WithSagaOutboxRelay()"| Relay["SagaOutboxRelayWorker<br/>BackgroundService"]
    RmqConn -->|"Injected Singleton<br/>RentPublishChannelAsync()"| Relay
    RmqConn -->|"CreateConsumerChannelAsync()<br/>EnsureConnectedAsync"| Consumers["RabbitMqConsumer + SagaInboxDecorator<br/>AccountSaveLoginConsumer"]
    Svc["Business Service<br/>AuthenticationService / OrderService"] -->|"IBulkCapableFactoryWrapper.WithSaga()"| Builder["SagaTransactionBuilder<br/>ISagaRuntimeAccessor"]
    Builder -->|"Cold-path 1x"| IlCache["CompiledSagaMetadata<br/>DynamicMethod + WrapperCacheStore"]
    Builder -->|"Atomic Local Tx"| PgDb["PostgreSQL Business + saga_outbox"]
    Builder -->|"Post-Commit 0.002ms"| AuditChan
```

#### Mermaid Diagram (c): Per-Field Attribute + Dynamic IL Emit Metadata Compilation & Hot-Path Pipeline

```mermaid
flowchart TB
    Domain["Domain Class with Attributes<br/>[Saga] [TableLoader] [Pk] [SagaVersion]<br/>[SagaIgnore] [SagaMask] [SagaMergeRule]"] --> ColdCheck{"WrapperCacheStore<br/>Type Cached?"}
    ColdCheck -->|"Miss - Cold Path 1x"| Reflect["Inspect Properties &amp; Public Fields<br/>Build SagaColumnDescriptor[]"]
    Reflect --> Emit1["DynamicMethod: EmitPooledRowExtractor<br/>Callvirt/Ldfld + Enum Underlying Box + Stelem_Ref"]
    Reflect --> Emit2["DynamicMethod: EmitDeltaExtractor<br/>SequenceEqual byte[]/T[] + MaskMode + Skip Ignore"]
    Reflect --> Emit3["DynamicMethod: EmitMaskedSnapshotExtractor<br/>Filter [SagaIgnore] + Apply [SagaMask]"]
    Reflect --> Emit4["DynamicMethod: EmitVersionTokenGetter &amp;<br/>EmitUnboxedNumericVersionGetter (0 B)"]
    Emit1 --> StoreCache["Store CompiledSagaMetadata<br/>in ConcurrentDictionary / WrapperCacheStore"]
    Emit2 --> StoreCache
    Emit3 --> StoreCache
    Emit4 --> StoreCache
    ColdCheck -->|"Hit - Hot Path"| HotExec["Execute Cached Delegates<br/>0 Reflection Calls"]
    StoreCache --> HotExec
    HotExec --> RentArr["ArrayPool&lt;object?&gt;.Shared.Rent(colCount)"]
    RentArr --> UdalCopy["UDAL BinaryCopy / BulkMerge<br/>NpgsqlBinaryImporter / SqlBulkCopy"]
    HotExec --> DeltaOut["List&lt;SagaFieldDelta&gt;<br/>Only Changed Columns + Masked PII"]
    DeltaOut --> NoOpCheck{"Deltas Empty?"}
    NoOpCheck -->|"Yes"| SkipAudit["EMergeClassification.NoOp<br/>0 Bytes Audit I/O"]
    NoOpCheck -->|"No"| EnqueueAudit["Push to SagaAuditChannel<br/>Return ArrayPool Buffer"]
```

---

## Section R3 — Isolated Write-Failure Flow & Startup Singleton RabbitMQ Architecture

### R3.1 Startup Injection of Singleton `IRabbitMqConnection` & Non-Blocking Boot

In `NpOn.Net-V2`, `IRabbitMqConnection` MUST be registered as a **Singleton** via `.WithResilientRabbitMq(...)` and injected into both `SagaOutboxRelayWorker` (`BackgroundService`) and `RabbitMqConsumer<T>` instances without blocking Kestrel startup:

1. **Zero Blocking in Constructor & `AutomaticRecoveryEnabled = false`**: Live verification against **`RabbitMQ.Client 7.1.2`** uncovered that `ConnectionFactory.AutomaticRecoveryEnabled = true` (`AutorecoveringConnection`) blocks `CreateConnectionAsync` for **`65–126s`** when a broker is unreachable (`126.5s` outage teardown in initial `TC-01` runs). Therefore, `RabbitMqConnection` MUST NOT block in its constructor (`CreateConnection().GetAwaiter().GetResult()` removed) and MUST configure `AutomaticRecoveryEnabled = false`, `TopologyRecoveryEnabled = false`, `RequestedConnectionTimeout = TimeSpan.FromMilliseconds(1000)`, and pass a `CancellationTokenSource(1500)` into `CreateConnectionAsync`, delegating recovery to explicit lazy `EnsureConnectedAsync()` + background warm-up.
2. **Bounded Dead-Socket Teardown (`BoundedAbortConnectionAsync` / `BoundedAbortChannelAsync`)**: Fixing the live `60–126s` dead-TCP stall (`RabbitMqConnection.cs:105,111,123` and sync `Dispose(bool)` `:475-479`), stale channels and connections are torn down using `BoundedAbortChannelAsync` (`CancellationTokenSource(500)` + `Task.WhenAny(..., Task.Delay(500))`) and `BoundedAbortConnectionAsync` (`connection.AbortAsync(TimeSpan.FromMilliseconds(500))` + `Task.WhenAny`). Empirically, this cut `TC-01` outage teardown from **`126.5s` to `1.51s` (`1,511 ms`)** (`29s` total test time including Docker stop/start).
3. **Atomic `Interlocked` + `ConcurrentBag<IChannel>` Pool with Publisher Confirms & `mandatory: true`**: Eliminating the lockless `_publishChannelPool.Count < MaxPublishChannelPoolSize` TOCTOU race and synchronous `channel.Dispose()` (`RabbitMqConnection.cs:197-209`), `RentPublishChannelAsync()` and `ReturnPublishChannelAsync()` track pool capacity atomically via `Interlocked.Increment`/`Decrement` (`_pooledChannelCount`) over `ConcurrentBag<IChannel>`. Channels are created with `CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true)`. `SagaOutboxRelayWorker` publishes with `mandatory: true` + `BasicReturnAsync` listener and marks a `saga_outbox` row `PUBLISHED` **only after** Broker ACK without `Basic.Return`.
4. **Resilient Topology Replay**: `_registeredQueues` (`ConcurrentDictionary`) re-declares Exchanges, Queues, and DLX/DLQ bindings idempotently inside `EnsureConnectedAsync()` / `ProcessBatchAsync()` and invokes `ReconnectedAsync` so consumers resume immediately after broker restart.

### R3.2 Isolated Write-Failure Architecture (`AccountSaveLoginEvent`, Causal Ordering & `PENDING_DLQ`)

When RabbitMQ is down (`docker stop`), unreachable due to network partition, or experiencing transient packet loss:

1. **Synchronous Business Request Path (Zero Broker Dependency)**:
   - `AuthenticationService.Signup` / `Login` / `RefreshToken` / `LogOut` opens a local PostgreSQL transaction via `.WithSaga(...)` (using 64-bit `pg_advisory_xact_lock(SagaKeyHasher.Hash64(key))` ordered canonically — **never** 32-bit `hashtext(...)` which suffers ~50% collision probability at ~77K keys).
   - Business entity mutation (`acc_srv_account` or OCC version bump) and `INSERT INTO public.saga_outbox (..., status = 'NEW')` commit **atomically**.
   - Client immediately receives JWT + `CommonResponse<AccountLoginRModel>` (`168 ms` for 1 Signup + 4 Logins in `TC-01`) — **100% isolated from RabbitMQ availability**.
2. **Outbox Relay Worker Outage, Causal Head-of-Line Ordering & `PENDING_DLQ` Loop (`SagaOutboxRelayWorker`)**:
   - Before claiming rows, `RelayWorker` calls `RentPublishChannelAsync()` (`EnsureConnectedAsync()` + `1500 ms` connect timeout / `500 ms` `BoundedAbort`). While the broker is down, **no rows are claimed** (`status` remains `'NEW'`, `retry_count = 0`).
   - **Per-`(entity_type, key_hash)` Head-of-Line Causal Ordering**: Claims `NEW` / `FAILED` / `PENDING_DLQ` rows (`FOR UPDATE OF o SKIP LOCKED`) **only when no earlier row for the same `(entity_type, key_hash)` is still pending**:
     `NOT EXISTS (SELECT 1 FROM saga_outbox p WHERE p.entity_type = o.entity_type AND p.key_hash = o.key_hash AND p.outbox_id < o.outbox_id AND p.status IN ('NEW', 'PROCESSING', 'FAILED', 'PENDING_DLQ'))`.
     A failed `v1` blocks `v2` from publishing out of order.
   - **Transient vs. Max-Retry vs. `PENDING_DLQ`**: Attempts `1..(MaxRetryCount - 1)` stamp `status = 'FAILED'` + `OutboxRelayTransientFailure (536)` (not `532`). Orphaned `'PROCESSING'` rows older than `StaleProcessingRecoverySeconds = 120` are swept back to `'NEW'` with `retry_count + 1`. On `retry_count >= MaxRetryCount (5)`, the relay attempts `TryPublishToDlqAsync(..., mandatory: true)`: if Broker ACK succeeds, it promotes the row to `'DEAD_LETTER'` + `OutboxRelayMaxRetriesExceeded (532)`; if the broker drops mid-publish, it marks `'PENDING_DLQ'` + `BrokerUnavailable (516)` so `saga_outbox(status = 'DEAD_LETTER') == RabbitMQ DLQ` holds strictly until the next healthy poll drains `PENDING_DLQ`.
3. **Consumer Idempotency, `composite_key` Collision Guard, Un-Quarantine & Isolated Audit Failure**:
   - `AccountSaveLoginConsumer` evaluates `saga_inbox_entity_state` (`INSERT ... ON CONFLICT (entity_type, key_hash) DO NOTHING` + `SELECT ... FOR UPDATE`), verifies full `composite_key` string equality (rejecting 64-bit hash collisions with `ConflictRejected` `409/ABORTED`), drops duplicates (`DuplicateDropped`), and quarantines exhausted causal gaps (`>= 3` retries) into `saga_inbox_dead_letter` (`422/FAILED_PRECONDITION`).
   - Once missing versions arrive (`allowQuarantinedGapFill: true`), `ReplayDeadLetterAsync` verifies `last_applied_version == expectedPreVersion`, executes the queued mutation, resets `is_quarantined = FALSE`, and marks `saga_inbox_dead_letter.status = 'RESOLVED'`.
   - Meanwhile, `SagaAuditFlushWorker` drains `SagaAuditChannel` asynchronously via `NpgsqlBinaryImporter`. On partial sink failure, failed batches are re-inserted at the **front** of `_retryBuffer` (`LinkedList.AddFirst`) to preserve strict chronological order and emit `AuditSinkPartialFailure (534 / HTTP 207 / PARTIAL_FAILURE)` without affecting business transactions or outbox relay.

#### Mermaid Diagram (b): Isolated Write-Failure & RabbitMQ Outage/Recovery Sequence (`AccountSaveLoginEvent`)

```mermaid
sequenceDiagram
    autonumber
    participant Client as Web / Mobile Client
    participant SSO as NpOn.SSO Gateway
    participant Auth as AccountService<br/>AuthenticationService
    participant PG as PostgreSQL<br/>Account + saga_outbox
    participant Relay as SagaOutboxRelayWorker<br/>(Singleton IRabbitMqConnection)
    participant RMQ as RabbitMQ Broker<br/>+ DLX / DLQ
    participant Consumer as AccountSaveLoginConsumer<br/>+ SagaInboxProcessor

    Note over RMQ: CHAOS: RabbitMQ Container Stopped (Port 25672 Unreachable)
    Client->>SSO: POST /api/account/login or signup
    SSO->>Auth: gRPC LoginAsync / SignupAsync
    Auth->>PG: BEGIN TX: 64-bit pg_advisory_xact_lock + Upsert + saga_outbox('NEW')
    PG-->>Auth: COMMIT OK (Atomic)
    Auth-->>SSO: JWT + AccountLoginRModel (0ms broker wait)
    SSO-->>Client: 200 OK (JWT Issued, Outbox Durable)

    loop Outage Window (AutoRecovery=false, CTS=1500ms)
        Relay->>RMQ: EnsureConnectedAsync() + BoundedAbortAsync(500ms)
        RMQ--xRelay: BrokerUnreachableException (1.51s bounded)
        Note over Relay,PG: Skip FOR UPDATE SKIP LOCKED claim;<br/>AccountSaveLoginEvent stays safe as status='NEW'
    end

    Note over RMQ: RECOVERY: RabbitMQ Container Restarted
    Relay->>RMQ: EnsureConnectedAsync() -> Re-declare Exchanges/DLX/Queues
    RMQ-->>Relay: Connected (Atomic Pooled Confirm Channels ON)
    Relay->>PG: Claim head-of-line (NOT EXISTS earlier pending) FOR UPDATE SKIP LOCKED
    PG-->>Relay: Claim Batch -> status='PROCESSING'
    Relay->>RMQ: BasicPublishAsync(AccountSaveLoginEvent, mandatory=true + BasicReturnAsync)
    RMQ-->>Relay: Broker ACK (Confirmed)
    Relay->>PG: UPDATE saga_outbox SET status='PUBLISHED', published_at=NOW()

    RMQ->>Consumer: Deliver AccountSaveLoginEvent (MessageId, PreVer, PostVer)
    Consumer->>PG: Lock saga_inbox_entity_state + verify composite_key == incoming
    alt Valid Causal Transition
        Consumer->>PG: TX: Upsert acc_srv_account_login + Update Inbox State
        Consumer-->>RMQ: BasicAckAsync()
    else Duplicate (post_ver <= last_applied)
        Consumer-->>RMQ: BasicAckAsync() (Idempotent DuplicateDropped)
    else Hash Collision or Stale Base (pre_ver < last_applied)
        Consumer-->>RMQ: ConflictRejected (409 / ABORTED)
    else Exhausted Causal Gap (>= 3 retries)
        Consumer->>PG: Insert saga_inbox_dead_letter + is_quarantined=TRUE
        Consumer-->>RMQ: BasicRejectAsync(requeue=false) -> DLX/DLQ
    end
```

---

## Section R4 — Source & Audit Mutation/Reconciliation via `MERGE` (PostgreSQL Outbox/OCC + 7-Engine UDAL Compatibility)

### R4.1 PostgreSQL Outbox/OCC Staging `MERGE ... RETURNING` & Pre/Post Delta Extraction

To inspect, mutate, and reconcile source records with `saga_entity_audit` in minimal round-trips — **without** computing fabricated deltas in RAM when server-side `[SagaMergeRule]` expressions execute:

1. **Phase 1 (Pre-Execution RAM Extraction via IL Emit)**:
   - `BulkDomainRowExtractor` / `CompiledSagaMetadata` rents `ArrayPool<object?>.Shared` buffers (`SagaPreExecutionContext<T>`) and streams source rows into a transaction-scoped staging table (`CREATE TEMP TABLE _npon_stg_... ON COMMIT DROP`) via `NpgsqlBinaryImporter` (`COPY ... FROM STDIN (FORMAT BINARY)`).
2. **Phase 2 (Single-Pass `MERGE ... RETURNING` / `ON CONFLICT ... RETURNING` + `NoOp` Guard)**:
   - On PostgreSQL (and YugaByteDB), a CTE (`SagaPostgresMergeExecutor`) captures pre-mutation columns (`WITH pre AS (...)`), executes `INSERT INTO target ... ON CONFLICT (pk) DO UPDATE SET ... WHERE (<change_predicates>) RETURNING (xmax = 0) AS is_insert, <cols>` (or PG15+ `MERGE INTO target USING _stg ... WHEN MATCHED AND target.version_id = stg.expected_version AND (<change_predicates>) THEN UPDATE ... RETURNING ...`), and joins `anchor LEFT JOIN pre ON TRUE LEFT JOIN upserted u ON TRUE`:
     - **DB-Computed Post State**: Because server-computed `[SagaMergeRule]` transforms (`IncrementOnUpdate`: `target.col + EXCLUDED.col`; `PreserveExistingWhenNull`: `COALESCE(EXCLUDED.col, target.col)`) mutate columns inside SQL, pre/post deltas **MUST** be extracted from the SQL `MERGE ... RETURNING` / `ON CONFLICT ... RETURNING` output (`pre` vs `upserted` DB-returned values) rather than pre-write RAM `postDomains`.
     - **True `NoOp` Suppression**: When `WHERE (<change_predicates>)` evaluates false (e.g., only `[SagaIgnore]` fields changed, `PreserveExistingWhenNull` received `NULL`, or `IncrementOnUpdate` received `0`), `upserted` returns no row (`hasUpsert == false`): PostgreSQL **skips `version_id` bump**, the transaction **skips `saga_outbox` emission**, and `ExecuteMergeWithDbDeltasAsync` returns `EMergeClassification.NoOp` (`0` Audit I/O).
     - **OCC Conflict**: If OCC fails (`affected_rows == 0` when `expected_version` mismatches), `SagaOptimisticConcurrencyExecutor` forces transaction rollback (`0` outbox rows leaked, `0` audit rows enqueued) and raises `SagaConcurrencyConflictException` (`HTTP 409` / `gRPC ABORTED`).
3. **Field-Level Transform Rules (`[SagaMask]`, `[SagaMergeRule]`)**:
   - `[SagaMergeRule(PreserveExistingWhenNull)]` compiles `COALESCE(EXCLUDED.col, target.col)` and predicate `(EXCLUDED.col IS NOT NULL AND target.col IS DISTINCT FROM EXCLUDED.col)`.
   - `[SagaMergeRule(IncrementOnUpdate)]` compiles `target.col + EXCLUDED.col` and predicate `EXCLUDED.col IS DISTINCT FROM 0`.
   - `[SagaMask(KeepLast4)]` / `[SagaIgnore]` transform/omit values inside IL `EmitDeltaExtractor` (run over DB-returned `preEntity` vs `postEntity`) **before** pushing `SagaEntityAudit` into `SagaAuditChannel`.

### R4.2 Complete 7-Engine + MongoDB UDAL `MERGE` / OCC / Reconciliation Matrix

All factory wrappers implement the unified `IBulkCapableFactoryWrapper` contract so `.WithSaga(...)` composes identically across engines:

| # | Engine (`EDb`) | UDAL Driver & Factory (`NpOn.Net-V2`) | Native `MERGE` / Upsert Mechanism | OCC / CAS Guard & Concurrency Behavior | Insert vs. Update / Delta Classification | Read-Side Cross-Check Invariant & Operational Guidance |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **1** | **PostgreSQL** *(Primary Outbox/OCC)* | `PostgresDriver` (`BinaryMergeAsync`) + `IPostgresFactoryWrapper` (`: IBulkCapableFactoryWrapper`) | `CREATE TEMP TABLE ON COMMIT DROP` + `NpgsqlBinaryImporter` + `WITH pre AS (...) INSERT ... ON CONFLICT DO UPDATE ... WHERE (<change_predicates>)` | `WHERE target.version = @expected` + 64-bit `pg_advisory_xact_lock(SagaKeyHasher.Hash64)` in canonical `(table, pk)` order | `RETURNING (xmax = 0) AS is_insert` + DB-returned `pre` vs `upserted` fed into IL `EmitDeltaExtractor` (`NoOp` skips `version_id` & `saga_outbox`) | Exact ACID snapshot (`Count`, `SUM(version)`, FNV/XOR `Checksum`) — Source of Truth (**SoT**) |
| **2** | **YugaByteDB** *(Static Analysis)* | `YugaByteDriver` (`: PostgresDriver`) + `IYugaByteFactoryWrapper` | Inherits `NpgsqlBinaryImporter` + `INSERT ... ON CONFLICT DO UPDATE` (`Load Balance=true`) | Distributed Raft consensus + `WHERE target.version = @expected` (handles `40001` serialization retry) | `RETURNING (xmax = 0) AS is_insert` (PG-wire compatible) | Linearizable read matches PG SoT (`YugaByteDriver` must not hide `CreateFailResult` with `new`) |
| **3** | **MSSQL** *(Static Analysis)* | `MssqlDriver` (`BulkMergeAsync`) + `IMssqlFactoryWrapper` | `SELECT TOP 0 INTO #stg` + `SqlBulkCopy` (`EnableStreaming=true`) + atomic `MERGE INTO T USING #stg S` | `WHEN MATCHED AND T.version = S.expected_version THEN UPDATE ...` | `OUTPUT $action, DELETED.*, INSERTED.*` (`'INSERT'` vs `'UPDATE'`; `NoOp` suppressed) | `READ_COMMITTED_SNAPSHOT` / `SERIALIZABLE` count & checksum parity with PG |
| **4** | **MySQL 8+/9+** | `MySqlDriver` (`BulkMergeAsync`) + `IMySqlFactoryWrapper` | `CREATE TEMPORARY TABLE LIKE` + `MySqlBulkCopy` (`AllowLoadLocalInfile=true`) + `INSERT ... ON DUPLICATE KEY UPDATE` | `version = IF(version = @expected, version + 1, SIGNAL/rollback)` or conditional `UPDATE` pre-check | Wire `affected_rows`: `1` = Insert, `2` = Update, `0` = No-op (note `CLIENT_FOUND_ROWS`) | InnoDB repeatable-read snapshot parity (`Rows`, `VersionSum`, `Checksum`) |
| **5** | **ClickHouse** | `ClickHouseDriver` (`BulkInsertAsync`) + `IClickHouseFactoryWrapper` | Append-only `ClickHouseBulkCopy` (RowBinary) into `ReplacingMergeTree(version, is_deleted)` | Monotonic `version` (`UInt64`) + `is_deleted UInt8` soft-delete tombstone (`0`/`1`); no in-place update — higher `version` supersedes older parts during background merges | Append-only insert (`EMergeClassification` supplied from Phase 1/Source SoT) | **MANDATORY `FINAL`** (`SELECT ... FROM tbl FINAL WHERE is_deleted = 0` or `argMax(..., version)`). **Operational Guidance**: Use soft-delete `is_deleted` tombstones rather than async `ALTER TABLE ... DELETE` (which introduces mutation lag while parts rewrite); note that `FINAL` executes merge-on-read CPU/memory overhead proportional to unmerged part count — bound scans by partition/primary key or use `argMax` pre-aggregations on hot analytical paths |
| **6** | **Cassandra / ScyllaDB** | `CassandraDriver` (`BulkInsertAsync`) + `ICassandraFactoryWrapper` | Cached `PreparedStatement` + `SemaphoreSlim(64)` bounded async fan-out (CQL `INSERT` is native upsert) | **Paxos LWT**: `UPDATE ... SET version = ?, last_saga_id = ? WHERE pk = ? IF version = ?` (`LocalSerial`). **Idempotency Check**: On `WriteTimeoutException` retry, if `[applied] = false`, query `SELECT version, last_saga_id` (`LocalSerial`/`LocalQuorum`) and treat `last_saga_id == writerSagaId` as already-applied instead of false OCC conflict (**TC-03**) | LWT result row `[applied]` (`true` = applied, `false` returns existing `version` for `SagaConcurrencyConflictException` unless `last_saga_id` matches) | `ConsistencyLevel.LocalQuorum` (after LWT `Serial`/`LocalSerial` write) matches PG SoT |
| **7** | **DuckDB** *(Embedded OLAP)* | `DuckDbDriver` (`BulkMergeAsync`) *(add `IDuckDbFactoryWrapper`)* | `CREATE TEMP TABLE AS ... WHERE 1=0` + `DuckDBAppender` + `INSERT OR REPLACE INTO target SELECT * FROM stg` | Single-writer file/in-memory ACID transaction + conditional staging pre-filter (`WHERE target.version = stg.expected_version`) | Pre/post staging `LEFT JOIN` classifies `Inserted` vs `Updated` vs `NoOp` | Direct embedded SQL snapshot parity (`Rows`, `VersionSum`, `Checksum`) |
| **8** | **MongoDB** | `MongoDbDriver` (`ExecBulkWrite`) *(add `IMongoDbFactoryWrapper`)* | `collection.BulkWriteAsync` with `UpdateOneModel<BsonDocument>(filter, update) { IsUpsert = true }` | Filter `{ _id: id, version: expectedVersion }` (or `expectedVersion == 0` upsert with unique `_id` guard) | `BulkWriteResult.UpsertedIds` (Inserts) vs `ModifiedCount` (Updates) vs `MatchedCount - ModifiedCount` (NoOp) | `ReadConcern.Majority` + sorted `_id` projection parity with PG SoT |

#### Mermaid Diagram (d): `MERGE` Source-to-Audit Delta/Mutation Flow across PostgreSQL Outbox/OCC & 7-Engine UDAL Targets

```mermaid
flowchart LR
    Src["Domain Batch<br/>[SagaMergeRule] Metadata"] --> IlExtract["CompiledSagaMetadata<br/>ArrayPool + DynamicMethod"]
    IlExtract -->|"PostgreSQL / YugaByte"| PgStg["WITH pre CTE + NpgsqlBinaryImporter<br/>ON CONFLICT / MERGE WHERE (change_predicates)"]
    PgStg -->|"Affected == 0 on OCC"| Rollback["Tx Rollback + 0 Leaked Outbox<br/>Throw SagaConcurrencyConflictException (409)"]
    PgStg -->|"RETURNING (xmax = 0), pre, upserted"| Fusion["DB-Returned Delta + IL Extractor<br/>Classify Inserted / Updated / NoOp"]
    PgStg -->|"Inserted / Updated Only<br/>(NoOp Skipped)"| OutboxTbl["public.saga_outbox<br/>(status = 'NEW')"]

    Fusion -->|"NoOp (0 Version Bump)"| DropAudit["Suppress Outbox &amp; Audit I/O"]
    Fusion -->|"Inserted / Updated"| AuditCh["SagaAuditChannel<br/>(Lock-Free 0.002ms)"]
    AuditCh --> FlushW["SagaAuditFlushWorker<br/>Front-Requeue Retry Buffer (534 / 207)"]
    FlushW -->|"Primary BinaryCopy"| PgAudit["PostgreSQL saga_entity_audit"]
    FlushW -->|"Fail-Open Archival"| ChAudit["ClickHouse ReplacingMergeTree(version, is_deleted)"]

    OutboxTbl -->|"Relay / Transfer Hub"| Targets["UDAL 7-Engine Targets<br/>MSSQL OUTPUT $action | MySQL BulkCopy<br/>Scylla Paxos LWT (last_saga_id) | Mongo BulkWrite | DuckDB"]
    Targets -->|"Read Reconciliation<br/>ClickHouse FINAL / is_deleted=0"| Reconcile["MultiEngineReconciler<br/>RowCount + VersionSum + Checksum (533 / 409)"]
```

---

## Section R5 — Failure, Reconciliation & Error-Contract Test Case Matrix + Live Multi-DB Verification Results

### R5.1 Proposed Strongly-Typed `EErrorCode` Extensions & Structured Test-Case Matrix

> **Note on `EErrorCode` Mapping**: `Common\Extensions\NpOn.CommonEnums\EErrorCode.cs:21,32,37,45,46,49` currently defines `NotExistExceptions = 503`, `GrpcUnavailable = 516`, `GrpcFailedPrecondition = 524`, `GrpcAborted = 525`, `GrpcDataLoss = 528`, and `DataProcessingError = 530`. To eliminate the `503` collision with `NotExistExceptions`, `BrokerUnavailable` reuses `516` (`GrpcUnavailable`), and all proposed `EErrorCode` additions carry English `[Display(Name = "...")]` attributes per `AGENTS.md §9`:
> *(Traceability Note: In `HarnessConfig.cs:24-33`, `EHarnessErrorCode` currently binds `InboxCausalityGapDeadLetter = 531` (`saga_inbox_dead_letter.error_code DEFAULT 531`) while leaving `535` unassigned; in production `EErrorCode.cs`, `531`/`535` may be assigned cleanly to `OutboxStaleClaimRecovered` and `InboxCausalityGapDeadLetter` without overlapping existing codes.)*

```csharp
// Proposed additions to Common.Extensions.NpOn.CommonEnums.EErrorCode (English [Display] per AGENTS.md §9)
[Display(Name = "Concurrency Conflict")]
ConcurrencyConflict = 409,
[Display(Name = "Broker Unavailable")]
BrokerUnavailable = 516, // Reuses GrpcUnavailable = 516 (avoids colliding with NotExistExceptions = 503)
[Display(Name = "Outbox Stale Claim Recovered")]
OutboxStaleClaimRecovered = 531,
[Display(Name = "Outbox Relay Max Retries Exceeded")]
OutboxRelayMaxRetriesExceeded = 532,
[Display(Name = "Reconciliation Divergence")]
ReconciliationDivergence = 533,
[Display(Name = "Audit Sink Partial Failure")]
AuditSinkPartialFailure = 534,
[Display(Name = "Inbox Causality Gap Dead Letter")]
InboxCausalityGapDeadLetter = 535,
[Display(Name = "Outbox Relay Transient Failure")]
OutboxRelayTransientFailure = 536
```

| ID | Scenario | Preconditions | Trigger | Expected Inbox / Outbox / Source / Audit States | Read-Side Cross-Check Invariants | Conflict Recovery Path | Exact Error Return Contract | Live Result |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **TC-01** | **RabbitMQ Outage & `AccountSaveLoginEvent` Loss vs Recovery** | PostgreSQL & RabbitMQ healthy; `AuthenticationService` baseline (2-attempt drop) vs Plugin `.WithSaga().PublishOutboxEvent()` | `docker stop npon_verify_rabbitmq`; execute 1 Signup + 4 Logins; then `docker start npon_verify_rabbitmq` | **Baseline**: `acc_srv_account_login = 0` (JWT issued, session lost).<br/>**Outbox**: `5/5` `saga_outbox` rows committed as `NEW` during outage (`168 ms`); bounded `AbortAsync` teardown (`1,511 ms`); after restart drained `5/5` confirmed mandatory publishes to `PUBLISHED`; Inbox `last_applied=1`; `acc_srv_account_login = 5` | `SELECT COUNT(*) FROM acc_srv_account_login == 5` AND `saga_outbox(PUBLISHED) == 5` AND `0` `NEW`/`FAILED`/`PENDING_DLQ` rows | Singleton `IRabbitMqConnection` (`AutomaticRecoveryEnabled=false`, `CTS(1500)`, `BoundedAbortAsync(500ms)`, atomic `Interlocked` + `ConcurrentBag<IChannel>` confirm pool) reconnects lazily (`ReconnectCount=2`) & drains `FOR UPDATE SKIP LOCKED` | Business API stays `200 OK` (isolated). Internal relay/teardown uses `BrokerUnavailable (516)` (reusing `GrpcUnavailable = 516`, **no `503` collision**) without dropping outbox rows | **PASS** (`29 s`) |
| **TC-02** | **Inbox Idempotency, `ConflictRejected`, Collision Guard, DLQ & Un-Quarantine Replay** | Inbox at `last_applied_version = 1`, `balance = 500` for `composite_key`; plus synthetic 64-bit `key_hash` collision row | Deliver dup `(pre=0, post=1)`, stale base `(pre=0, post=2)`, hash collision with different `composite_key`, out-of-order `(pre=4, post=5)` `3x`, then fill `v=2..4` & run `ReplayDeadLetterAsync` | **Dup**: `DuplicateDropped` (`balance=500`, `ver=1`).<br/>**Stale / Collision**: `ConflictRejected` (`409/ABORTED`).<br/>**Gap (`1..2`)**: `DeferredOutOfOrder`.<br/>**Gap (`3`)**: `is_quarantined=TRUE`, `saga_inbox_dead_letter(status='UNRESOLVED')`.<br/>**Replay**: `v=2..4` applied (`allowQuarantinedGapFill=true`), `v=5` replayed -> `is_quarantined=FALSE`, `status='RESOLVED'` | After replay: `target.balance == 1500`, `target.version_id == 5`, `saga_inbox_entity_state.is_quarantined == FALSE`, `saga_inbox_dead_letter.status == 'RESOLVED'` | Stale base / hash collision rejected immediately (`ConflictRejected`). Gap retried `3x` then quarantined in `saga_inbox_dead_letter`; un-quarantined atomically via `ReplayDeadLetterAsync` once `v=2..4` arrive | `ConflictRejected` -> `ConcurrencyConflict (409)` / HTTP `409` / gRPC `ABORTED` (`525`); Exhausted Gap -> `InboxCausalityGapDeadLetter` (`535` proposed / `531` in harness) / HTTP `422` / gRPC `FAILED_PRECONDITION` (`524`) | **PASS** (`827 ms`) |
| **TC-03** | **OCC Version Conflict, 64-bit Lock Ordering & ScyllaDB Paxos LWT** | PG row at `version = 1`; Scylla row at `version = 1`; `20` opposing multi-entity transfers `(A->B, B->A)` | 4 concurrent PG OCC tasks (`expected=1`); 20 concurrent opposing PG txs (`64-bit pg_advisory_xact_lock`); 4 concurrent Scylla LWT writers (`IF version = 1`) | **PG OCC**: `1` winner (`v=2`), `3` rolled back (`0` leaked `saga_outbox`).<br/>**Deadlock**: `0` `40P01` deadlocks.<br/>**Scylla LWT**: `1` `[applied]=true` (`v=2`, `last_saga_id` stored), `3` `[applied]=false` (`version=2`) | PG source `version == 2` & `saga_outbox == 1`; Scylla `LOCAL_QUORUM` `version == 2` & `last_saga_id == winnerSagaId` | Jittered `WithOccRetryAsync` (`v=2 -> v=3`). Scylla `WriteTimeoutException` retry checks `last_saga_id` (`LocalSerial`/`LocalQuorum`) to distinguish already-committed write from real OCC conflict | `SagaConcurrencyConflictException` -> `ConcurrencyConflict (409)` / HTTP `409` / gRPC `ABORTED` (`525`) with `ExpectedVersion` & `ActualVersion` | **PASS** (`4 s`) |
| **TC-04** | **Stale Claim Recovery, Head-of-Line Causal Order, Transient `536`, `PENDING_DLQ` & DLQ** | Stale `PROCESSING` row (`>120s`); causal pair `(v1, v2)` sharing `(entity_type, key_hash)`; poison row (`MaxRetryCount = 5`) | Run `RecoverStaleClaimsAsync(>120s)`; fail `v1` once; fail poison `1..4`; drop channel mid-publish on attempt `5`; recover & drain `PENDING_DLQ` | **Stale**: `OutboxId=136` -> `NEW` (`retry_count=1`) & published.<br/>**Causal**: `v1` failure kept `v2` as `NEW`; `v1->v2` published strictly in order.<br/>**Retries `1..4`**: `status='FAILED'`, `536`.<br/>**Attempt `5` drop**: `OutboxId=139` kept as `'PENDING_DLQ'` (`0` phantom `DEAD_LETTER`), then drained to DLQ & promoted to `'DEAD_LETTER'` | `saga_outbox(DEAD_LETTER) == RabbitMQ DLQ` invariant preserved strictly (`0` orphan `DEAD_LETTER` rows without DLQ broker ack) | `NOT EXISTS` head-of-line query prevents out-of-order publish; `PENDING_DLQ` guarantees eventual DLQ delivery before `DEAD_LETTER` promotion | Transient (`1..4`): `OutboxRelayTransientFailure (536)` / HTTP `503` / `UNAVAILABLE`; Channel drop on max retry: `BrokerUnavailable (516)`; Exhausted DLQ: `OutboxRelayMaxRetriesExceeded (532)` / HTTP `500` / gRPC `INTERNAL` (`517`) | **PASS** (`1 s`) |
| **TC-05** | **`MERGE ... RETURNING` Delta Extraction, `NoOp` Skip & Partial Audit Failure** | 5 Inserted + 4 Updated (`IncrementOnUpdate` Balance `+250`, `PreserveExistingWhenNull` Nickname=`null`, `[SagaMask]`, `[SagaIgnore]`) + 1 true `NoOp`; Audit sink offline | Execute dynamic `[SagaMergeRule]` `ON CONFLICT ... RETURNING` CTE while audit sink is offline; flush during outage; then restore sink | **Outage**: `9/9` business `MERGE` + `9/9` `saga_outbox` committed (`1` `NoOp` skipped `version_id` bump & outbox); `9` non-NoOp audits retained in front-requeued `_retryBuffer`.<br/>**Recovery**: `NpgsqlBinaryImporter` flushes `9/9` DB-computed deltas (`balance: 1000->1250`) | `COUNT(saga_entity_audit) == 9`; `NoOp` entity retains `version_id == 1` & `0` outbox/audit rows; `ChangedFieldsJson` excludes `[SagaIgnore]` & masks `[SagaMask]` (`"******8880"`) | `ResilientAuditBinaryCopyWorker` re-inserts failed batches at **front** of `_retryBuffer` (`LinkedList.AddFirst`) preserving chronological order and flushes on recovery without impacting business TX | Outage flush returns `HarnessResponse` with `AuditSinkPartialFailure (534)` / HTTP `207` / gRPC `PARTIAL_FAILURE` (business API stays `200 OK`) | **PASS** (`767 ms`) |
| **TC-06** | **7-Engine Read-Side Reconciliation & ClickHouse `FINAL` Divergence** | `10` keys updated `v=1 -> v=2 -> v=3` (plus `5` dup `v=2` parts) across 7 engines; ClickHouse `SYSTEM STOP MERGES` active | Run `MultiEngineReconciler.Reconcile(...)` on ClickHouse **without `FINAL`** vs **with `FINAL`** and across all 7 engines against PG SoT | ClickHouse non-`FINAL` returns `35` unmerged rows (`VerSum=70`).<br/>ClickHouse `FINAL` and all `6` other engines return `10` rows (`VerSum=30`) | **Invariant**: `RowCount == 10 && VersionSum == 30 && Checksum == 0x9D16849930B208B4` across PG, CH (`FINAL`), Scylla (`LOCAL_QUORUM`), MongoDB, MySQL, DuckDB, SQLite | Enforce `FINAL` (with `is_deleted = 0` soft-delete filtering) or `argMax(..., version)` on ClickHouse reconciliation queries; reject raw non-`FINAL` reads | `MultiEngineReconciler` returns `ReconciliationDivergence (533)` / HTTP `409` / gRPC `DATA_LOSS` (`528`) with expected vs observed counts & checksums | **PASS** (`7 s`) |
| **TC-07** | **Per-Field IL Emit Probes & Pooled vs. Zero-Alloc Benchmarks** | `CompiledSagaMetadata` compiled via `DynamicMethod` + `ArrayPool<object?>.Shared` | Validate `EmitVersionTokenGetter`, `byte[]` `SequenceEqual`, `Enum.GetUnderlyingType` boxing, public fields (`Ldfld`); run `10,000` Pooled + `10,000` Zero-Alloc iterations | `Guid`, `long?`, `short` tokens exact; `string` `[SagaVersion]` throws `NotSupportedException`; `0` false-positives on identical `byte[]`; `TEnum`/`TEnum?` boxed as `Int32`; `[Field]`/`[SagaIgnore]` on public fields honored | **Pooled**: `320,077 ops/sec` (`31.242 ms`), `G0=0, G1=0, G2=0`, `ExactAlloc=800,000 B` (`80.00 B/iter`).<br/>**Zero-Alloc**: `5,088,282 ops/sec` (`1.965 ms`), `G0=0, G1=0, G2=0`, `ExactAlloc=0 B` | Cold-path compilation cached in `ConcurrentDictionary` / `WrapperCacheStore`; `try/finally` returns `ArrayPool` buffer | Throws `NotSupportedException` at cold-path emit on invalid `[SagaVersion]` type (preventing silent stack corruption) | **PASS** (`70 ms`) |

### R5.2 Verified Live Container Inventory & Non-Containerized Scope Caveats

| Engine / Broker | Container / Package | Verified Runtime Version | Verification Method & Endpoint |
| :--- | :--- | :--- | :--- |
| **PostgreSQL** | `postgres_db` (`postgres:latest`) | `PostgreSQL 18.3 (Debian 18.3-1.pgdg13+1)` | **Live Container** (`Host=localhost;Port=5432;Database=saga_verify;`) |
| **ClickHouse** | `clickhouse_db` (`clickhouse/clickhouse-server:latest`) | `26.3.9.8` | **Live Container** (`Host=localhost;Port=8123;Database=np_on_db;`) |
| **ScyllaDB** | `npon_verify_scylla` (`scylladb/scylla:latest`) | `2026.1.0` (`release_version 3.0.8`, `cql_version 3.3.1`, `fs.aio-max-nr=1048576`) | **Live Container** (`127.0.0.1:19042`, keyspace `saga_verify_ks`) |
| **MongoDB** | `mongodb_db` (`mongo:latest`) | `8.2.7` | **Live Container** (`mongodb://admin:password@localhost:27017/?authSource=admin`) |
| **MySQL** | `mysql_db` (`mysql:latest`) | `9.7.0` (`local_infile=1`) | **Live Container** (`Server=localhost;Port=3306;Database=np_on_db;`) |
| **RabbitMQ** | `npon_verify_rabbitmq` (`rabbitmq:3-management`) | `3.13.7` | **Live Container** (`amqp://rabbitmq:password@localhost:25672/`, Mgmt `25673`) |
| **DuckDB** | `DuckDB.NET.Data.Full` | `1.5.6.1` | **Live In-Process** (Embedded OLAP) |
| **SQLite** | `Microsoft.Data.Sqlite` | `10.0.15` | **Live In-Process** (Embedded Relational) |
| **MSSQL** | `MssqlDriver` (`Microsoft.Data.SqlClient`) | — | **Not Containerized Locally** — covered via static analysis (`MssqlDriver.cs`, `MERGE ... OUTPUT $action`) |
| **YugaByteDB** | `YugaByteDriver` (`: PostgresDriver`) | — | **Not Containerized Locally** — covered via static analysis (`YugaByteDriver.cs`, PG-wire `RETURNING` + `40001` retry) |

> **Scope Caveat**: **MSSQL** and **YugaByteDB** were **not** containerized or executed live in the local Docker environment during this verification wave (their `MERGE`/`OUTPUT $action` and `40001` Raft retry designs are covered via static analysis of `MssqlDriver.cs` and `YugaByteDriver.cs`). Additionally, `TC-03` observed `PaxosContentionRetries=0` on single-node `npon_verify_scylla`, so the `last_saga_id` idempotency lookup after `WriteTimeoutException` was verified structurally against the live table rather than via multi-node packet-drop fault injection.

### R5.3 Verbatim Live Verification Execution Log

Command executed (`C:\Users\duc18\.gemini\antigravity\scratch\teamwork_tmp\51fb45de-a9a6-4b0d-800f-28ec5b61defd\verification_results.log`):

```text
dotnet test C:\Users\duc18\.gemini\antigravity\scratch\teamwork_tmp\51fb45de-a9a6-4b0d-800f-28ec5b61defd\NpOn.Saga.VerificationHarness -c Release --logger "console;verbosity=detailed"
```

```text
Test run for C:\Users\duc18\.gemini\antigravity\scratch\teamwork_tmp\51fb45de-a9a6-4b0d-800f-28ec5b61defd\NpOn.Saga.VerificationHarness\bin\Release\net10.0\NpOn.Saga.VerificationHarness.dll (.NETCoreApp,Version=v10.0)
A total of 1 test files matched the specified pattern.
C:\Users\duc18\.gemini\antigravity\scratch\teamwork_tmp\51fb45de-a9a6-4b0d-800f-28ec5b61defd\NpOn.Saga.VerificationHarness\bin\Release\net10.0\NpOn.Saga.VerificationHarness.dll
[xUnit.net 00:00:00.00] xUnit.net VSTest Adapter v3.1.4+50e68bbb8b (64-bit .NET 10.0.3)
[xUnit.net 00:00:00.22]   Discovering: NpOn.Saga.VerificationHarness
[xUnit.net 00:00:00.31]   Discovered:  NpOn.Saga.VerificationHarness
[xUnit.net 00:00:00.35]   Starting:    NpOn.Saga.VerificationHarness
  Passed NpOn.Saga.VerificationHarness.TC02_InboxCausalityAndDlqTests.TC02_InboxReconciliation_DuplicateDropped_ConflictRejected_DlqAndUnquarantineReplay [827 ms]
  Standard Output Messages:
 [TC-02] Verified v=1 Applied then duplicate v=1 DuplicateDropped (balance=500, version=1 intact).
 [TC-02 CONFLICT] Verified stale base version pre=0, post=2 vs applied=1 -> ConflictRejected (409/ABORTED).
 [TC-02 COLLISION] Verified composite_key mismatch guard rejected synthetic 64-bit hash collision (409/ABORTED).
 [TC-02] Out-of-order v=5 attempt 1/3 -> DeferredOutOfOrder.
 [TC-02] Out-of-order v=5 attempt 2/3 -> DeferredOutOfOrder.
 [TC-02 DLQ] Exhausted retries -> DeadLetter quarantined with ErrorContract(Code=InboxCausalityGapDeadLetter, Http=422, Grpc=FAILED_PRECONDITION).
 [TC-02 PASS] Missing v=2..4 gap filled; DLQ v=5 replayed, entity un-quarantined (is_quarantined=FALSE), DLQ status=RESOLVED.


  Passed NpOn.Saga.VerificationHarness.TC03_OccConflictAndDeadlockTests.TC03_OccConflict_RollbackZeroLeakedOutbox_CanonicalLockOrdering_And_ScyllaPaxosLwt [4 s]
  Standard Output Messages:
 [TC-03 PG OCC] 4 concurrent tasks: 1 winner (v=2), 3 losers rolled back with 0 leaked outbox rows and ErrorContract(409/ABORTED).
 [TC-03 PG RETRY] OCC retry succeeded cleanly: v=2 -> v=3.
 [TC-03 PG DEADLOCK] 20 opposing multi-entity transactions with 64-bit pg_advisory_xact_lock ordering: 0 PostgreSQL 40P01 deadlocks.
 [TC-03 SCYLLA LWT] 4 concurrent Paxos LWT writers on 127.0.0.1:19042: 1 [applied]=true (last_saga_id=80091a25-89cb-458e-bc56-257d32edd119), 3 [applied]=false (returned version=2, PaxosContentionRetries=0).


  Passed NpOn.Saga.VerificationHarness.TC05_MergeDeltaAndPartialAuditFailureTests.TC05_MergePrePostDeltaExtraction_And_IsolatedPartialAuditFailureRecovery [767 ms]
  Standard Output Messages:
 [TC-05 ISOLATION] Audit sink outage emitted ErrorContract(Code=AuditSinkPartialFailure, Http=207, Grpc=PARTIAL_FAILURE); business MERGE/Outbox 9/9 committed (NoOp skipped version bump & outbox).
 [TC-05 PASS] Audit sink recovered; NpgsqlBinaryImporter flushed 9/9 DB-computed delta audits (5 Inserted + 4 Updated, 1 NoOp skipped, IncrementOnUpdate & PreserveExistingWhenNull & [SagaIgnore]/[SagaMask] verified).


  Passed NpOn.Saga.VerificationHarness.TC01_RabbitMqOutageAndRecoveryTests.TC01_RabbitMqOutage_BaselineDropsLoginEvent_WhilePluginOutboxRecoversZeroLoss [29 s]
  Standard Output Messages:
 [TC-01 CHAOS] Stopped container 'npon_verify_rabbitmq'; port 25672 unreachable.
 [TC-01 BASELINE] Attempt 1 failed: None of the specified endpoints were reachable; waiting 200ms...
 [TC-01 BASELINE] RabbitMqProducer publish failed permanently after 2 attempts. Event dropped cleanly: None of the specified endpoints were reachable
 [TC-01 BASELINE] Verified session loss: saga_verify_acc_srv_account_login count for baseline user = 0 (JWT issued, DB session lost!)
 [TC-01 OUTBOX] 1 Signup + 4 Logins committed with JWT in 168ms while RabbitMQ was DOWN.
 [TC-01 OUTBOX] Verified bounded AbortAsync teardown (1511ms) & graceful degradation; 5/5 events buffered safely as status='NEW'.
 [TC-01 RECOVERY] Singleton RabbitMQ reconnected (ReconnectCount=2, PooledChannels=1); drained 5/5 confirmed mandatory publishes to PUBLISHED.
 [TC-01 PASS] 5/5 AccountSaveLoginEvent messages delivered after RabbitMQ restart; acc_srv_account_login = 5 rows (0% loss).


  Passed NpOn.Saga.VerificationHarness.TC06_MultiEngineReconciliationAndClickHouseFinalTests.TC06_MultiEngineReadSideReconciliation_And_ClickHouseFinalVsNonFinalVerification [7 s]
  Standard Output Messages:
 [TC-06 CLICKHOUSE NON-FINAL] MultiEngineReconciler detected divergence -> ErrorContract(Code=ReconciliationDivergence, Http=409, Grpc=DATA_LOSS, RawRows=35, VerSum=70)
 [TC-06 RECONCILE] PostgreSQL 18.3 (SoT)          | Rows=10 | VersionSum=30 | Checksum=0x9D16849930B208B4 | Match=TRUE
 [TC-06 RECONCILE] ClickHouse 26.3 (FINAL)        | Rows=10 | VersionSum=30 | Checksum=0x9D16849930B208B4 | Match=TRUE
 [TC-06 RECONCILE] ScyllaDB (LOCAL_QUORUM)        | Rows=10 | VersionSum=30 | Checksum=0x9D16849930B208B4 | Match=TRUE
 [TC-06 RECONCILE] MongoDB 8.2 (BulkWrite OCC)    | Rows=10 | VersionSum=30 | Checksum=0x9D16849930B208B4 | Match=TRUE
 [TC-06 RECONCILE] MySQL 9.7 (MySqlBulkCopy)      | Rows=10 | VersionSum=30 | Checksum=0x9D16849930B208B4 | Match=TRUE
 [TC-06 RECONCILE] DuckDB 1.5 (Appender)          | Rows=10 | VersionSum=30 | Checksum=0x9D16849930B208B4 | Match=TRUE
 [TC-06 RECONCILE] SQLite 10 (In-Process)         | Rows=10 | VersionSum=30 | Checksum=0x9D16849930B208B4 | Match=TRUE


[xUnit.net 00:00:44.25]   Finished:    NpOn.Saga.VerificationHarness
  Passed NpOn.Saga.VerificationHarness.TC07_IlEmitMetadataAndZeroGcBenchmarkTests.TC07_PerFieldAttributes_DynamicIlEmit_ZeroReflection_And_ZeroGcGen2Benchmark [70 ms]
  Standard Output Messages:
 [TC-07 VERSION PROBE] Verified Guid, long? (null & value), short -> exact typed tokens; unsupported string [SagaVersion] throws NotSupportedException.
 [TC-07 IL PROBES] Verified structural byte[] SequenceEqual (0 false-positives), TEnum/Nullable<TEnum> boxed as Int32, and [Field]/[SagaIgnore] on public fields.
 [TC-07 METADATA] ChangedFieldsJson={"phone_number":{"old":"******2222","new":"******5678"},"balance":{"old":500,"new":750}}
 [TC-07 BENCHMARK POOLED] 10,000 iterations in 31.242 ms | Throughput=320,077 ops/sec | GC Delta: G0=0, G1=0, G2=0 | ExactAlloc=800,000 B (80.00 B/iter from boxing Guid+2xInt64 into object?[])
 [TC-07 BENCHMARK ZERO-ALLOC] 10,000 iterations in 1.965 ms | Throughput=5,088,282 ops/sec | GC Delta: G0=0, G1=0, G2=0 | ExactAlloc=0 B (sink=-167106656832748040)


  Passed NpOn.Saga.VerificationHarness.TC04_StaleOutboxRecoveryAndDlqTests.TC04_StaleProcessingClaimRecovery_HeadOfLineCausalOrdering_PendingDlqAndMaxRetryDlq [1 s]
  Standard Output Messages:
 [TC-04 STALE] Recovered OutboxId=136 from stale PROCESSING (>120s) -> status='NEW', retry_count=1.
 [TC-04 STALE] Re-claimed and published recovered row to RabbitMQ queue 'npon.saga.queue.TC04_220aefd7daff4e329a2efc79134b9d69' cleanly.
 [TC-04 CAUSAL] Head-of-line ordering verified for (entity_type, key_hash=-4730889237546590590): v1 failure blocked v2; v1->v2 published strictly in order.
 [TC-04 RETRY] Verified attempts 1..4 stamped status='FAILED' + OutboxRelayTransientFailure (536), NOT OutboxRelayMaxRetriesExceeded (532).
 [TC-04 PENDING_DLQ] Verified channel-drop on max-retry kept OutboxId=139 as 'PENDING_DLQ' (0 phantom DEAD_LETTER without DLQ broker ack).
 [TC-04 PASS] PENDING_DLQ drained to RabbitMQ DLQ 'npon.saga.dlq.TC04_220aefd7daff4e329a2efc79134b9d69' and promoted to DEAD_LETTER (532).



Test Run Successful.
Total tests: 7
     Passed: 7
 Total time: 45.3061 Seconds
```

---

## Section R6 — Principal Architecture Advisory for `NpOn.Net-V2`

Beyond implementing the `NpOn.Saga` plugin system, static and live inspection of `d:\LeDucPr\NpOn.Net-V2` revealed systemic anti-patterns and maintenance hazards across Messaging, UDAL Drivers, Error Contracts, DI/Startup, and Build Tooling. Recommendations below are prioritized by production blast radius.

### R6.1 P0 — Critical Reliability & Security Remediations

| # | Finding & Verified Code Location | Architectural Risk | Concrete Remediation & Trade-Off |
| :--- | :--- | :--- | :--- |
| **P0-1** | `RabbitMqProducer.cs:14,144-147` drops events after `2` attempts (`200 ms`); `RabbitMqConnection.cs:29,38,105,111,123,197-209,475-479` enables `AutomaticRecoveryEnabled = true` (`:29`), blocks ctor (`:38`), calls unbounded `DisposeAsync()` (`:105,111,123`), has a pool-count TOCTOU race (`_publishChannelPool.Count < MaxPublishChannelPoolSize` at `:202`) + sync `channel.Dispose()` (`:208`), and blocks synchronously in `Dispose(bool)` (`:475-479` `.GetAwaiter().GetResult()`) | Permanent silent loss of `AccountSaveLoginEvent`/`AccountSaveLogoutEvent` during RabbitMQ outages; **`65–126s` stall** on unreachable broker / dead TCP in `RabbitMQ.Client 7.1.2` (`AutorecoveringConnection` + `DisposeAsync`), plus thread-safety/exhaustion risks in `ReturnPublishChannel` (`:197-209`). | Replace `AddEvent` on all critical domain events with `WithSaga().PublishOutboxEvent(...)` + `SagaOutboxRelayWorker`. Refactor `RabbitMqConnection` to `AutomaticRecoveryEnabled = false` + `CancellationTokenSource(1500)` + explicit lazy `EnsureConnectedAsync()`, `BoundedAbortConnectionAsync`/`BoundedAbortChannelAsync` (`500 ms`), atomic `Interlocked` + `ConcurrentBag<IChannel>` confirm pool (`publisherConfirmationsEnabled: true`, `mandatory: true`), and `IAsyncDisposable`. |
| **P0-2** | `MicroServices\Account\Service\NpOn.AccountService\Program.cs:99-102,123` registers `AccountSaveLoginRabbitMqConsumer` as **Singleton** injecting **Transient** `IAuthenticationService` | **Captive Dependency**: transient storage adapters, `IPostgresFactoryWrapper` scopes, and Redis repositories are pinned inside a long-lived Singleton consumer, risking stale state and thread-safety hazards; also consumes synchronously inside constructor (`RabbitMqConsumer.cs:69`). | Register consumers as Transient/Scoped or inject `IServiceScopeFactory` (`await using var scope = _scopeFactory.CreateAsyncScope()`) per delivered message; start consuming asynchronously inside `ConsumerHostedService.StartAsync`. |
| **P0-3** | `ClickHouseDriver.cs:253`, `MssqlDriver.cs:271`, `MySqlDriver.cs:281`, `CassandraDriver.cs:195,200` throw `new ObjectDisposedException("")` on generic `Exception` / timeouts; `ClickHouseDriver.BulkInsertAsync:119-150` lacks `catch` block | **Diagnostic Blindness**: SQL syntax errors, permission failures, Scylla `ReadTimeoutException`/`WriteTimeoutException`, and ClickHouse rejections are erased and misreported as `ObjectDisposedException("")`. | Propagate `CreateFailResult(ex)` (or `NpOnDbDriverException` preserving original `ex` and SQLSTATE/CQL error code); reserve `ObjectDisposedException` strictly for actual disposed connection state. |
| **P0-4** | `CommonProgram.cs:180-181` & `compose.yaml:16,53,93` embed `"NpOn-InterService-Secret-Key-2024-Change-In-Production"` fallback | Hardcoded S2S JWT signing secret allows forged inter-service tokens if configuration is omitted in staging/production (**CWE-798**). | Fail fast on startup (`InvalidOperationException`) if `InterServiceSecretKey` is null/default when `!env.IsDevelopment()` (and prefer Option 3B Envoy mTLS + XFCC in production). |

### R6.2 P1 — High-Priority Consistency, Performance & Maintainability Upgrades

| # | Finding & Verified Code Location | Architectural Risk | Concrete Remediation & Trade-Off |
| :--- | :--- | :--- | :--- |
| **P1-1** | `CommonService.cs:26-31,51-55` swallows all exceptions into `EErrorCode.NoErrorCode (0)` + `e.Message`; `CommonApiResponse.cs:8-91` lacks `[ProtoContract]` on non-generic class and uses `DateTime.Now` | Callers cannot distinguish OCC conflicts (`409`), broker outages (`516` / `BrokerUnavailable` reusing `GrpcUnavailable`), or validation errors (`400`) programmatically; `DateTime.Now` creates timezone drift in distributed audit/logs. | Map `SagaConcurrencyConflictException` -> `EErrorCode.ConcurrencyConflict (409)` and domain exceptions -> typed `EErrorCode` contracts with English `[Display(Name = "...")]`; add `[ProtoContract]` to `CommonApiResponse` and switch `ServerTime` to `DateTime.UtcNow`. |
| **P1-2** | `Common\Extensions\NpOn.CommonScope\NpOnDbTransactionPipeline.cs:48` calls `await _dbFactoryWrapper!.ExecuteWithTransaction(_commands)` ignoring return value | Individual command failures inside a multi-step pipeline can be silently ignored if the wrapper returns `Status = false` inside the dictionary rather than throwing. | Inspect every `INpOnWrapperResult.Status` in the returned dictionary, abort/surface `Fail` immediately, and unify `NpOnDbTransactionPipeline` with `SagaTransactionBuilder` for Outbox/Audit participation. |
| **P1-3** | Hot-path reflection & edge bugs: `DomainMetadataCache.cs:49-70`, non-Postgres `BaseDomain*Extensions.cs`, `JsonModeWithCache.cs:105,215` (`BindingFlags.DeclaredOnly`), `CassandraMappingExtensions.cs:182,205` (`CreateArrayRowMapper` missing `row.IsNull`), `BulkDomainRowExtractor.cs:61,65` (allocates arrays instead of `ArrayPool`) | Violates `AGENTS.md §3` (reflection on hot path); `JsonModeWithCache` silently omits inherited `BaseDomain` / base-event properties; Cassandra array mapper risks `NullReferenceException` on tombstones (`AGENTS.md §10.2`). | Replace `PropertyInfo.GetValue` with `DynamicMethod` IL getters across all `BaseDomain*Extensions` and `DomainMetadataCache`; traverse `FlattenHierarchy` (respecting `DeclaredOnly` override deduplication) in `JsonModeWithCache`; add `row.IsNull` guard in `CreateArrayRowMapper`. |
| **P1-4** | `AccountService\Program.cs:77-80` pre-allocates `NpOnWrapperResult` while `PostgresDriver.cs:50` requests `PostgresResultSetWrapper`; `WrapperCacheStore.cs:31-36,109` calls `.GetAwaiter().GetResult()` | Pre-allocation misses the hot pool (`PostgresResultSetWrapper`), causing cold-start allocations; sync-over-async in `WrapperCacheStore` risks ThreadPool starvation under concurrent cache misses. | Pre-allocate `PostgresResultSetWrapper` in Postgres-backed services; add true async `GetOrAddAsync` to `IWrapperCacheStore` and remove `.GetAwaiter().GetResult()`. |
| **P1-5** | `YugaByteDriver.cs:190,204` hides `CreateFailResult` with `new`; `MongoDbDriver.cs:70-85` swallows `ConnectAsync` exceptions | Inherited `PostgresDriver.BinaryCopyAsync` returns `PostgresResultSetWrapper` instead of YugaByte error context; MongoDB failures silently leave `IsValidSession == false`. | Mark `CreateFailResult` `protected virtual` in `PostgresDriver` and `override` in `YugaByteDriver`; log and surface `MongoDbDriver.ConnectAsync` exception details. |

### R6.3 P2 — Strategic Cleanups & Build/Contract Hygiene

1. **Remove Test Artifact & Unused Import in Production Services**: Remove `zeroMqTwoWayFactory.TrySendTo(..., new TrackerTest2WayRequestCommand { Action = "CC" }).FireAndForget()` from `AuthenticationService.Login` (`AuthenticationService.cs:238-241`), and remove unused `using MySqlConnector;` + Postgres hardcoding in `FldMasterService.cs:25,45-97`.
2. **Consolidate Dual gRPC Endpoint Mapping (`AccountService\Program.cs:146-153`, `SSO\Program.cs:115-116`)**: Mapping both Schema-First (`*ProtoGrpcService`) and Code-First (`*Service`) endpoints doubles maintenance surface; standardize on `NpOn.*.Proto` Schema-First contracts per `Protos/ARCHITECTURE.md` or deprecate the duplicate path explicitly.
3. **CPM & Build Script Alignment**: Remove unused `SqlConnection` `1.0.4` from `Directory.Packages.props:58` (keep `Microsoft.Data.SqlClient` `6.1.2`), migrate `artifacts\query-deployer\NpOn.QueryDeployer.csproj:10-12` inline `Version="..."` attributes to `Directory.Packages.props`, and align `Directory.Build.targets` / `build-common.ps1` documentation with `AGENTS.md §1.4`.
4. **Fix Minor `NpOn.Saga` Polish Items**: Set `IsCompleted = true` in `SagaAuditChannel.Complete()` (`SagaAuditChannel.cs:51-54`), replace `new byte[maxByteCount]` fallback with `ArrayPool<byte>.Shared` in `SagaKeyHasher.cs:25`, and deduplicate repeated `## 10` / `## 11` sections in `Common\Extensions\NpOn.Saga\ARCHITECTURE.md:598+` and `saga-and-audit/SKILL.md:103+`.

### R6.4 Phased Migration Roadmap

- **Phase 1 (P0 Stabilization — Week 1)**: Fix `RabbitMqConnection` (`AutomaticRecoveryEnabled = false` + `CTS(1500)` + lazy warm-up + `BoundedAbortConnectionAsync`/`BoundedAbortChannelAsync` `500 ms` + atomic `Interlocked` pool + `IAsyncDisposable`), fix `AccountSaveLoginRabbitMqConsumer` scope factory, fix 4 drivers' `ObjectDisposedException("")` masking, enforce non-default `InterServiceSecretKey`, and deploy `V001__saga_core.sql`.
- **Phase 2 (Plugin Core & AccountService Pilot — Week 2)**: Ship `[Saga]`/`[SagaVersion]`/`[SagaIgnore]`/`[SagaMask]`/`[SagaMergeRule]`, `CompiledSagaMetadata` IL Emit, `.AddNpOnSaga().WithPostgreSqlOutbox().WithSagaOutboxRelay().WithDeltaAudit()`, and migrate `AuthenticationService` (`Signup`, `Login`, `RefreshToken`, `LogOut`) to Outbox + `SagaInboxConsumerDecorator` (`composite_key` guard + `ReplayDeadLetterAsync`).
- **Phase 3 (7-Engine UDAL Parity — Week 3)**: Introduce `IBulkCapableFactoryWrapper` / `ISagaMergeCapableWrapper` (`DuckDbFactoryWrapper`, `MongoDbFactoryWrapper`) with unified `.WithSaga(...)`, wire ClickHouse `FINAL` (`is_deleted = 0`) reconciliation queries & ScyllaDB Paxos LWT `last_saga_id` retry policies, and unify `NpOnDbTransactionPipeline`.
- **Phase 4 (P1/P2 Polish & CI Gate — Week 4)**: Eliminate remaining `BaseDomain*Extensions` / `DomainMetadataCache` reflection, fix `JsonModeWithCache` `DeclaredOnly`, and add TC-01..TC-07 into `run-harness.ps1` + `.github/workflows/build-ci.yml`.

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Plugin-First Architecture** | Kiến trúc ưu tiên trình cắm | Mô hình thiết kế cho phép gắn/gỡ các tính năng xuyên suốt (OCC, Outbox, Inbox, Audit, RabbitMQ) qua Attribute và Static Extension Methods mà không làm phình to tầng nghiệp vụ. |
| **Dynamic IL Emit** | Sinh mã trung gian IL động lúc chạy | Kỹ thuật dùng `System.Reflection.Emit.DynamicMethod` sinh mã máy trung gian IL một lần và lưu cache, đạt tốc độ native và loại bỏ hoàn toàn Reflection trên hot-path. |
| **IL Evaluation Stack** | Ngăn xếp đánh giá lệnh IL | Ngăn xếp thực thi của CLR khi biên dịch IL Emit; mọi thao tác `Box`, `Unbox_Any`, `Castclass`, `Pop` phải cân bằng tuyệt đối trước khi `Ret`. |
| **Zero-Allocation** | Không cấp phát bộ nhớ rác | Kỹ thuật tận dụng `Span<T>`, `stackalloc`, và `ArrayPool<T>.Shared` nhằm giữ mức cấp phát rác `GC Gen0/Gen1/Gen2` tiệm cận 0 trên hot-path. |
| **Optimistic Concurrency Control (OCC)** | Kiểm soát xung đột đồng thời lạc quan | Cơ chế chống ghi đè mất dữ liệu (Lost Update) bằng cột phiên bản (`version_id`) kèm kiểm tra điều kiện CAS (`WHERE version = @expected`). |
| **Transactional Outbox** | Hộp thư đi gắn giao dịch CSDL | Mẫu thiết kế ghi bản ghi sự kiện vào bảng `saga_outbox` trong cùng một transaction DB với dữ liệu nghiệp vụ, triệt tiêu lỗi mất sự kiện khi broker sập. |
| **Transactional Inbox** | Hộp thư đến chống trùng lặp & kiểm tra nhân quả | Cơ chế lưu `saga_inbox_entity_state` theo cặp khóa 10/16 byte `(entity_type, key_hash)` để loại bỏ tin nhắn trùng (`DuplicateDropped`) và phát hiện nhảy cóc phiên bản. |
| **Dead Letter Queue (DLQ)** | Hàng đợi thư chết | Hàng đợi và bảng cách ly (`saga_inbox_dead_letter`, `<Exchange>.DLQ`) chứa các thông điệp lỗi hoặc đứt gãy nhân quả sau khi vượt quá ngưỡng thử lại tối đa. |
| **Stale Processing Claim Recovery** | Khôi phục bản ghi kẹt trạng thái xử lý | Cơ chế tự động thu hồi các dòng `saga_outbox` bị kẹt ở trạng thái `PROCESSING` quá ngưỡng (ví dụ `> 120s`) do worker chết đột ngột. |
| **Native `MERGE` Auditing** | Kiểm toán gộp bản ghi gốc của DB | Tận dụng `RETURNING (xmax = 0)` (PostgreSQL) hoặc `OUTPUT $action` (MSSQL) để phân loại `Inserted`/`Updated`/`NoOp` và trích xuất delta ngay trong một vòng truy vấn. |
| **Delta-Only Audit** | Nhật ký kiểm toán chỉ ghi trường thay đổi | Quy chuẩn chỉ lưu các cột thực sự biến đổi (`{"field": {"old": ..., "new": ...}}`) sau khi lọc `[SagaIgnore]` và che giấu `[SagaMask]`, bỏ qua bản ghi `NoOp`. |
| **ClickHouse `FINAL` Read** | Truy vấn khử trùng lặp `FINAL` trên ClickHouse | Từ khóa bắt buộc khi đọc bảng `ReplacingMergeTree(version, is_deleted)` nhằm ép ClickHouse gộp các phiên bản trùng lặp ở thời điểm truy vấn, tránh sai lệch số liệu với PostgreSQL (kèm lọc tombstone `is_deleted = 0` và cân nhắc chi phí CPU/RAM khi số lượng parts lớn). |
| **Paxos Lightweight Transaction (LWT)** | Giao dịch nhẹ đồng thuận Paxos | Cơ chế CAS phân tán trên Cassandra/ScyllaDB (`IF version = ?`) trả về `[applied] = true/false` để đảm bảo chỉ một writer thắng cuộc khi xung đột. |
| **Captive Dependency** | Phụ thuộc bị giam giữ sai vòng đời | Lỗi DI khi một dịch vụ `Singleton` (như `AccountSaveLoginRabbitMqConsumer`) giữ trực tiếp tham chiếu tới dịch vụ `Transient`/`Scoped` (`IAuthenticationService`). |
| **Driver Parity** | Tính đối xứng ngang hàng giữa các driver | Quy chuẩn bắt buộc mọi tính năng BulkCopy, BulkMerge, OCC, Null-safety và Benchmark đều đạt chuẩn tương đương trên toàn bộ 7+ engine UDAL. |
| **Central Package Management (CPM)** | Quản lý gói thư viện tập trung | Quy chuẩn quản lý toàn bộ phiên bản NuGet tại `Directory.Packages.props`, cấm khai báo `Version="..."` rời rạc trong từng file `.csproj`. |
| **Strongly-Typed Enum** | Kiểu liệt kê gõ mạnh | Quy chuẩn định nghĩa toàn bộ trạng thái, mã lỗi và quy tắc xử lý bằng `enum` kèm `[Display(Name = "...")]` tiếng Anh, cấm tuyệt đối magic numbers. |
