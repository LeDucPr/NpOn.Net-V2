# NpOn.Net-V2 Agent Harness Report
- **Thoi gian chay**: 2026-12-12 08:27:58
- **Ket qua tong the**: **SUCCESS**
- **Che do chay**: LiveIntegration=False | IncludeChaos=False | RunBenchmarks=False
- **Tong thoi gian**: 93.47 giay
- **Moi truong**: .NET 10.0.200-preview.0.26103.119 | Microsoft Windows NT 10.0.22621.0 | 32 CPU Cores

---

## Bang Tong Hop 5 Giai Doan

| Giai doan | Trang thai | Thoi gian | Chi tiet |
|---|---|---|---|
| **1. Kien truc, CPM & Compilation** | PASS | 26926.71 ms | Errors: 0, Warnings: 1028, Violations: 0 |
| **2. Test & Verification** | PASS | 61121.01 ms | Passed: 543/543, Skipped: 0 (Filter: Category!=Integration&Category!=IntegrationLive&Category!=IntegrationChaos) |
| **3. Hieu nang & Zero-Allocation** | PASS | 4854.45 ms | Suites: 4, MinOps: 156003 ops/s, MaxOps: 15057973 ops/s, Max GC Gen2: 0 |
| **4. De doc cho nguoi** | PASS | - | CLI Dashboard formatted & Markdown exported |
| **5. Debug & Chuan doan** | PASS | - | IL OpCode stacks balanced, Protocol probes & CPM verified |

---

## Chi Tiet Cac Giai Doan

### 1. Kien truc, CPM & Ranh gioi Layer
- Quet 20 DB driver/factory tokens trong `Controllers/` (`.cs` & `.csproj`: `0` vi pham).
- Quet `Version="..."` trong `<PackageReference>` tren 59 `.csproj` (`0` vi pham CPM).
- Giao tiep noi bo S2S su dung dual gRPC (`*ProtoGrpcService` va `*Service`).

### 2. Test & Dynamic IL Emit
- Kiem thu `DynamicObjectMapper` voi `OpCodes.Callvirt`, `OpCodes.Castclass`, `OpCodes.Unbox_Any`.
- Kiem thu `CompiledSagaMetadata` voi `OpCodes.Ldfld`, `Enum.GetUnderlyingType`, `ArrayPool<object?>.Shared`.
- Kiem thu `JsonModeWithCache` va `ObjectPoolStore`.

### 3. Chi so Hieu nang & Allocation (Child-Process `[BENCH]` Telemetry)

| Suite | Iterations | Ops/sec | GC Gen0 / Gen1 / Gen2 | ExactAllocBytes |
|---|---:|---:|---:|---:|
| CompiledSagaMetadata_PooledRow | 10000 | 278070 | 0 / 0 / 0 | 1360192 B |
| CompiledSagaMetadata_UnboxedZeroAlloc | 10000 | 15057973 | 0 / 0 / 0 | 0 B |
| PageObjectMapper_ToList_AccountRModel | 10000 | 335967 | 0 / 0 / 0 | 2560040 B |
| DynamicObjectMapper_ToList_AccountRModel | 10000 | 156003 | 0 / 0 / 0 | 8640472 B |

- **3-Way NpOn.OmsDapper**: Ran=False, Ok=True
