# NpOn.Net-V2 Agent Harness Report
- **Thoi gian chay**: 2026-12-13 17:53:06
- **Ket qua tong the**: **SUCCESS**
- **Che do chay**: LiveIntegration=False | IncludeChaos=False | RunBenchmarks=False
- **Tong thoi gian**: 82.51 giay
- **Moi truong**: .NET 10.0.200-preview.0.26103.119 | Microsoft Windows NT 10.0.22621.0 | 32 CPU Cores

---

## Bang Tong Hop 5 Giai Doan

| Giai doan | Trang thai | Thoi gian | Chi tiet |
|---|---|---|---|
| **1. Kien truc, CPM & Compilation** | PASS | 17666.84 ms | Errors: 0, Warnings: 0, Violations: 0 |
| **2. Test & Verification** | PASS | 59502.95 ms | Passed: 586/586, Skipped: 0 (Filter: Category!=Integration&Category!=IntegrationLive&Category!=IntegrationChaos) |
| **3. Hieu nang & Zero-Allocation** | PASS | 4731.53 ms | Suites: 4, MinOps: 174001 ops/s, MaxOps: 35448423 ops/s, Max GC Gen2: 0 |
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
| CompiledSagaMetadata_PooledRow | 10000 | 415792 | 0 / 0 / 0 | 1360040 B |
| CompiledSagaMetadata_UnboxedZeroAlloc | 10000 | 35448423 | 0 / 0 / 0 | 0 B |
| PageObjectMapper_ToList_AccountRModel | 10000 | 448664 | 0 / 0 / 0 | 2560040 B |
| DynamicObjectMapper_ToList_AccountRModel | 10000 | 174001 | 0 / 0 / 0 | 8640472 B |

- **3-Way NpOn.OmsDapper**: Ran=False, Ok=True
