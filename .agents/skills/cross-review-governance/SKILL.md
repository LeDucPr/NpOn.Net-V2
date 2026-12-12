---
name: cross-review-governance
description: "Quy trình kiểm soát chéo đa tác nhân (Multi-Agent Cross-Review), quản lý quyền sở hữu tệp tách rời, cổng bàn giao phiên song song, phương pháp kiểm toán bằng chứng file:line và bộ tiêu chí phê duyệt 10 điểm (CR-01 đến CR-10) cho NpOn.Net-V2."
---

# Kỹ Năng Kiểm Soát Chéo & Quản Trị Phê Duyệt (`Cross-Review Governance Skill`)

Kỹ năng này chuẩn hóa quy trình **Multi-Agent Cross-Review** (*Kiểm soát chéo đa tác nhân*), điều phối song song giữa nhiều orchestrator/worker, và tiêu chí phê duyệt chuẩn kỹ thuật một cách khách quan trong hệ sinh thái **NpOn.Net-V2**.

---

## 1. Quyền Sở Hữu Tệp Tách Rời & Cổng Bàn Giao Song Song (`Disjoint File Ownership`)

Khi có nhiều phiên AI hoặc nhiều subagent cùng làm việc trên `d:\LeDucPr\NpOn.Net-V2`, tuyệt đối tuân thủ **Disjoint File Ownership** (*Quyền sở hữu tệp tách rời*):

1. **Kiểm tra phạm vi trước khi chạm tệp:**
   - Trước khi chỉnh sửa bất kỳ đường dẫn nào ngoài thư mục tài liệu riêng, bắt buộc đọc `PEERS.md`, `SPEC.md` (của cả phiên mình và phiên đồng cấp nếu có), và chạy `git status` / `git diff` để xác định ranh giới sở hữu đang hoạt động.
2. **Cổng bàn giao phiên song song (**Parallel-Session Handoff Gate** — *Cổng kiểm soát bàn giao giữa các phiên song song*):**
   - **TUYỆT ĐỐI KHÔNG** sửa đổi tệp đang thuộc quyền ghi của phiên đồng cấp (`peer orchestrator`) khi phiên đó chưa hoàn tất hoặc chưa phát thông báo bàn giao (**Explicit Peer Handoff** — *Bàn giao tường minh từ tác nhân đồng cấp*) xác nhận nhường quyền sở hữu tệp.
   - Trong giai đoạn chờ bàn giao, tác nhân kiểm soát chỉ hoạt động ở chế độ **Read-Only Audit** (*Kiểm toán chỉ đọc*) trên mã nguồn repo và ghi nhận báo cáo review vào thư mục trạng thái teamwork (`messages/` hoặc `REVIEW_PEER_*.md`).
3. **Bắt buộc làm mới bộ đệm NuGet sau khi sửa `Common/`:**
   - Vì `Directory.Build.targets` chuyển tham chiếu của `Controllers/`, `MicroServices/` và `Test/` sang gói nhị phân cục bộ, bất kỳ thay đổi nào trong `Common/**` **BẮT BUỘC** phải chạy:
     ```powershell
     .\build-common.ps1 -Force
     ```
     trước khi biên dịch solution hoặc chạy test/harness, tránh hiện tượng đọc nhầm DLL/NuGet cũ trong `artifacts/packages` hoặc `artifacts/libs`.

---

## 2. Phương Pháp Kiểm Toán Dựa Trên Bằng Chứng (`Evidence-First Audit Method`)

Mọi kết luận **PASS** hoặc **FAIL** trong báo cáo review **KHÔNG ĐƯỢC PHÉP SUY ĐOÁN**; mọi nhận định phải đi kèm bằng chứng kiểm chứng trực tiếp:

1. **Trích dẫn chính xác `file:line`:** Mọi vi phạm hoặc xác nhận đạt chuẩn phải dẫn đường dẫn tuyệt đối/tương đối kèm số dòng thực tế vừa đọc từ mã nguồn hiện hành (ví dụ: `Controllers/NpOn.SSO/Program.cs:104-106`).
2. **Xác minh thực thi bắt buộc trên cây mã nguồn cuối:**
   - **Biên dịch sạch:** `.\build-common.ps1 -Force` và `dotnet build NpOnV2.sln -c Release --nologo` (0 lỗi, 0 vi phạm **Central Package Management (CPM)** *Quản lý gói tập trung*).
   - **Kiểm định kiến trúc & Unit Test:**
     ```powershell
     dotnet test Test/NpOn.Core.Tests/NpOn.Core.Tests.csproj -c Release --no-build --filter "Category!=Integration&Category!=IntegrationLive&Category!=IntegrationChaos" -- xUnit.ParallelizeTestCollections=false
     ```
   - **5 Giai đoạn Agent Harness (`AGENTS.md` §2):**
     ```powershell
     .\run-harness.ps1 -DetailedDebug
     ```
     Kiểm tra `OpsPerSec > 10,000` và `GC Gen2 == 0` ở Giai đoạn 3 và báo cáo `.agents/reports/harness_latest.md`.
   - **Kiểm định DI lúc khởi động Host:** Xác minh `ValidateScopes = true` và `ValidateOnBuild = true` trên cả 4 host (`SSO`, `AccountService`, `QueryService`, `TrackerService`) dưới môi trường `Development`.
   - **Kiểm định 13 Engine CSDL & Benchmark (`NpOn.OmsDapper`):** Chạy ma trận parity 13 `EDb` engines (embedded + live `k3s` tuần tự) và các driver ngoài Account (`NatsJetStreamDriverTests`, `MqttDriverTests`, `MinIoDriverTests`, `ScyllaClusterDriverTests`). Nếu hạ tầng/fixture bên ngoài không khả dụng, **BẮT BUỘC** ghi nhận rõ log probe chẩn đoán (`kubectl`/`port-forward`/broker status) — tuyệt đối không bỏ qua âm thầm hoặc giả lập kết quả.

---

## 3. Bộ Tiêu Chí Kiểm Soát Chéo & Phê Duyệt Chuẩn 10 Điểm (`CR-01`–`CR-10`)

Mỗi tiêu chí được phân loại thành **Blocker** (*Lỗi chặn phê duyệt* — mức độ `Critical` hoặc `High`) hoặc **Advisory** (*Khuyến nghị cải thiện* — mức độ `Low`).

| Mã | Tiêu chí kiểm soát | Ngưỡng Đạt (Pass Threshold) & Phương pháp xác minh | Phân loại khi rớt |
| :--- | :--- | :--- | :--- |
| **CR-01** | **Zero Reverse DI (`Common` $\not\rightarrow$ `MicroServices`/`Controllers`)** | Kiểm tra `.csproj` & `using` trong `Common/**`: **0** tham chiếu tới `MicroServices.*`, `Controllers.*`, hoặc `NpOn.Account.*` domain/proto trong `NpOn.TokenValidatorExtUse`; `build-common.ps1` chạy DAG một chiều sạch không cần workaround vòng lặp. | **Blocker (`Critical`)** |
| **CR-02** | **Gateway DB Isolation & CPM Compliance** | `ArchitectureComplianceTests` (`Controllers_NpOnSso_MustContainZeroDirectDatabaseDriverReferences`, `AllCsprojFiles_MustObeyCentralPackageManagement_ZeroVersionAttributes`) và Harness Stage 1 báo **0** vi phạm. | **Blocker (`Critical`)** |
| **CR-03** | **Minimal Host & No `Sdk.Web` Bloat in Libraries** | Toàn bộ class library dưới `Common/**` dùng `Microsoft.NET.Sdk` (không dùng `Sdk.Web`); các microservice chỉ chạy gRPC (`AccountService`, `QueryService`, `TrackerService`) không kéo `tusdotnet`, `AddControllers()`, hay middleware HTTP thừa, nhưng vẫn giữ nguyên `UseGrpcServerAuth`, route `/` root probe và 2 cổng HTTP/2 + HTTP/1. | **Blocker (`High`)** |
| **CR-04** | **DI Lifetime & Container Hygiene** | **0** `BuildServiceProvider()`, **0** `IServiceProvider` Service Locator trong logic nghiệp vụ/middleware, **0** **Captive Dependency** (`ValidateScopes = true` & `ValidateOnBuild = true` pass trên cả 4 host), **0** đăng ký singleton trùng lặp (`IObjectPoolStore`, `ILogAction`). | **Blocker (`High`)** |
| **CR-05** | **No Global Mutable Static Side-Effects** | Không phát sinh callback static hoặc trạng thái tĩnh thay đổi toàn cục gây nhiễu test song song; cấu hình mới đi qua `IConfiguration` (`appsettings.yaml` + EnvVars) / `IOptions<T>` + `ValidateOnStart()`. | **Blocker (`High`)** |
| **CR-06** | **Fluent `.Method()` Ergonomics** | Extension theo chuẩn `AddNpOn*(...).With*(...)` / `UseNpOn*()` / `MapNpOn*()` trả về builder/container sạch; **0** tham số `out` và **0** tên `Use*` trên `IServiceCollection` (trừ `[Obsolete]` compat forwarder nếu cần giữ test seam). | **Blocker (`High`)** (hoặc **Advisory (`Low`)** nếu chỉ là alias phụ không ảnh hưởng API chính) |
| **CR-07** | **Async/Await & Resource Safety** | **0** `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` trên luồng request hoặc trong hàm DI `Add*()`; truyền đầy đủ `CancellationToken`; giải phóng chuẩn `IDisposable` / `IAsyncDisposable` và pooled buffers. | **Blocker (`Critical`)** |
| **CR-08** | **Junior Readability & Error Hygiene** | Độ sâu lồng ghép $\le 3$, có **Guard Clauses** & **Early Return**, dùng `throw;` (tuyệt đối không `throw e;`), **0** `Console.WriteLine`, **0** chuỗi/comment thiếu chuyên nghiệp, có XML `<summary>` trên public API, **Strongly-Typed Enums** (0 **Magic Numbers**). | **Blocker (`High`)** cho `throw e;` / `&` sai logic / chuỗi phản cảm; **Advisory (`Low`)** cho XML docs thiếu ở helper phụ |
| **CR-09** | **DTO Immutability Safety, Test Seams & Dual gRPC Parity** | Options/Result DTO mới dùng `record`; các `*RModel` / `NpOnBaseGrpcObject` / Entity ánh xạ bằng IL Emit KHÔNG bị phá vỡ (`DynamicObjectMapper`, `FieldMap`, `ProtobufRoundTrip` pass 100%); toàn bộ dual gRPC endpoints (`ArchitectureComplianceTests.DualGrpcEndpoints_*`) và test seams (`SecurityHardeningTests`, `GrpcProtoExportAndResilienceTests`, `PermissionSelfHealingTests`) còn nguyên vẹn. | **Blocker (`Critical`)** |
| **CR-10** | **IL Emit, Zero-Allocation & Full 13-Engine DB Parity** | `.\run-harness.ps1 -DetailedDebug` pass cả 5 giai đoạn (`OpsPerSec > 10,000`, `Gen2 == 0`); `>= 519` offline tests pass (`0` skipped, `0` failed); ma trận `13/13` `EDb` + driver ngoài Account + `NpOn.OmsDapper` pass không suy giảm độ trễ/GC (mọi fixture ngoài không sẵn sàng phải có log probe chẩn đoán rõ ràng). | **Blocker (`Critical`)** |

### Điều kiện Tự Động Phê Duyệt (`Auto-Approval Conditions`)
Một tiêu chuẩn đề xuất hoặc đợt tái cấu trúc **CHỈ ĐƯỢC TỰ ĐỘNG PHÊ DUYỆT** khi thỏa mãn đồng thời cả 3 điều kiện:
1. Đạt **10/10 PASS** từ `CR-01` đến `CR-10` (**0 Blocker** `Critical`/`High`).
2. Có bằng chứng thực thi mới nhất trên đúng cây mã nguồn cuối (sau lần chỉnh sửa cuối cùng và sau `.\build-common.ps1 -Force`).
3. Mọi điểm `Advisory (Low)` còn lại (nếu có) đã được ghi nhận rõ ràng kèm phạm vi không ảnh hưởng an toàn hay kiến trúc.

---

## 4. Vòng Lặp Leo Thang & Khắc Phục (`Escalation & Remediation Loop`)

Khi phát hiện bất kỳ tiêu chí `CR-01`–`CR-10` nào **FAIL**:
1. **Phản hồi có cấu trúc về đúng chủ sở hữu tệp:** Gửi báo cáo gồm mã `CR-XX`, mức độ (`Blocker`/`Advisory`), vị trí `file:line`, mô tả lỗi, và giải pháp chuẩn tới tác nhân sở hữu tệp (hoặc `peer orchestrator`). Không tự ý sửa chồng lên tệp của peer khi chưa nhận bàn giao.
2. **Tái kiểm chứng trên trạng thái cuối:** Sau khi tác nhân sở hữu sửa xong, bắt buộc chạy lại `.\build-common.ps1 -Force` (nếu sửa `Common/`), build Release và chạy lại các kiểm chứng liên quan trước khi đóng lỗi.
3. **Cổng Độc Lập Hai Tầng (`Gate 1 Reviewer` + `Gate 2 Challenger`):**
   - **Gate 1 (`teamwork_reviewer`)**: Tác nhân review độc lập (không viết code trong milestone đang kiểm) chấm điểm toàn bộ `CR-01`–`CR-10` dựa trên bằng chứng đọc code + output test/harness.
   - **Gate 2 (`teamwork_challenger`)**: Tác nhân phản biện độc lập chủ động tìm ca biên (**Edge Cases** — *Trường hợp biên*), lỗi đồng thời, rủi ro phá IL Emit / DTO `record` mapping, hoặc lỗ hổng fixture bị bỏ sót trước khi ký chấp thuận cuối cùng.

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Advisory** | Khuyến nghị cải thiện | Phát hiện mức thấp (`Low`) không chặn phê duyệt nếu đã kiểm chứng an toàn chức năng và kiến trúc. |
| **Auto-Approval Conditions** | Điều kiện tự động phê duyệt | Tập hợp điều kiện cứng (`10/10 PASS`, `0 Blocker`, bằng chứng mới nhất) cho phép hệ thống chốt duyệt tự động hợp lý. |
| **Blocker** | Lỗi chặn phê duyệt | Vi phạm mức `Critical` hoặc `High` bắt buộc phải sửa và kiểm chứng lại trước khi chấp thuận milestone. |
| **Captive Dependency** | Phụ thuộc bị giam cầm vòng đời | Lỗi DI khi `Singleton` giữ `Scoped` hoặc `IDisposable` `Transient`, bị `ValidateScopes` phát hiện lúc khởi động. |
| **Central Package Management (CPM)** | Quản lý gói tập trung | Quy chuẩn đặt toàn bộ phiên bản NuGet tại `Directory.Packages.props`, cấm ghi `Version` trong `.csproj`. |
| **Disjoint File Ownership** | Quyền sở hữu tệp tách rời | Nguyên tắc chia vùng tệp ghi độc lập giữa các tác nhân/phiên song song để tránh xung đột ghi đè. |
| **Edge Cases** | Trường hợp biên | Các tình huống đầu vào rỗng, timeout, lỗi mạng hoặc cấu hình thiếu mà `Gate 2 Challenger` phải chủ động thử thách. |
| **Evidence-First Audit Method** | Phương pháp kiểm toán dựa trên bằng chứng | Quy trình review bắt buộc trích dẫn `file:line` thực tế và output lệnh build/test/harness vừa chạy. |
| **Explicit Peer Handoff** | Bàn giao tường minh từ tác nhân đồng cấp | Thông điệp xác nhận chuyển quyền sở hữu tệp từ phiên/tác nhân khác trước khi tác nhân nhận bàn giao được phép chỉnh sửa. |
| **Guard Clauses** | Mệnh đề kiểm tra biên đầu hàm | Kiểm tra điều kiện bất hợp lệ ngay đầu hàm (`ThrowIfNull`) giúp giảm lồng ghép sâu. |
| **Magic Numbers** | Con số ma thuật vô nghĩa | Số nguyên trần thay cho trạng thái/phân loại, bị cấm để dùng Strongly-Typed Enum. |
| **Multi-Agent Cross-Review** | Kiểm soát chéo đa tác nhân | Cơ chế dùng các tác nhân độc lập (Review & Challenger) thẩm định chéo thay đổi của tác nhân thực thi. |
| **Parallel-Session Handoff Gate** | Cổng kiểm soát bàn giao phiên song song | Rào chắn ngăn tác nhân sửa tệp của phiên song song đang chạy khi chưa có xác nhận bàn giao hoàn tất. |
| **Read-Only Audit** | Kiểm toán chỉ đọc | Trạng thái đánh giá mã nguồn và xuất báo cáo review mà không chỉnh sửa trực tiếp tệp trong repository. |
| **Strongly-Typed Enum** | Kiểu liệt kê định kiểu mạnh | Enum chuẩn hóa có `[Display(Name = "...")]` bằng tiếng Anh thay thế số nguyên trần. |
