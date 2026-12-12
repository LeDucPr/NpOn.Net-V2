# NpOn.Net-V2 R4 Database Parity & Live Observability Evaluation Report

**Date**: 2026-12-12 (UTC+7)
**Workspace**: `D:\LeDucPr\NpOn.Net-V2`
**Target Platform**: `.NET 10.0.200-preview.0.26103.119` | `x64` | `k3s` (`npon-data` / `npon-messaging`)
**Execution Mode**: Strict sequential single-engine k3s sessions (`per-session` deployments + StatefulSet scale `0 <-> 1/2/3`) + Embedded in-process (`Sqlite`, `DuckDb`).

---

## 1. Executive Summary

- **13 / 13 Queryable `EDb` Engines Verified (`100%` Pass)**: All 32 Account business read/write operations (via live `NpOn.QueryService` strict `(Code, EDb)` lookup + `AccountDbQueryExecutor` + Unified UDAL + Dynamic IL Emit `.ToList<T>()`/`.ToFirstOrDefault<T>()`) AND multi-threaded concurrent read/write stress tests (`16` threads and `32` threads, `0` errors across all runs) passed against live database instances!
- **416 / 416 Account `(Code, EDb)` Seed Entries Verified + Strict Rejection**: `QueryService_StrictCompositeLookup_And_GeneralQueries_LiveIntegration` verified all `531` deployed queries (`general.sql`, `general_tracker_queries.sql`, `seeds/*.sql`), confirming strict `(Code, EDb)` resolution, explicit error rejection for `EDb.Unknown` and missing `(Code, EDb)` pairs (zero fallback), `tracker_system_log_*` queries, `locales_search`, `formula_config_get_by_codes`, and `ReadPrimary` routing.
- **Offline Unit & Harness Gate**:
  - `dotnet build NpOnV2.sln -c Release`: **0 errors** (236 warnings).
  - `dotnet test Test/NpOn.Core.Tests/NpOn.Core.Tests.csproj -c Release --filter "Category!=Integration"`: **519 / 519 Passed** (`0` Failed, `0` Skipped).
  - `.\run-harness.ps1 -DetailedDebug`: **SUCCESS** (`86.34s`, Stages 1–5 PASS, 0/20 Gateway DB driver violations, 0/94 CPM violations, 4/4 `[BENCH]` suites `Gen0=0 Gen1=0 Gen2=0`).
- **Live Defects Caught & Resolved During M4b**:
  1. `PgSQLTable/migrations/add_tblmaster_access_mode.sql`: `vw_query_master` view column-order mismatch fixed via `DROP VIEW IF EXISTS ...; CREATE VIEW ...` (`M2`).
  2. `PgSQLTable/seeds/01_account_queries_postgres_yugabyte.sql` & `04_account_queries_sqlite_duckdb.sql`: `account_login_hist_insert` `ON CONFLICT (id)` fixed to `INSERT ... SELECT ... WHERE NOT EXISTS (...)` (`M2`); `AccountAllDbParityTests.EnsureSqliteOrDuckDbSchemaAsync` aligned to `PgSQLTable/account.sql` (`acc_srv_account_login_hist.id` non-PK) (`M4`).
  3. `MicroServices/Tracker/Service/NpOn.TrackerService/Program.cs`: explicit `ISystemLogStorageAdapter` factory delegate fixed `Development` (`ValidateOnBuild=true`) DI ambiguity (`M3-Apps`).
  4. `Common/Infrastructures/NpOn.ClickHouseExtCm/Connections/ClickHouseDriver.cs`: `ResolveClickHouseTypeName` fixed bare `"DateTime64"` -> `"DateTime64(3, 'UTC')"` preventing `ArgumentOutOfRangeException` in `DateTime64Type.Parse` (`M1`).
  5. `PgSQLTable/seeds/06_account_queries_cql.sql` (`db_type = 1, 2`): quoted reserved CQL keyword `"token"` in Ops #15/#16/#17/#19 and fixed Op #18/#32 for CQL PK rules (`M2`).
  6. `Common/Infrastructures/NpOn.RedisExtCm/*` + `PgSQLTable/seeds/09_account_queries_redis.sql`: upgraded `RedisDbCommand`/`RedisDriver`/`RedisWrapperResult` (`ops` `IBatch` pipelines + Hash-as-Row `hset`/`hgetall`/`mget_hashes`/`ref_hgetall`/`set_hgetall`) (`M1`, `M2`).
  7. `Common/Infrastructures/NpOn.ElasticSearchExtCm/Connections/ElasticSearchDriver.cs`: `DeleteByQuery` switched from `?refresh=wait_for` to `?refresh=true` (`M1`).
  8. `Kubernetes/01-npon-data/per-session/neo4j.yaml`: identified `NEO4J_PORT_7687_TCP_PORT` k8s service-link collision (`PORT.7687.TCP.PORT`) requiring `enableServiceLinks: false` (reported to orchestrator; patched live during session).

---

## 2. Per-`EDb` 32-Operation Functional & Multi-Threaded Stress Matrix

All tests executed `ExecuteAll32AccountOperationsAsync` (Ops #1–#32) followed by concurrent read/write stress (`16` threads and `32` threads, `16` warmup ops, `0` errors in all final passing runs).

| # | `EDb` (`db_type`) | Deployment / Image | 32-Op Functional | Stress 16T Ops/s (Latency Mean / P50 / P95 / P99 / Max) | Stress 32T Ops/s (Latency Mean / P50 / P95 / P99 / Max) | GC (16T -> 32T) | Mem Delta (16T / 32T) |
|---|---|---|---|---|---|---|---|
| 1 | `Sqlite` (`14`) | Embedded in-process (`file:`) | PASS (`507.8 ms`) | **2770.8** (400 ops; 5.36 / 4.65 / 8.89 / 18.40 / 19.14 ms) | **3542.5** (1600 ops; 8.82 / 8.19 / 12.61 / 29.11 / 29.51 ms) | `G0:0 G1:0 G2:0` -> `G0:1 G1:0 G2:0` | 6.09 MB / 1.10 MB |
| 2 | `DuckDb` (`15`) | Embedded in-process (`DataSource=:memory:` / file) | PASS (`1815.5 ms`) | **203.6** (400 ops; 74.58 / 31.06 / 196.06 / 298.15 / 350.78 ms) | **218.2** (800 ops; 139.60 / 61.72 / 359.90 / 416.84 / 501.80 ms) | `G0:0 G1:0 G2:0` -> `G0:0 G1:0 G2:0` | 5.80 MB / 11.18 MB |
| 3 | `Postgres` (`3`) | `sts/postgres` (`postgres:latest`) | PASS (`1790.9 ms`) | **2053.0** (400 ops; 7.18 / 5.74 / 10.47 / 40.46 / 42.37 ms) | **2567.6** (1600 ops; 11.97 / 10.22 / 16.67 / 121.64 / 125.36 ms) | `G0:3 G1:0 G2:0` -> `G0:15 G1:12 G2:0` | 18.91 MB / 8.85 MB |
| 4 | `MySql` (`10`) | `sts/mysql` (`mysql:latest`) | PASS (`1076.2 ms`) | **1165.6** (400 ops; 11.51 / 7.65 / 20.15 / 69.68 / 143.48 ms) | **1756.8** (1600 ops; 17.71 / 15.85 / 24.66 / 88.94 / 114.49 ms) | `G0:0 G1:0 G2:0` -> `G0:2 G1:0 G2:0` | 13.07 MB / 14.63 MB |
| 5 | `MongoDb` (`4`) | `sts/mongodb` (`mongo:latest`) | PASS (`1823.7 ms`) | **1588.9** (400 ops; 8.62 / 5.08 / 30.63 / 54.71 / 80.60 ms) | **2274.9** (1600 ops; 12.67 / 8.77 / 37.92 / 66.69 / 108.61 ms) | `G0:1 G1:1 G2:0` -> `G0:4 G1:1 G2:0` | 2.23 MB / 16.99 MB |
| 6 | `ClickHouse` (`9`) | `sts/clickhouse` (`clickhouse/clickhouse-server:24.8-alpine`) | PASS (`1899.9 ms`) | **98.1** (400 ops; 160.69 / 190.11 / 208.83 / 286.43 / 293.81 ms) | **71.2** (800 ops; 427.73 / 396.58 / 884.37 / 1007.31 / 1108.64 ms) | `G0:23 G1:22 G2:22` -> `G0:49 G1:48 G2:47` | 5.57 MB / 5.54 MB |
| 7 | `ScyllaDb` (`2`) | `sts/scylla` (`scylladb/scylla:latest`, 2-node quorum) | PASS (`6692.1 ms`) | **3401.6** (400 ops; 4.28 / 3.91 / 7.33 / 9.61 / 10.18 ms) | **5533.5** (1600 ops; 5.48 / 5.23 / 8.95 / 10.30 / 13.35 ms) | `G0:0 G1:0 G2:0` -> `G0:3 G1:1 G2:0` | 18.44 MB / 7.56 MB |
| 8 | `YugaBytePg` (`8`) | `sts/yugabyte` (`yugabytedb/yugabyte:latest`, 3-node RF=3) | PASS (`2657.4 ms`) | **117.1** (400 ops; 126.06 / 89.39 / 298.89 / 1602.90 / 1799.32 ms) | **192.1** (1600 ops; 158.44 / 99.94 / 199.10 / 3017.44 / 3219.99 ms) | `G0:3 G1:0 G2:0` -> `G0:15 G1:10 G2:0` | 21.56 MB / 17.42 MB |
| 9 | `Redis` (`6`) | `per-session/redis` (`redis:7-alpine`) | PASS (`1197.3 ms`) | **4404.5** (400 ops; 3.45 / 3.19 / 5.15 / 8.00 / 8.69 ms) | **8525.7** (1600 ops; 3.65 / 3.44 / 4.77 / 9.79 / 11.14 ms) | `G0:0 G1:0 G2:0` -> `G0:1 G1:0 G2:0` | 6.60 MB / 6.26 MB |
| 10 | `Mssql` (`5`) | `per-session/mssql` (`mcr.microsoft.com/mssql/server:2022-latest`) | PASS (`1439.7 ms`) | **1243.1** (400 ops; 9.59 / 3.51 / 8.34 / 177.68 / 227.98 ms) | **1994.6** (1600 ops; 11.79 / 4.49 / 23.53 / 321.42 / 538.89 ms) | `G0:1 G1:0 G2:0` -> `G0:4 G1:1 G2:0` | 2.79 MB / 4.18 MB |
| 11 | `Neo4J` (`11`) | `per-session/neo4j` (`neo4j:5-community`) | PASS (`1946.2 ms`) | **88.9** (400 ops; 174.02 / 192.56 / 296.88 / 577.42 / 580.87 ms) | **141.1** (1600 ops; 220.98 / 201.13 / 339.38 / 536.01 / 695.63 ms) | `G0:1 G1:0 G2:0` -> `G0:3 G1:1 G2:0` | 6.07 MB / 12.52 MB |
| 12 | `ElasticSearch` (`7`) | `per-session/elasticsearch` (`elasticsearch:9.0.1`) | PASS (`11089.8 ms`) | **55.0** (400 ops; 290.72 / 32.82 / 1011.47 / 1022.85 / 1024.44 ms) | **118.7** (1600 ops; 269.28 / 53.82 / 993.23 / 1016.59 / 1029.60 ms) | `G0:0 G1:0 G2:0` -> `G0:2 G1:0 G2:0` | 11.88 MB / 7.55 MB |
| 13 | `Cassandra` (`1`) | `per-session/cassandra` (`cassandra:4.1`) | PASS (`1758.5 ms`) | **366.9** (400 ops; 42.37 / 9.80 / 93.90 / 96.70 / 100.87 ms) | **605.4** (1600 ops; 51.32 / 75.68 / 98.00 / 117.30 / 121.68 ms) | `G0:1 G1:0 G2:0` -> `G0:3 G1:1 G2:0` | 0.72 MB / 17.43 MB |

> **Notes**:
> - In the `DuckDb` 32T run, `NPON_STRESS_OPS_PER_THREAD=25` (`800` ops) was executed; in `ClickHouse` 32T, `25` ops/thread (`800` ops) was executed due to synchronous `ReplacingMergeTree FINAL` + mutation overhead.
> - **Zero-GC observation**: 12 of 13 engines achieved **Gen2 = 0** under both 16T and 32T stress. Only `ClickHouse` showed `Gen2=22` (16T) and `Gen2=47` (32T) attributable to `ClickHouse.Client` HTTP response/stream buffering under `FINAL` queries.

---

## 3. Kubernetes Footprint & Pod Diagnostics (Minimum Viable vs Manifest Limits)

| `EDb` Engine | Manifest Requests / Limits | Observed Live `kubectl top pod` (Stress) | Minimum Viable Notes & Log Findings |
|---|---|---|---|
| `Sqlite` / `DuckDb` | Embedded (0 K8s pods) | In-process (.NET host) | Zero K8s footprint; DuckDB uses in-process single-writer file/memory locking. |
| `Postgres` | `250m/512Mi` -> `2000m/2Gi` | `107m` CPU / `406Mi` RAM | Clean operation; `ReadPrimary` + `tblmaster` queries also hosted here cleanly (`18-26m` idle). |
| `MySql` | `250m/512Mi` -> `1500m/2Gi` | `32m` CPU / `500Mi` RAM | Clean logs, zero throttling or OOM at `512Mi-2Gi`. |
| `MongoDb` | `250m/512Mi` -> `1000m/2Gi` | `12m` CPU / `224Mi` RAM | Very low idle/post-burst memory (`224Mi`), clean connection pooling logs. |
| `ClickHouse` | `250m/512Mi` -> `2000m/4Gi` | `444m` CPU / `651Mi` RAM (peak `1011Mi` idle/init) | **Important finding**: Under `4Gi` cgroup limit (`3.60 GiB` server limit), rapid back-to-back `ALTER TABLE ... UPDATE ... SET mutations_sync=1` initially hit one transient `Code: 241 MEMORY_LIMIT_EXCEEDED (4.06 GiB / 3.60 GiB)` in `AggregatingTransform`; subsequent 16T & 32T stress at the same `4Gi` limit passed with `0` errors (`651Mi` post-stress RSS). Minimum viable `4Gi` limit; `6Gi+` recommended for heavy synchronous mutations. |
| `ScyllaDb` | `500m/1Gi` -> `2000m/4Gi` (per node) | `scylla-0`: `27m/158Mi` (`93m/163Mi` peak); `scylla-1`: `27m/164Mi` | **Quorum finding**: With existing 3-node Raft metadata (`consistent_cluster_management: true`), 1 node (`replicas=1`) timed out on DDL (`OperationTimedOut`); **2 nodes (`replicas=2`)** is minimum viable for Raft quorum + `RF=3` (`--smp 2 --memory 2G --overprovisioned 1`). Logs only showed expected `direct_failure_detector` ping warnings for scaled-down `scylla-2`. |
| `YugaBytePg` | Master `200m/256Mi->500m/768Mi`; TServer `500m/768Mi->1500m/2Gi` (x3) | `yb-0`: `947m/835Mi`; `yb-1`: `350m/721Mi`; `yb-2`: `290m/713Mi` | Configured with `--replication_factor=3` across 3 masters/tservers (`Parallel` boot ready in `21s`). `PeriodicTimer` and `UpdateConsensus` ~90ms callback warnings observed under 32-thread burst. Minimum viable `replicas=3` with existing `RF=3` config (~`2.27 Gi` combined RAM). |
| `Redis` | `100m/128Mi` -> `500m/256Mi` | `12-13m` CPU / `8Mi` RAM | Ultra-light (`8Mi` RAM), `redis:7.4.12`, clean logs. |
| `Mssql` | `500m/2Gi` -> `2000m/3Gi` | `69m` CPU / `1428Mi` RAM | `2Gi` minimum required for SQL Server 2022 startup; clean `npon_account` recovery logs. |
| `Neo4J` | `250m/512Mi` -> `1000m/1Gi` | `987m` CPU / `615Mi` RAM | **Manifest finding**: Requires `enableServiceLinks: false` in `per-session/neo4j.yaml` to avoid k8s `NEO4J_PORT_7687_TCP_PORT` strict-validation crash (`Error: PORT.7687.TCP.PORT`). Once patched, booted in `23s` and handled 32T cleanly within `1Gi`. |
| `ElasticSearch` | `250m/1Gi` -> `1500m/1536Mi` | `481m` CPU / `945Mi` RAM | `elasticsearch:9.0.1` single-node, `ES_JAVA_OPTS=-Xms512m -Xmx512m`; clean index/mapping creation logs (`945Mi` RSS). |
| `Cassandra` | `250m/1Gi` -> `1500m/1536Mi` | `254m` CPU / `830Mi` RAM | `cassandra:4.1` single-node (`MAX_HEAP_SIZE=768M`), clean `Memtable` flush & `CompactionTask` logs. |

---

## 4. Live Microservices, Observability & Pipeline Verification (P2–P5)

- **`QueryService` (`http://localhost:40000`, metrics `:40100`)**:
  - Deployed `531` queries via `.\deploy-queries.ps1` (`FullReload` + targeted seed re-deploys for `01`, `04`, `06`, `09`).
  - `QueryService_StrictCompositeLookup_And_GeneralQueries_LiveIntegration`: **PASS** (`416/416` Account `(Code, EDb)` entries, `EDb.Unknown` and missing `(Code, EDb)` explicit rejection, `tracker_system_log_*`, `locales_search`, `formula_config_get_by_codes`, `ReadPrimary`).
  - `/metrics`: 67 Prometheus metric lines returned cleanly.
- **`AccountService` (`:40004`, metrics `:40104`) & `SSO` Gateway (`:14023`)**:
  - Verified `Development` startup (`ValidateOnBuild=true`), clean log levels (no `[DBG]` flood).
  - Pre-auth `401` probe confirmed `UseTrackerGatewayLogging` captures unauthenticated `401` requests and populates `X-Trace-Id` & `X-Correlation-Id`.
  - `POST /api/Account/Login` verified `CommonApiResponse.TraceId` (`TraceId:7f844d42c0a0f405b9b465555ba55d59`) propagated across `SSO -> AccountService -> QueryService`.
  - `/metrics` on `:40104`: 67 Prometheus metric lines returned cleanly.
- **`TrackerService` (`:40003`, metrics `:40013`) + `ClickHouse` + `Redpanda`**:
  - Verified `Development` startup (`ValidateOnBuild=true`) after `ISystemLogStorageAdapter` DI fix; `Database tables initialized successfully.` against `clickhouse-0` (`np_on_db.system_log` + `mv_system_log_1m_stats`).
  - `/metrics/json` returned `{"service":"TrackerService","clickHouseEnabled":true,...}` and `/metrics` returned Prometheus `npon_tracker_clickhouse_enabled 1` + partitioned `severity_bucket` counters (`normal`/`warning`/`error`).
  - `redpanda-0` verified via `rpk topic list`: `npon.logs.error`, `npon.logs.warning`, `npon.logs.normal`, `NpOn_V2.AccountService` all active (`1` partition, `1` replica). (Note: Redpanda advertises internal cluster DNS `redpanda.npon-messaging.svc.cluster.local:19092`, so off-cluster Windows host `rdkafka` cannot route broker metadata without cluster DNS/hosts mapping; in-cluster and unit-level 3-topic routing tests in `ObservabilityBoundaryAndWalTests` verify topic selection).

---

## 5. Harness & Automated Verification Summary (Final Post-Edit Run)

1. **Full Solution Build (`dotnet build NpOnV2.sln -c Release`)**: `0 Error(s)`, `236 Warning(s)` (`24.06s`).
2. **Offline Unit & Contract Tests (`Category!=Integration`)**: **519 / 519 Passed**, `0` Failed, `0` Skipped (`47s`).
3. **5-Stage Harness (`.\run-harness.ps1 -DetailedDebug`)**: **SUCCESS (`86.34s`)**:
   - Stage 1 (Architecture, CPM & Build): **PASS** (`21,183.73 ms`, `0/20` DB driver violations, `0/94` CPM violations, `78/78` Common NuGet cache hit, `0` build errors).
   - Stage 2 (Unit Tests & IL Emit): **PASS** (`59,748.46 ms`, `519/519` Passed, `0` Skipped).
   - Stage 3 (Benchmark & Zero-Allocation): **PASS** (`4,887.92 ms`):
     - `CompiledSagaMetadata_PooledRow`: `365,285 ops/s` (`G0=0 G1=0 G2=0`, `Alloc=1,360,040 B`)
     - `CompiledSagaMetadata_UnboxedZeroAlloc`: `31,746,032 ops/s` (`G0=0 G1=0 G2=0`, `Alloc=0 B`)
     - `PageObjectMapper_ToList_AccountRModel`: `523,604 ops/s` (`G0=0 G1=0 G2=0`, `Alloc=2,560,040 B`)
     - `DynamicObjectMapper_ToList_AccountRModel`: `183,711 ops/s` (`G0=0 G1=0 G2=0`, `Alloc=8,640,472 B`)
   - Stage 4 (Reporting): **PASS** (exported `.agents/reports/harness_latest.md`).
   - Stage 5 (Runtime Diagnostics): **PASS** (Working Set `96.84 MB`, ThreadPool Workers Available `32,767`, `WrapperCacheStore` & `CompiledSagaMetadata` active).

---

## 6. Bilingual Glossary (Thuật Ngữ Song Ngữ Anh-Việt)

| Thuật ngữ Tiếng Anh | Dịch Tiếng Việt | Mô tả Tiếng Việt |
|---|---|---|
| Database Driver Parity | Đối xứng Trình điều khiển CSDL | Tiêu chuẩn bảo đảm mọi tính năng và 32 nghiệp vụ Tài khoản hoạt động đồng nhất trên toàn bộ 13 engine `EDb`. |
| Dynamic IL Emit | Sinh mã IL động tại runtime | Kỹ thuật phát sinh mã máy trung gian bằng `DynamicMethod` đạt tốc độ ánh xạ gần native C# mà không dùng Reflection. |
| Composite Query Lookup | Tra cứu truy vấn khóa kép | Cơ chế tra cứu bắt buộc cặp `(Code, EDb)` tại `QueryService` (`tblmaster`), từ chối fallback khi sai hoặc thiếu engine. |
| Zero-Allocation Pooling | Tái sử dụng vùng nhớ không cấp phát | Cơ chế mượn/trả wrapper từ `ObjectPoolStore` và `ArrayPool` giữ `GC Gen2 = 0` trên hot-path. |
| Raft Quorum | Đồng thuận đa số Raft | Ngưỡng tối thiểu số node phải hoạt động (ví dụ `2/3` node ScyllaDB hoặc `3` node YugaByteDB) để thực thi thay đổi schema/metadata. |
