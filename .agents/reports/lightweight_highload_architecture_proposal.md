# NpOn.Net-V2: Kiến Trúc Dịch Vụ Siêu Nhẹ & Chịu Tải Cao (R5 Architecture Proposal)

> **Status**: **Proposal Only — Zero Code / Config / Proto / Test Modifications**  
> **Date**: 2026-12-12 (UTC+7)  
> **Baseline Evidence**: [`db_parity_evaluation_report.md`](./db_parity_evaluation_report.md), [`FINAL_VERIFICATION_REPORT.md`](C:/Users/duc18/.gemini/antigravity/scratch/teamwork/04309226-596c-43cb-b4a5-4336c950815f/.agents/teamwork/teamwork_orchestrator_1/FINAL_VERIFICATION_REPORT.md), `.NET 10.0` (`x64`), `k3s` (`v1.34.5+k3s1`).

---

## Executive Overview

Following completion of **R1–R4** (renaming `GeneralService` to `QueryService`, strict composite `(Code, EDb)` lookup, 13-engine Account parity across 32 operations, and P1–P5 reliability/GC fixes), the `NpOn.Net-V2` platform passes **519/519** offline tests, **13/13** live database engines, and **4/4** zero-Gen2 micro-benchmarks (`CompiledSagaMetadata_UnboxedZeroAlloc` at **31.75M ops/s**, `0 B/op`).

However, live multi-threaded stress runs and code inspection reveal clear structural headroom for **memory footprint reduction**, **tail-latency (P99) stabilization**, and **higher horizontal concurrency** under high AIoT workloads. This proposal evaluates concrete, empirically grounded architecture options without changing any source code.

---

## 1. Current Baseline & Measured Bottlenecks

### 1.1 Host & DI Weight of `HttpCommonProgram` on gRPC-Only Workers

All three internal backend workers (`MicroServices/Query/Service/NpOn.QueryService/Program.cs`, `MicroServices/Account/Service/NpOn.AccountService/Program.cs`, `MicroServices/Tracker/Service/NpOn.TrackerService/Program.cs`) inherit from **`HttpCommonProgram` (*Lớp nền khởi chạy HTTP dùng chung*)** (`Common/Applications/NpOn.CommonHttpApplication/HttpCommonProgram.cs`), even though all three set `protected override bool UseControllers => false;`.

By inspecting `HttpCommonProgram.csproj`, `CommonProgram.cs`, and the three service `Program.cs` files, internal gRPC-only workers unconditionally drag in:
- **Full `WebApplication.CreateBuilder(args)` + ASP.NET Core MVC/API Stack**: `HttpCommonProgram.csproj` pulls `tusdotnet`, `Microsoft.AspNetCore.Authentication.JwtBearer`, `System.IdentityModel.Tokens.Jwt`, and `Serilog.AspNetCore`, while `CommonProgram.ConfigureBaseServices` registers `AddHttpContextAccessor()`, `UseDefaultForwardHeaderOptionMode()`, `UseDefaultCompressMode()` (`AddResponseCompression`), `UseDefaultKeyGenerationMode()` (ASP.NET `DataProtection` key ring), `UseDefaultAuthorizationMode()`, `UseDefaultAuthenticationMode()`, `AddCors()`, and `InterServiceTokenService` / certificate rotation scaffolding.
- **Per-Request HTTP Middleware Overhead on Internal East-West gRPC Calls**: `CommonProgram.ConfigureBasePipeline` runs remote-IP capture lambda, OWASP HTTP security header injection lambda (`X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `X-XSS-Protection`), `UseRouting()`, `UseResponseCompression()` checks, `UseCors()`, `UseAuthentication()`, `UseAuthorization()`, and `UseGrpcServerAuth(...)` on every internal binary HTTP/2 RPC frame—work that only belongs on the external **Thin Edge Gateway** (*Cổng biên mỏng*) (`Controllers/NpOn.SSO`).
- **Kubernetes Pod Footprint Allocation**: Because of the full web host + pre-allocated pools + messaging clients, current manifests (`Kubernetes/04-npon-apps/*.yaml`) reserve `256Mi–512Mi` RAM requests and `1Gi–2Gi` RAM limits per worker pod (`query-service`: `256Mi/1Gi`; `account-service`: `512Mi/2Gi`; `tracker-service`: `256Mi/1536Mi`; `sso-controller`: `512Mi/2Gi`). Baseline empty-load `WorkingSet` in Stage 5 harness alone is already **`96.84 MB`**.

### 1.2 L1/L2 Query Cache, Serialization & Row-Hydration Overhead

1. **L1 Cache Hit Still Allocates Heap Objects (`QueryProtoCommandClient.cs`)**:
   - In `MicroServices/Account/StorageAdapter/NpOn.AccountStorageAdapter/QueryProtoClient/QueryProtoCommandClient.cs` (lines 47–76, 115–120, 228–258), `QueryCommandL1Cache` uses `ConcurrentDictionary<string, CacheEntry>` keyed by formatted string `$"{code}:{(int)dbType}"` (allocating a `string` on every `TryGet` lookup).
   - On every L1 cache hit, `CloneExecuteCommand(cachedSpec)` iterates `spec.Parameters.Count` and allocates a brand-new `INpOnDbCommandParam[]` array, a new `NpOnDbCommandParam` / `NpOnDbCommandParam<NpgsqlDbType>` per parameter, and a new `NpOnDbExecuteCommand` instance, instead of reusing an immutable template + pooled parameter slots.
2. **L2 Cache & Cross-Service Protobuf Re-Serialization (`FldMasterService.cs`)**:
   - On L1 miss, `QueryService` resolves `List<TblFldRModel>` from `WrapperCacheStore<string, List<TblFldRModel>>`, re-maps fields into `CommandRModel` + `RepeatedField<NpOnDbCommandParamRModel>` (`Google.Protobuf` messages), and serializes across gRPC even though query metadata is static between rare `deploy-queries.ps1` syncs.
3. **ClickHouse `Gen2` GC Regression (`db_parity_evaluation_report.md` §2)**:
   - Across all 13 `EDb` engines under 16-thread and 32-thread stress, **12 out of 13 engines achieved `Gen2 = 0`**.
   - **Only `ClickHouse` triggered `Gen0: 23 / Gen1: 22 / Gen2: 22` (16T) and `Gen0: 49 / Gen1: 48 / Gen2: 47` (32T)** (`98.1` and `71.2` ops/s, `P99 = 286–1,007 ms`). This stems from `ClickHouse.Client` HTTP response stream/buffer allocations combined with synchronous `ReplacingMergeTree FINAL` scans and `ALTER TABLE ... UPDATE ... SETTINGS mutations_sync = 1` mutations (which even hit a transient `Code: 241 MEMORY_LIMIT_EXCEEDED (4.06 GiB / 3.60 GiB)` under a `4Gi` pod limit).
4. **Dynamic IL Emit Hydration Cost Gap (`FINAL_VERIFICATION_REPORT.md` §2 & `db_parity_evaluation_report.md` §5)**:
   - `CompiledSagaMetadata_UnboxedZeroAlloc` runs at **`31,746,032 ops/s` (`0 B/op`, `Gen0=0/Gen1=0/Gen2=0`)**, whereas `DynamicObjectMapper_ToList_AccountRModel` runs at **`183,711 ops/s` (`8,640,472 B` across 10k ops ≈ `864 B/op`)** and `PageObjectMapper_ToList_AccountRModel` at **`523,604 ops/s` (`2,560,040 B` ≈ `256 B/op`)** due to `List<T>` growth, `DataWrapper` boxing on value types, and wrapper allocation before returning to `ObjectPoolStore`.

### 1.3 Connection Pool, Messaging & Database Engine Scaling Bottlenecks

Measured directly in M4b (`db_parity_evaluation_report.md` §2–§3) and live probes (`FINAL_VERIFICATION_REPORT.md` §2–§3):

| Bottleneck Area | Observed Evidence in M4b / Live Probes | Root Cause |
|---|---|---|
| **Static `SemaphoreSlim` + 30s Acquire Timeout** | `BaseDbFactoryWrapper` enforces static connection caps + up to `30s` acquire wait (`FINAL_VERIFICATION_REPORT.md` §4.10) | Static concurrency caps cannot shrink during DB brownouts (causing **Cascading Failure** (*Lỗi sập dây chuyền*) / **Connection Pool Starvation** (*Cạn kiệt hồ kết nối*)) nor expand safely on sub-millisecond reads. |
| **ElasticSearch Write Refresh Latency** | `55.0 ops/s` (16T), `118.7 ops/s` (32T), **`P99 = 1,016.6–1,022.9 ms`**, `945 MiB` RSS | Synchronous `?refresh=wait_for` on `Index` and `?refresh=true` on `DeleteByQuery` forces Lucene segment flush per write RPC to guarantee immediate Read-Your-Own-Writes (RYOW). |
| **YugaBytePg Raft Consensus Tail Latency** | `117.1 ops/s` (16T), `192.1 ops/s` (32T), **`P99 = 1,602.9–3,017.4 ms`**, `~2.27 GiB` combined RSS (3 nodes, `RF=3`) | Cross-pod Raft `UpdateConsensus` (~90ms callback warnings) under 32T concurrent `Write` + `Read` bursts; requires 3 TServer/Master pods (`~2.27 GiB` minimum viable). |
| **Neo4J Bolt Serialization** | `88.9 ops/s` (16T), `141.1 ops/s` (32T), `P99 = 536–577 ms`, **`987m` CPU / `615 MiB` RSS** | Single-node Bolt transaction contention and Cypher query-plan locking under concurrent `MERGE`/update operations. |
| **ScyllaDB Minimum Quorum Footprint** | 1-node `OperationTimedOut`; **2 nodes minimum (`322 MiB` RSS)** for Raft quorum + `RF=3` | **`consistent_cluster_management: true`** enforces Raft metadata quorum; single-node dev footprints cannot bootstrap DDL without quorum >= 2. |
| **DuckDB Single-Writer Lock** | `203.6 ops/s` (16T), `218.2 ops/s` (32T), `P99 = 298–417 ms` | In-process file/memory database serializes concurrent write transactions internally. |
| **Kafka (`Redpanda`) Startup Coupling** | `IsUseKafka=true` + unreachable advertised FQDN stalls startup / drops off-cluster routing (`FINAL_VERIFICATION_REPORT.md` §3.4) | Synchronous broker metadata handshake on host initialization rather than lazy non-blocking background producer warmup. |

### 1.4 Container Image & Memory Footprint Baseline

- **Image Footprint**: Current chiseled images (`mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled`) weigh **137 MB – 210 MB** per service (`AGENTS.md` §7) because every microservice bundles the full ASP.NET Core shared framework + MVC + `CommonHttpApplication` + reflection-heavy dependencies (`Newtonsoft.Json` / `StackExchange.Redis` / `Npgsql` / `RabbitMQ.Client` / `Confluent.Kafka`).
- **Combined 4-Pod App Floor (`npon-apps`)**: `sso-controller` (`512Mi/2Gi`) + `account-service` (`512Mi/2Gi`) + `query-service` (`256Mi/1Gi`) + `tracker-service` (`256Mi/1536Mi`) = **`1.5 GiB` requests / `6.5 GiB` limits** before counting Envoy sidecars (`~50–100 MiB` each) or database engines.

---

## 2. Ultra-Lightweight Service Runtime Models (Options & Trade-Offs)

To eliminate wasted RAM and middleware latency while strictly preserving **Dynamic IL Emit** (*Sinh mã trung gian IL động lúc chạy*) on data-access hot paths, three candidate runtime models are proposed below.

### Model A: Split `GrpcWorkerHost` (`WebApplication.CreateSlimBuilder`) from `HttpCommonProgram` (Recommended Default)

- **Core Idea**: Separate `CommonProgram` into two distinct base hosts:
  1. **`HttpEdgeProgram`** (evolving `HttpCommonProgram` exclusively for `Controllers/NpOn.SSO` and future Domain BFFs): keeps MVC `AddControllers()`, JSON options, CORS, `UseForwardedHeaders()`, `RateLimiter`, `TokenValidatorExtUse`, Swagger/Proto export, and `UseTrackerGatewayLogging()`.
  2. **`GrpcWorkerHost`** (new lightweight base for `QueryService`, `AccountService`, `TrackerService`): builds on **`WebApplication.CreateSlimBuilder(args)`** (`Kestrel` HTTP/2-only + minimal HTTP/1.1 `/metrics` endpoint via `Results.Text` instead of MVC).
- **What Gets Removed from `QueryService` / `AccountService` / `TrackerService`**:
  - Zero MVC `ControllerFeatureProvider` / `ApplicationPartManager` assembly scanning.
  - Zero `ResponseCompression`, `CORS`, `ForwardedHeaders`, `tusdotnet`, `RateLimiter`, and `Session`/cookie middleware.
  - Zero per-request OWASP browser HTTP header lambda (`X-Frame-Options`, `X-XSS-Protection`) on internal `h2c` gRPC calls.
  - Compile-time stripped unused ASP.NET Core endpoints; retain **zero-reflection** `GrpcHeaderConfig` / `GrpcServerAuthMiddleware` (or pure gRPC `Interceptor`) + `IObjectPoolStore` + **Dynamic IL Emit** (`DynamicMethod`).
- **Expected Impact**: **35%–45% lower worker RSS** (`~97 MB` -> `~55–65 MB` idle), **2x faster cold start**, and lower per-RPC CPU allocation without breaking a single `DynamicMethod` IL Emit mapper.

### Model B: `.NET 10` Native AOT / ReadyToRun + IL-Trimmed Chiseled Containers (Hybrid Split)

- **Critical Compatibility Caveat (Dynamic IL Emit vs Native AOT)**:
  - **Native AOT (`<PublishAot>true</PublishAot>`) disables `System.Reflection.Emit.DynamicMethod` machine-code generation at runtime** (`PlatformNotSupportedException` / fallback to slow interpretation). Per `AGENTS.md` §3, **Dynamic IL Emit MUST NEVER be disabled or replaced by Reflection** on Unified UDAL hot paths!
  - Therefore, **pure Native AOT is NOT viable for UDAL data workers (`AccountService`, `QueryService`, `TrackerService`)** unless IL Emit were replaced by compile-time Roslyn Source Generators (high engineering rewrite cost, and loses runtime schema-dynamic `NameToIndexMap` flexibility across 13 engines).
- **Recommended Hybrid Model B**:
  1. **Stateless Edge (`NpOn.SSO` Thin Edge / YARP Proxy) & CLI Tools (`deploy-queries`)**: Compile with **Native AOT** + `[JsonSerializable]` System.Text.Json source generation + `ASP.NET Core SlimBuilder` -> **25–45 MB container image**, **15–30 MB RSS**, **< 30 ms cold start**.
  2. **UDAL Data Workers (`AccountService`, `QueryService`, `TrackerService`)**: Compile with **`ReadyToRun` (`<PublishReadyToRun>true</PublishReadyToRun>`) + Tiered PGO + Selective Trimming (`PublishTrimmed=true` with explicit `[DynamicallyAccessedMembers]` / `TrimmerRootAssembly` on UDAL ReadModels & `protobuf-net` contracts) on `aspnet:10.0-noble-chiseled` (or `runtime-deps` self-contained trimmed)** -> preserves 100% JIT + **`DynamicMethod` IL Emit**, cuts startup JIT latency by **~50%**, and shrinks images from **137–210 MB** down to **~75–105 MB**.

### Model C: Consolidated Modular Monolith vs Sharded Stateless Worker Pods

- **Consolidated Profile ("Edge-Compact" Topology for Resource-Constrained AIoT Nodes / Small k3s Clusters)**:
  - Co-locate **`QueryService` L1/L2 Engine inside `AccountService`** (or embed `QueryService` as an in-process **Modular Monolith** (*Đơn khối mô-đun hóa*) library behind `IQueryCommandClient` while keeping `FldMasterProtoService` mapped on the same Kestrel process for `TrackerService` & `deploy-queries.ps1`).
  - Eliminates 1 entire pod, 1 Envoy sidecar, 1 Kestrel instance, Redis Pub/Sub L1 invalidation hops for Account queries, and gRPC Protobuf serialization between `AccountService` <-> `QueryService` (**0 ms network RTT** for `QueryService` lookups!).
- **Sharded Stateless Pod Profile ("Cloud-Scale" Topology for High Throughput)**:
  - Keep `SSO`, `AccountService`, `QueryService`, and `TrackerService` as independent stateless pods behind **Headless Service (`clusterIP: None`)** (*Dịch vụ Kubernetes không IP ảo*) + Envoy L7 `ROUND_ROBIN` so CPU-bound JWT/Argon2id auth (`AccountService`), metadata caching (`QueryService`), and ClickHouse ingestion (`TrackerService`) scale via separate HPAs.
- **Hybrid Recommendation**: Maintain clean `IQueryCommandClient` / `IFldMasterService` interfaces so **the exact same codebase** can deploy as **Sharded Pods** in production clusters OR **Consolidated `Account+Query` Pod** on constrained edge/k3s boxes by toggling an in-process vs gRPC DI binding.

### Runtime Model Comparison Matrix

| Metric / Dimension | Current Baseline (`HttpCommonProgram`) | Model A (`GrpcWorkerHost` SlimBuilder) | Model B (Hybrid AOT Edge + R2R Trimmed Workers) | Model C (Consolidated `Account+Query` Edge Pod) |
|---|---|---|---|---|
| **Worker Pod RAM (Idle / Burst)** | `97 MB` / `256–512 MB` | `55–65 MB` / `150–256 MB` | Edge `20–35 MB` / Worker `50–80 MB` | `80–110 MB` total (saves 1 full pod + sidecar) |
| **Container Image Size** | `137–210 MB` | `120–160 MB` | Edge `30–45 MB` / Worker `75–105 MB` | `~145 MB` (1 image instead of 2) |
| **Cold Start Time** | `~1.5–2.5 s` | `~0.6–1.0 s` | Edge `< 50 ms` / Worker `~0.35–0.6 s` | `~0.7 s` |
| **Dynamic IL Emit Safety** | **100% Preserved** | **100% Preserved** | **100% Preserved** (on R2R JIT workers; AOT only on Edge/CLI) | **100% Preserved** |
| **Inter-Service Lookup Hop** | gRPC `Account -> Query` | gRPC `Account -> Query` | gRPC `Account -> Query` | **In-process 0-hop** (`Account <-> Query`) |
| **Implementation Risk** | Baseline | **Low** | **Medium** (trimming roots testing) | **Low–Medium** (DI toggle) |

---

## 3. High-Load Concurrency, Caching & Resilience Models

### 3.1 Lock-Free L1 `FrozenDictionary` + Zero-Copy `ReadOnlyMemory<byte>` / Pooled Parameters

To eliminate the per-hit allocations in `QueryProtoCommandClient.CloneExecuteCommand` and string formatting in `QueryCommandL1Cache.BuildCacheKey`:
1. **Immutable Snapshot Swap via `FrozenDictionary<QueryCacheKey, CompiledQueryTemplate>`**:
   - Define `public readonly record struct QueryCacheKey(string Code, EDb DbType);` (implementing `IEquatable<QueryCacheKey>`, zero string concatenation, zero heap allocation per lookup).
   - Store compiled query templates in a volatile reference to an immutable **`FrozenDictionary<QueryCacheKey, CompiledQueryTemplate>`** (`.NET 8+` / `.NET 10` lock-free hash lookup, ~2–3x faster reads than `ConcurrentDictionary` with **zero lock contention**).
   - On `QuerySyncBroadcast` updates, build the next `FrozenDictionary` snapshot off the request hot path and swap atomically via `Interlocked.Exchange(ref _snapshot, nextSnapshot)`.
2. **Pre-Bound Parameter Templates & `ArrayPool<INpOnDbCommandParam>.Shared`**:
   - Instead of `CloneExecuteCommand` allocating `new INpOnDbCommandParam[N]` + `new NpOnDbCommandParam(...)` per execution, `CompiledQueryTemplate` stores pre-resolved `ReadOnlyMemory<byte>` UTF-8 SQL/JSON command bytes + pre-typed `ParameterSlot[]` (`ParamName`, `EDb`, `int? ParamType`, `int OrderSort`).
   - Callers rent a pooled `INpOnDbCommandParam[]` slice (`ArrayPool<INpOnDbCommandParam>.Shared.Rent(slotCount)`) or pass a value-tuple/struct parameter binder and return the array in `finally` — targeting **0 bytes managed allocation per L1 query dispatch** (matching `CompiledSagaMetadata_UnboxedZeroAlloc` at `0 B/op`).

### 3.2 gRPC HTTP/2 Connection Multiplexing & L7 Load Balancing

- **Prevent Single-Connection HTTP/2 Stream Saturation**:
  - HTTP/2 defaults to `MAX_CONCURRENT_STREAMS` (typically `100` streams per TCP socket). Under `1,000+` concurrent RPCs between `SSO -> AccountService -> QueryService`, a single `SocketsHttpHandler` HTTP/2 connection queues new streams behind TCP/stream limits!
  - Enable **`SocketsHttpHandler.EnableMultipleHttp2Connections = true`** (combined with `PooledConnectionIdleTimeout`, `KeepAlivePingDelay = 30s`, `KeepAlivePingTimeout = 10s`) in `Common/Extensions/NpOn.CommonGrpcCall/` so `GrpcChannel` automatically opens additional HTTP/2 connections when active streams exceed `100`.
- **Headless Service (`clusterIP: None`) + Envoy `STRICT_DNS` vs Client-Side Subchannel Pool**:
  - Preserve **Headless Service** + Envoy `STRICT_DNS` `ROUND_ROBIN` for L7 pod-level distribution in service-mesh mode (`GLOSSARY.md` §2).
  - For direct non-Envoy `Jwt` / `Mtls` deployments, configure `GrpcChannelOptions.ServiceConfig` with `RoundRobinConfig` + `DnsResolver` refresh (`30s`) so horizontal replicas receive balanced RPC streams without sticky `ClusterIP` pinning.

### 3.3 Adaptive Concurrency Limiters (Replacing Static `SemaphoreSlim` Starvation)

- **Problem with Current Static `SemaphoreSlim`**: Fixed `PostgresConnectionNumber` / semaphore limits with `30s` wait timeouts either under-utilize fast engines (`Redis` at `8,525 ops/s`, `ScyllaDb` at `5,533 ops/s`) or cause `30s` thread/Task pileups when a slower DB (`YugaBytePg` at `P99 = 3.0s`, `ElasticSearch` at `P99 = 1.0s`) degrades.
- **Proposed Model — Little's Law / AIMD Concurrency Gate (`AdaptiveConcurrencyLimiter`)**:
  - Wrap `BaseDbDriverFactory` connection acquisition with an **Additive-Increase / Multiplicative-Decrease (AIMD)** / **Vegas RTT-gradient** concurrency limiter per `(FactoryOptionCode, EDb)` pool:
    - Measure baseline `minRtt` (e.g., rolling minimum latency over 60s window).
    - Compute target queue depth `queueEst = inFlight * (1 - minRtt / sampleRtt)`.
    - Slowly increment `limit += 1` when `queueEst < alpha` (healthy throughput scaling); rapidly contract `limit = max(minLimit, (int)(limit * 0.8))` when `queueEst > beta` or transport errors spike.
    - Replace the `30s` acquire stall with **bounded short wait (e.g., `250–1,000 ms`) + immediate fail-fast `EDbError.Busy / Shed`** so `AccountService` / `SSO` never exhaust ThreadPool workers (`Cascading Failure`).

### 3.4 Partitioned `Channel<T>` Async Write Batching & ClickHouse Zero-Gen2 Pipeline

1. **ClickHouse Zero-Gen2 Ingestion & Read Optimization (`TrackerService` & Analytics)**:
   - M4b proved **`ClickHouse` was the sole engine with `Gen2 > 0` (`22` at 16T, `47` at 32T)** and hit a `4.06 GiB` cgroup spike on synchronous `ALTER TABLE ... UPDATE ... SETTINGS mutations_sync = 1`.
   - **Fix in Architecture**:
     - Switch mutable/audit workloads in ClickHouse to **append-only versioned inserts** (`INSERT INTO ...` with `ReplacingMergeTree(updated_at, is_deleted)` and `async_insert=1, wait_for_async_insert=0` for telemetry) — eliminating `ALTER TABLE ... UPDATE` mutations completely!
     - Use ClickHouse **Native Binary Protocol / RowBinary stream writer** backed by `ArrayPool<byte>.Shared` buffers (instead of per-request HTTP `StreamReader` / string materialization in `ClickHouse.Client`) and partitioned `Channel<TrackerLogEntry>` (`Error` / `Warning` / `Normal` bounded channels with batch sizes `256–1,024` rows per flush), reducing ClickHouse `Gen2` collections from **`47` -> `0`** and boosting write throughput >10x.
2. **Account High-Load Async Write Batching (`AccountLoginHist` / `SagaOutbox`)**:
   - Coalesce non-blocking audit/session-history writes (`account_login_hist_insert`, `TrackerLog`) through partitioned bounded `Channel<T>` batchers using PostgreSQL `NpgsqlBinaryImporter` (`COPY ... FROM STDIN BINARY` — already proven at `350,000+ rec/s` in `NpOn.Saga`) or `UNNEST` batch arrays under burst login traffic.

### 3.5 Read-Replica Hedged Requests, EWMA Circuit Breakers & Edge Load Shedding

- **EWMA Health Scoring + Hedged Reads in `ReadReplicaExecutor`**:
  - Enhance `ReplicaPoolRouter` (`RoundRobin` / `LeastActive`) with **Exponentially Weighted Moving Average (EWMA)** (*Trung bình trượt trọng số mũ*) latency + error-rate tracking so degraded replicas (e.g., slow YugaByte TServer or recovering Scylla node) automatically receive near-zero traffic weight before hard failures occur.
  - For pure idempotent `EQueryAccessMode.Read` queries exceeding `hedgeDelay = P95 * 1.5` (e.g., `25 ms` on Postgres), fire a **hedged backup read** (*Đọc dự phòng song song*) to a second healthy replica and cancel the slower task upon first completion, capping read **P99 latency**.
- **Priority-Based Load Shedding (*Sa thải tải theo độ ưu tiên*) at `NpOn.SSO` Edge**:
  - Classify incoming traffic into 3 priority tiers before dispatching downstream gRPC:
    1. **P0 Critical (Auth / Token Refresh / Revoke)**: Protected reserved concurrency slice (`40%` minimum guarantee), shed only at extreme CPU/memory exhaustion.
    2. **P1 Standard (Account Profile / Permissions / CRUD)**: Subject to AIMD concurrency & per-user token-bucket rate limits.
    3. **P2 Best-Effort (Search / Telemetry / Non-critical Dashboard Queries)**: Shed immediately (`503 Service Unavailable` + `Retry-After`) when `TrackerLogChannelPublisher` drops or downstream AIMD gate saturates, protecting P0 login availability.

---

## 4. Database Engine Tiering & Workload Placement Strategy

Grounded directly in M4b's **13-engine 32-operation benchmark results** (`db_parity_evaluation_report.md` §2–§3), **do not treat all 13 `EDb` engines as interchangeable primary OLTP stores**. Assign workloads to the tier matching each engine's measured strengths:

| Tier | `EDb` Engines | M4b 32T Measured Throughput & P99 | M4b Pod RSS & Min Viable | Recommended Workload Placement in `NpOn.Net-V2` |
|---|---|---|---|---|
| **Tier 1: Ultra-Low Latency Cache & Wide-Column Hot Path** | `Redis` (`6`), `ScyllaDb` (`2`) | **Redis**: `8,525.7 ops/s` (`P99 9.79 ms`, `G2=0`)<br>**ScyllaDb**: `5,533.5 ops/s` (`P99 10.30 ms`, `G2=0`) | Redis: `8 MiB`<br>ScyllaDb: `322 MiB` (min `2` nodes for Raft) | Ephemeral sessions, JWT blacklist, L1/L2 Pub/Sub invalidation (`Dragonfly`/`Redis`), high-frequency AIoT device/sensor state & append-mostly lookups (`ScyllaDb`). |
| **Tier 2: Primary Transactional OLTP** | `Postgres` (`3`), `MongoDb` (`4`), `Mssql` (`5`), `MySql` (`10`) | **Postgres**: `2,567.6 ops/s` (`P99 121.6 ms`, `G2=0`)<br>**MongoDb**: `2,274.9 ops/s` (`P99 66.7 ms`, `G2=0`)<br>**Mssql**: `1,994.6 ops/s` (`P99 321.4 ms`, `G2=0`)<br>**MySql**: `1,756.8 ops/s` (`P99 88.9 ms`, `G2=0`) | Postgres: `406 MiB`<br>MongoDb: `224 MiB`<br>MySql: `500 MiB`<br>Mssql: `1,428 MiB` (`2Gi` min) | **Postgres** remains System-of-Record for `Account` ACID + `NpOn.Saga` Outbox/Inbox (`BinaryMerge` + `RETURNING`) + `QueryService` `tblmaster`; `MongoDb`/`MySql`/`Mssql` for tenant/domain adapters requiring document or legacy RDBMS compatibility. |
| **Tier 3: Geo-Distributed SQL & Embedded Edge** | `YugaBytePg` (`8`), `Sqlite` (`14`), `DuckDb` (`15`) | **Sqlite**: `3,542.5 ops/s` (`P99 29.1 ms`, `G2=0`)<br>**DuckDb**: `218.2 ops/s` (`P99 416.8 ms`, `G2=0`)<br>**YugaBytePg**: `192.1 ops/s` (`P99 3,017.4 ms`, `G2=0`) | Sqlite/DuckDb: `0` pods (in-proc)<br>YugaBytePg: `2.27 GiB` (3 nodes `RF=3`) | **YugaBytePg** strictly for multi-AZ/multi-region strong-consistency requirements (accepting Raft latency & `2.3 GiB` floor); **Sqlite** for offline/edge single-node AIoT gateways & deterministic unit tests; **DuckDb** for local Parquet/OLAP batch analytics (not concurrent OLTP writes). |
| **Tier 4: Specialized Search, Analytics, Graph & Legacy** | `ClickHouse` (`9`), `ElasticSearch` (`7`), `Neo4J` (`11`), `Cassandra` (`1`) | **Cassandra**: `605.4 ops/s` (`P99 117.3 ms`, `G2=0`)<br>**Neo4J**: `141.1 ops/s` (`P99 536.0 ms`, `G2=0`)<br>**ElasticSearch**: `118.7 ops/s` (`P99 1,016.6 ms`, `G2=0`)<br>**ClickHouse**: `71.2 ops/s` (`P99 1,007.3 ms`, `G2=47`) | Cassandra: `830 MiB`<br>Neo4J: `615 MiB`<br>ElasticSearch: `945 MiB`<br>ClickHouse: `651 MiB` (`4Gi` limit) | **ClickHouse** exclusively for append-only `TrackerService` logs/time-series (never row-by-row mutations); **ElasticSearch** for eventual-consistency full-text search without `?refresh=true` on hot writes; **Neo4J** for async-synced RBAC/relationship graph queries; prefer `ScyllaDb` over `Cassandra` (`9x` higher throughput, `<40%` RAM). |

---

## 5. Phased Adoption Roadmap & Quantitative Target Estimates

### Phase 1: Quick Wins — Zero-Waste Worker Host & Zero-Gen2 Hot Path (Est. 1–2 Weeks)
- Extract `GrpcWorkerHost` (`WebApplication.CreateSlimBuilder`) from `HttpCommonProgram` for `QueryService`, `AccountService`, and `TrackerService`; retain `HttpEdgeProgram` only for `NpOn.SSO`.
- Replace `ConcurrentDictionary<string, CacheEntry>` + `CloneExecuteCommand` in `QueryProtoCommandClient` with `FrozenDictionary<QueryCacheKey, CompiledQueryTemplate>` + `ArrayPool<INpOnDbCommandParam>.Shared`.
- Enable `SocketsHttpHandler.EnableMultipleHttp2Connections = true` across all internal gRPC channels.
- Eliminate synchronous `ClickHouse` `ALTER TABLE ... UPDATE` mutations and `FINAL` scans on hot ingestion paths (adopt append-only `ReplacingMergeTree` + `ArrayPool<byte>` streaming).

### Phase 2: Adaptive Resilience & Hybrid Trimmed Builds (Est. 3–4 Weeks)
- Introduce AIMD `AdaptiveConcurrencyLimiter` in `BaseDbDriverFactory` (replacing static `SemaphoreSlim` + `30s` acquire stall).
- Add EWMA scoring + optional hedged reads (`EQueryAccessMode.Read`) in `ReadReplicaExecutor` and P0/P1/P2 priority load shedding at `NpOn.SSO`.
- Enable `PublishReadyToRun` + tested `PublishTrimmed` (`chiseled`) on worker microservices while keeping **100% JIT Dynamic IL Emit** intact.

### Phase 3: Edge Native AOT & Optional Consolidated Topology (Est. 4–6 Weeks)
- Convert `NpOn.SSO` (or separate `YARP` Thin Edge proxy) and `deploy-queries` CLI to **`.NET 10` Native AOT** (`[JsonSerializable]` source-gen).
- Offer an optional **Edge-Compact** DI deployment flag embedding `QueryService` inside `AccountService` for small single-node AIoT installations.

### Quantitative Before vs. After Target Estimates

| KPI / Dimension | Current Baseline (Measured M4b) | After Phase 1 Targets | After Phase 2–3 Targets |
|---|---|---|---|
| **Internal Worker Pod RSS (`Account` / `Query` / `Tracker`)** | `~97 MB` idle / `256–512 MiB` req | `55–70 MB` idle (`-35%`) | `45–60 MB` idle (`-45%`), Edge AOT `20–35 MB` |
| **Container Image Size** | `137–210 MB` (`aspnet:10.0-chiseled`) | `120–160 MB` | Workers `75–105 MB` / Edge AOT `30–45 MB` |
| **L1 Query Lookup Allocation (`QueryProtoCommandClient`)** | `String` key + `INpOnDbCommandParam[]` alloc/call | **`0 B/op`** (`FrozenDictionary` + `ArrayPool`) | **`0 B/op`** (`ReadOnlyMemory<byte>` templates) |
| **GC Gen2 Across All 13 Engines Under Stress** | `12/13` engines `Gen2=0`; ClickHouse `Gen2=22–47` | **`13/13` engines `Gen2 = 0`** | **`13/13` engines `Gen2 = 0`** (`Gen1 <= 1`) |
| **Dynamic IL Emit Hydration Throughput** | `183K–523K ops/s` (`PageObjectMapper`) | `600K+ ops/s` (pooled slots) | `800K–1M+ ops/s` (unboxed fast-path) |
| **Postgres Read P99 Tail Latency (32T–64T)** | `121.6 ms` (`2,568 ops/s` @ 32T) | `<= 45 ms` (`3,500+ ops/s`) | `<= 15–25 ms` (EWMA + hedged reads, `5,000+ ops/s`) |
| **ClickHouse Write Pipeline Throughput** | `71–98 ops/s` (sync `FINAL`/mutation probe) | `2,500+ rows/s` (async batch) | `25,000–100,000+ rows/s` (RowBinary `Channel<T>` batch) |
| **Minimum 4-App K8s Cluster Memory Request** | `1.5 GiB` req (`6.5 GiB` limit) | `~896 MiB` req (`-40%`) | `~512–640 MiB` req (`-60%`, or `<384 MiB` Edge-Compact) |

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Thin Edge Gateway** | Cổng biên mỏng | Cổng vào tối giản tại rìa hệ thống (`NpOn.SSO`/YARP/Envoy) chỉ xử lý TLS, xác thực, rate-limit và định tuyến mà không chứa logic nghiệp vụ hay DB driver. |
| **GrpcWorkerHost** | Máy chủ nền gRPC tối giản | Lớp host đề xuất dùng `WebApplication.CreateSlimBuilder` dành riêng cho các microservice nội bộ (`QueryService`, `AccountService`, `TrackerService`), loại bỏ MVC/CORS/Swagger. |
| **Dynamic IL Emit** | Sinh mã trung gian IL động lúc chạy | Kỹ thuật dùng `DynamicMethod` biên dịch mã máy ánh xạ dữ liệu tốc độ native trong UDAL; bắt buộc giữ nguyên (không dùng Native AOT trên worker dữ liệu). |
| **Native AOT (Ahead-of-Time)** | Biên dịch trước thành mã máy gốc | Chế độ biên dịch `.NET 10` tạo binary tự chạy không cần JIT, phù hợp cho cổng biên (`SSO`/YARP) và CLI, nhưng không tương thích `DynamicMethod`. |
| **ReadyToRun (R2R) & Trimming** | Biên dịch sẵn kết hợp cắt tỉa mã thừa | Kỹ thuật biên dịch sẵn phần lớn IL sang mã máy để giảm thời gian khởi động nhưng vẫn giữ JIT cho `Dynamic IL Emit`, đồng thời thu gọn kích thước ảnh container. |
| **Zero-Allocation** | Không cấp phát bộ nhớ rác trên hot-path | Tái sử dụng mảng/đối tượng qua `ObjectPoolStore` và `ArrayPool` nhằm giữ `GC Gen2 = 0` trên đường thực thi nóng. |
| **FrozenDictionary** | Từ điển bất biến tối ưu đọc | Cấu trúc bảng băm bất biến không khóa của `.NET`, cho phép tra cứu L1 `(Code, EDb)` cực nhanh và hoán đổi nguyên tử qua `Interlocked.Exchange`. |
| **HTTP/2 Multiplexing** | Ghép kênh HTTP/2 đa luồng | Cho phép mở nhiều kết nối HTTP/2 song song (`EnableMultipleHttp2Connections`) khi số lượng RPC vượt trần `MAX_CONCURRENT_STREAMS` trên một socket. |
| **Adaptive Concurrency Limiter (AIMD)** | Bộ giới hạn đồng thời thích ứng | Thuật toán tự điều chỉnh ngưỡng đồng thời theo RTT thực tế (tăng tuyến tính khi ổn định, giảm theo hệ số khi nghẽn), thay thế `SemaphoreSlim` tĩnh. |
| **Hedged Requests** | Gửi yêu cầu dự phòng song song | Kỹ thuật phát thêm một truy vấn đọc tới replica thứ hai khi truy vấn đầu vượt ngưỡng P95, lấy kết quả về trước để cắt đuôi trễ P99. |
| **EWMA Circuit Breaker** | Bộ ngắt mạch theo trung bình trượt mũ | Cơ chế đánh giá sức khỏe replica theo trọng số thời gian gần nhất, tự động giảm lưu lượng vào node chậm trước khi phát sinh lỗi cứng. |
| **Priority-Based Load Shedding** | Sa thải tải theo độ ưu tiên | Chủ động từ chối sớm các yêu cầu ít quan trọng (P2 Search/Telemetry) khi hệ thống quá tải để bảo vệ luồng sống còn (P0 Auth/Login). |
| **Chiseled Container Image** | Ảnh container tối giản không shell | Ảnh gốc `noble-chiseled` không chứa shell hoặc package manager, giảm diện tích tấn công và dung lượng triển khai trên Kubernetes. |
| **Headless Service (`clusterIP: None`)** | Dịch vụ Kubernetes không IP ảo | Cho phép Envoy `STRICT_DNS` lấy danh sách IP từng Pod gRPC để cân bằng tải tầng L7 (`ROUND_ROBIN`) thay vì dính kết nối L4. |
| **Connection Pool Starvation** | Cạn kiệt hồ kết nối cơ sở dữ liệu | Tình trạng toàn bộ kết nối trong pool bị chiếm giữ hoặc chờ timeout kéo dài khiến request mới xếp hàng nghẽn dây chuyền. |
| **Cascading Failure** | Lỗi sụp đổ dây chuyền | Sự cố chậm/treo ở một dịch vụ hoặc CSDL phía sau lan ngược làm cạn luồng và sập toàn bộ các dịch vụ phía trước. |
| **Backpressure** | Điều tiết áp lực ngược | Cơ chế hãm hoặc đệm có giới hạn dung lượng (qua bounded `Channel<T>`) để tránh tràn bộ nhớ khi tốc độ sinh log vượt tốc độ ghi xuống ClickHouse. |
