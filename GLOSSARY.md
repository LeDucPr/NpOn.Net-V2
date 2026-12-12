# NpOn.Net-V2: Từ Điển Thuật Ngữ Kiến Trúc, Bảo Mật & Hạ Tầng (GLOSSARY)

> **Tài liệu tra cứu song hành cùng [README.md](README.md) và [AGENTS.md](AGENTS.md)**  
> Tổng hợp toàn bộ các thuật ngữ kỹ thuật, quy ước đặt tên nội bộ, giao thức mạng, bảo mật Zero-Trust, tối ưu hiệu năng **.NET 10**, giao dịch phân tán và vận hành DevOps đang được sử dụng (hoặc định hướng mở rộng) trong hệ sinh thái **NpOn.Net-V2** — kèm bản dịch **Tiếng Anh → Tiếng Việt → Mô tả Tiếng Việt** ở cuối tài liệu.

---

## 📑 Mục Lục Nhanh

1. [Bản Đồ Kiến Trúc Mở Rộng Tham Chiếu](#-bản-đồ-kiến-trúc-mở-rộng-tham-chiếu)
2. [Nhóm 1: Quy Ước Đặt Tên & Kiến Trúc Lõi `NpOn.Net-V2`](#-nhóm-1-quy-ước-đặt-tên--kiến-trúc-lõi-nponnet-v2)
3. [Nhóm 2: Giao Tiếp Liên Dịch Vụ, Mạng & Chịu Lỗi (Networking, RPC & Resilience)](#-nhóm-2-giao-tiếp-liên-dịch-vụ-mạng--chịu-lỗi-networking-rpc--resilience)
4. [Nhóm 3: Bảo Mật, Zero-Trust & Service Mesh](#-nhóm-3-bảo-mật-zero-trust--service-mesh)
5. [Nhóm 4: Truy Cập Dữ Liệu Hợp Nhất & Hiệu Năng (Unified UDAL & Zero-Allocation)](#-nhóm-4-truy-cập-dữ-liệu-hợp-nhất--hiệu-năng-unified-udal--zero-allocation)
6. [Nhóm 5: Giao Dịch Phân Tán (`NpOn.Saga`), Messaging & Hệ Sinh Thái Database](#-nhóm-5-giao-dịch-phân-tán-nponsaga-messaging--hệ-sinh-thái-database)
7. [Nhóm 6: Định Danh, Quy Chuẩn Code, Build & DevOps / Observability](#-nhóm-6-định-danh-quy-chuẩn-code-build--devops--observability)
8. [Bảng Tra Cứu Nhanh Chữ Viết Tắt (A–Z)](#-bảng-tra-cứu-nhanh-chữ-viết-tắt-az)
9. [Phụ Lục Cuối File: Bảng Đối Chiếu Thuật Ngữ Song Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)](#-phụ-lục-cuối-file-bảng-đối-chiếu-thuật-ngữ-song-ngữ-tiếng-anh--tiếng-việt--mô-tả-tiếng-việt)

---

## 🗺️ Bản Đồ Kiến Trúc Mở Rộng Tham Chiếu

Sơ đồ dưới đây thể hiện luồng **North-South** (*Lưu lượng Bắc–Nam / từ Client vào hệ thống*) và **East-West** (*Lưu lượng Đông–Tây / giao tiếp nội bộ giữa các Microservices*) qua Envoy Service Mesh và Event Bus:

```text
                       [ Web / Mobile / IoT Clients ]
                                     │
                                     ▼  (North-South: HTTPS / Public gRPC)
   ┌──────────────────────────────────────────────────────────────────────┐
   │            Thin Edge Gateway (YARP / Envoy Ingress / APISIX)         │
   │          Chỉ xử lý: TLS Termination, Rate Limit, WAF, Routing        │
   └───────────┬─────────────────────┬──────────────────────┬─────────────┘
               │ /api/auth/*         │ /api/medical/*       │ /api/iot/*
               ▼                     ▼                      ▼
        ┌─────────────┐       ┌──────────────┐       ┌──────────────┐
        │  NpOn.SSO   │       │ NpOn.Medical │       │   NpOn.IoT   │  ◄── Domain BFFs độc lập
        │ (Auth/RBAC) │       │     Bff      │       │     Bff      │      (HttpEdgeProgram)
        └──────┬──────┘       └──────┬───────┘       └──────┬───────┘
               │                     │                      │
               │ (East-West: gRPC HTTP/2 qua Envoy mTLS)    │ (Async: Kafka / RabbitMQ)
               ▼                     ▼                      ▼
   ┌──────────────────────────────────────────────────────────────────────┐
   │    Microservices Layer (Strict Mode - Bind 127.0.0.1 + Envoy :15443) │
   │  NpOn.AccountService | NpOn.QueryService (General) | TrackerService  │
   └─────────────────────────────────┬────────────────────────────────────┘
                                     │
                                     ▼
   ┌──────────────────────────────────────────────────────────────────────┐
   │             Unified UDAL + SemaphoreSlim + Dynamic IL Emit           │
   └─────────────────────────────────┬────────────────────────────────────┘
                                     │
        ┌────────────────────────────┼────────────────────────────┐
        ▼                            ▼                            ▼
 [ PostgreSQL / Yugabyte ]  [ ScyllaDB / ClickHouse ]  [ Dragonfly / Redis ]
```

---

## 🧩 Nhóm 1: Quy Ước Đặt Tên & Kiến Trúc Lõi `NpOn.Net-V2`

### 1.1 Quy ước tổ chức 6 nhóm Module trong `Common/` (và hậu tố lịch sử)
| Nhóm / Pattern | Dịch sang Tiếng Việt & Ý nghĩa | Vị trí điển hình |
| :--- | :--- | :--- |
| **`NpOn.Core`** | **Core Utilities & IL Emit** (*Nhóm lõi tiện ích & ánh xạ hiệu năng*): Chứa `ObjectPoolStore`, `WrapperCacheStore`, `NpOnTypeConverter`, `DynamicObjectMapper` và `CommonEnums` (`EInterServiceIdentity`). | `Common/Core/NpOn.Core` |
| **`NpOn.Data` / `NpOn.Data.*`** *(trước đây là `*ExtCm` & `*Factory`)* | **Unified Data & Providers** (*Tầng dữ liệu hợp nhất & nhà máy kết nối*): Định nghĩa `INpOnDbFactoryRegistry`, điều tiết kết nối bằng `SemaphoreSlim` và các provider DB (Postgres, Cassandra, ClickHouse, DuckDB, ElasticSearch, MinIO, MongoDB, MSSQL, MySQL, Neo4j, Redis, SQLite, YugaByte). | `Common/Data/NpOn.Data*`, `Common/DataProviders/NpOn.Data.*` |
| **`NpOn.Messaging.*`** *(trước đây là `*ExtCm` cho broker)* | **Messaging & Event Bus Adapters** (*Bộ chuyển đổi hàng đợi & truyền thông*): Đóng gói driver Kafka, MQTT, NATS, RabbitMQ, ZeroMQ qua abstractions thống nhất. | `Common/Messaging/NpOn.Messaging.*` |
| **`Common/Platform/*`** *(hợp nhất từ `*AppExtUse` & `CommonApplication`)* | **Platform Hosting, Security & Observability** (*Gói nền tảng Host, Bảo mật & Quan sát*): `NpOn.Hosting.AspNetCore` (`CommonProgram`, `HttpEdgeProgram`, `GrpcWorkerProgram`), `NpOn.Security.Jwt` (trước là `NpOn.TokenValidatorExtUse`), `NpOn.Observability.Tracker` (trước là `NpOn.TrackerLogAppExtUse`), `NpOn.Grpc`. | `Common/Platform/*` |
| **`NpOn.Saga` / `NpOn.Saga.*`** | **Distributed Saga & Audit** (*Giao dịch phân tán & kiểm toán*): Core Saga OCC/Outbox/Inbox và các plugin provider (`Postgres`, `ClickHouse`, `RabbitMq`). | `Common/Saga/NpOn.Saga*` |
| **`NpOn.*.Proto`** | **Schema-First gRPC NuGet** (*Gói hợp đồng gRPC chuẩn hóa*): Gói hợp đồng `.proto` đã sinh sẵn Client Stub và Server Base, không kéo theo DB Driver. | [Protos/ARCHITECTURE.md](Protos/ARCHITECTURE.md) |

### 1.2 Thuật ngữ Kiến trúc Dịch vụ
*   **Thin Edge Gateway** (*Cổng biên mỏng* — `YARP` / `Envoy Ingress` / `APISIX`): Lớp cổng vào mỏng nhất ở rìa ngoài hệ thống. Không chứa logic nghiệp vụ hay DB; chỉ đảm nhiệm TLS termination (*chấm dứt mã hóa TLS*), WAF, Rate Limiting và định tuyến đường dẫn (`/api/auth/*`, `/api/medical/*`) xuống các BFF tương ứng.
    *   *YARP (Yet Another Reverse Proxy)* (*Proxy ngược hiệu năng cao của Microsoft*): Thư viện reverse proxy viết bằng .NET.
    *   *APISIX / Envoy Ingress* (*Cổng biên nền tảng C++/Nginx/Lua*): Gateway chuyên dụng làm cửa ngõ Kubernetes.
*   **API Gateway** (*Cổng giao tiếp API tập trung*): Điểm vào duy nhất cho Client bên ngoài gọi vào hệ thống microservices; chịu trách nhiệm xác thực, định tuyến và tổng hợp dữ liệu.
*   **Monolithic Gateway** (*Cổng vào nguyên khối bị phình to*): Tình trạng chống mẫu (anti-pattern) khi toàn bộ Controller của mọi nghiệp vụ (Y tế, IoT, Thanh toán, SSO...) bị dồn vào chung một project Gateway duy nhất (như `NpOn.SSO`), khiến sửa một API nhỏ cũng phải build/deploy lại toàn bộ cửa ngõ.
*   **BFF (Backend for Frontend)** (*Lớp backend trung gian theo miền/giao diện*): Tầng API được tách riêng theo từng miền nghiệp vụ hoặc nhóm client (ví dụ `NpOn.MedicalBff`, `NpOn.IoTBff`). Mỗi BFF kế thừa `HttpEdgeProgram` (trước đây là `HttpCommonProgram`), dùng chung `NpOn.Security.Jwt` (trước đây là `NpOn.TokenValidatorExtUse`) và gọi xuống Microservices qua gRPC mà vẫn deploy độc lập.
*   **SSO (Single Sign-On)** (*Hệ thống đăng nhập một lần*): Dịch vụ định danh tập trung (`Controllers/NpOn.SSO`), giữ vai trò cấp phát/xác thực token định danh, phân quyền và là cửa ngõ hiện tại của hệ thống.
*   **DDD (Domain-Driven Design)** (*Thiết kế hướng miền nghiệp vụ*): Chia hệ thống theo các ngữ cảnh nghiệp vụ độc lập (`Account`, `Query` — trước đây là `General`, `Tracker`) với ranh giới tách biệt giữa `Contract`, `Definitions`, `StorageAdapter` và `Service`.
*   **Modular Monolith** (*Đơn khối mô-đun hóa*): Kiến trúc đơn khối được chia thành các module tách biệt rõ ràng bên trong cùng một tiến trình; độ trễ mạng bằng 0 nhưng chỉ scale được toàn khối thay vì scale từng dịch vụ riêng lẻ.
*   **Hybrid Architecture** (*Kiến trúc lai đồng bộ & hướng sự kiện*): Kết hợp **đồng bộ** (gRPC cho luồng đọc/truy vấn nhanh) và **bất đồng bộ** (Kafka, RabbitMQ + Saga cho luồng ghi nặng, dữ liệu cảm biến AIoT).
*   **`CommonProgram` / `HttpEdgeProgram` / `GrpcWorkerProgram`** (*Lớp nền khởi chạy ứng dụng chuẩn hóa*): Khung khởi tạo ứng dụng ASP.NET Core trong `NpOn.Hosting.AspNetCore` (trước đây là `NpOn.CommonApplication` / `HttpCommonProgram`; nạp `appsettings.yaml`, ForwardedHeaders, Auth, CORS, gRPC Server Auth, Kestrel mTLS/ServiceMesh). `HttpEdgeProgram` phục vụ Gateway/BFF, còn `GrpcWorkerProgram` tối giản dành cho các gRPC Microservices nội bộ.
*   **`HostingApp` (`IHostedService`)** (*Tiến trình nền khởi chạy cùng ứng dụng*): Background worker chạy song hành vòng đời ứng dụng để đăng ký cấu hình, nạp trước cache hoặc warmup.
*   **`StorageAdapter`** (*Bộ chuyển đổi tầng lưu trữ*): Lớp trung gian trong từng Microservice tách biệt nghiệp vụ (`Service`) khỏi chi tiết truy vấn DB hoặc gọi gRPC sang `QueryService` (trước đây là `GeneralService`, qua `IQueryService` / `GeneralProtoClient`).
*   **`Command` / `ReadModel`** (*Mô hình lệnh ghi / Mô hình dữ liệu đọc*): Tách biệt dữ liệu đầu vào thực thi (`*ServiceCommand`) và dữ liệu đầu ra chỉ đọc (`*ServiceReadModel`), theo tư duy **CQRS** (*Tách biệt trách nhiệm đọc và ghi*).
*   **`HandleFlow`** (*Bộ điều phối luồng xử lý chuẩn*): Thư viện chuẩn hóa luồng thực thi, đóng gói kết quả (`Response`) và bắt lỗi tập trung trong nội bộ `NpOn.Net-V2`.
*   **`CommonScope` / `CommonMode` / `CommonBaseDomain`** (*Gói phạm vi request / Tiện ích lõi / Thực thể nền*): Cung cấp context phạm vi request (`ContextService`), tiện ích xử lý chuỗi/kiểu/mã hóa và lớp thực thể cơ sở.
*   **`INpOnDbFactoryRegistry` (trước đây là `GenericDbFactory`)** (*Bộ đăng ký nhà máy kết nối CSDL tổng quát*): Bộ registry/factory trong `NpOn.Data` trừu tượng hóa việc khởi tạo và quản lý kết nối đa hệ CSDL (`Common/DataProviders/NpOn.Data.*`) dưới một giao diện thống nhất.

---

## 🌐 Nhóm 2: Giao Tiếp Liên Dịch Vụ, Mạng & Chịu Lỗi (Networking, RPC & Resilience)

*   **gRPC** (*Cơ chế gọi hàm từ xa hiệu năng cao của Google*): Chạy trên giao thức HTTP/2 và định dạng nhị phân Protobuf, hỗ trợ streaming và hợp đồng dữ liệu chặt chẽ.
*   **Protobuf (Protocol Buffers)** (*Định dạng tuần tự hóa nhị phân*): Chuẩn đóng gói dữ liệu nhị phân cực gọn và nhanh hơn JSON nhiều lần.
*   **Schema-First gRPC (`.proto`)** (*Thiết kế gRPC ưu tiên lược đồ `.proto`*): Viết file `.proto` làm nguồn sự thật duy nhất (Single Source of Truth), rồi dùng `Grpc.Tools` sinh mã C# Client/Server. Xem thêm tại [Protos/ARCHITECTURE.md](Protos/ARCHITECTURE.md).
*   **Code-First gRPC (`protobuf-net.Grpc`)** (*Thiết kế gRPC ưu tiên mã C#*): Định nghĩa hợp đồng gRPC trực tiếp bằng Interface và `[DataContract]` C# mà không cần viết `.proto` thủ công.
*   **HTTP/2 & `h2c` (HTTP/2 Cleartext)** (*Giao thức HTTP/2 & HTTP/2 không mã hóa TLS*):
    *   *HTTP/2:* Hỗ trợ ghép kênh (multiplexing) nhiều request đồng thời trên một kết nối TCP duy nhất và nén header HPACK.
    *   *`h2c`:* HTTP/2 chạy không mã hóa TLS. Trong chế độ `ServiceMesh`, ứng dụng .NET chỉ nghe `h2c` trên `127.0.0.1` vì TLS 1.3 đã được Envoy Sidecar gánh hoàn toàn.
*   **Dual-Pipeline gRPC** (*Đường ống gRPC kép*): Chạy song song cổng HTTP/1.1 REST JSON (cổng ngoài `14023`) và đường ống HTTP/2 Binary gRPC (nội bộ S2S & cổng public `15023`).
*   **Kestrel** (*Máy chủ web lõi của .NET*): Web server đa nền tảng hiệu năng cao mặc định của ASP.NET Core / .NET 10.
*   **ZeroMQ 2-Way RPC (`NpOn.Messaging.ZeroMq`, trước đây là `NpOn.ZeroMqExtCm`)** (*Truyền thông điệp hai chiều không qua broker*): Kênh giao tiếp độ trễ cực thấp được `TrackerService` sử dụng để đẩy log/tracking thời gian thực.
*   **Redis Broadcast (Pub/Sub)** (*Phát sóng sự kiện đồng bộ qua Redis*): Kênh thông báo nhẹ qua Redis/Dragonfly giúp đồng bộ hoặc vô hiệu hóa cache (Cache Sync Invalidation) tức thời giữa các node.
*   **North-South vs East-West Traffic** (*Lưu lượng Bắc–Nam / Ngoài vào vs Đông–Tây / Nội bộ*):
    *   *North-South:* Lưu lượng đi từ bên ngoài (Client / Internet) vào Gateway và ngược ra.
    *   *East-West:* Lưu lượng giao tiếp nội bộ giữa các Microservices với nhau trong cluster.
*   **L4 vs L7 Load Balancing** (*Cân bằng tải tầng kết nối TCP vs tầng ứng dụng*):
    *   *L4 (Transport Layer):* Chia tải theo từng kết nối TCP. Với gRPC/HTTP2 (dùng 1 kết nối TCP sống lâu), `ClusterIP` mặc định của K8s dễ làm toàn bộ request dính vào đúng 1 Pod duy nhất.
    *   *L7 (Application Layer):* Chia tải theo từng gRPC request/stream riêng lẻ (do Envoy thực hiện khi dùng Headless Service).
*   **Headless Service (`clusterIP: None`)** (*Dịch vụ Kubernetes không IP ảo trung gian*): Trả thẳng danh sách IP của toàn bộ Pod qua DNS, giúp Envoy `STRICT_DNS` + `ROUND_ROBIN` chia tải L7 gRPC đều lên tất cả Pod khi scale.
*   **`STRICT_DNS` & `ROUND_ROBIN`** (*Phân giải DNS nghiêm ngặt & Chia tải xoay vòng*): Cơ chế của Envoy định kỳ phân giải DNS lấy danh sách IP các Pod đích và luân phiên chia đều từng gRPC request.
*   **Deadline / Timeout / KeepAlive** (*Hạn chót cuộc gọi / Thời gian chờ tối đa / Tín hiệu giữ kết nối*):
    *   *Deadline / Timeout:* Thời hạn tối đa cho một cuộc gọi gRPC (`60s` trên cả client interceptor, Kestrel và Envoy), tránh treo luồng vô thời hạn.
    *   *KeepAlive:* Gói ping định kỳ giữ kết nối HTTP/2 không bị firewall/NAT ngắt âm thầm và phát hiện sớm kết nối chết.
*   **Payload Limit (`MaxReceiveMessageSize` / `MaxRequestBodySize`)** (*Giới hạn kích thước dữ liệu truyền tải*): Chốt trần kích thước tối đa mỗi thông điệp gRPC hoặc HTTP body (`30 MB` = `31,457,280` bytes) nhằm ngăn tấn công DoS làm tràn RAM (OOM).
*   **Retry Policy & Exponential Backoff** (*Chính sách thử lại & Giãn cách lũy thừa*): Tự thử lại khi gặp lỗi tạm thời (`StatusCode.Unavailable`) với thời gian chờ tăng dần theo cấp số nhân (`InitialBackoff`, `BackoffMultiplier`).
*   **Retry Storm** (*Bão thử lại*): Hiện tượng khi một dịch vụ bị chậm/quá tải, hàng loạt client đồng loạt retry liên tục khiến dịch vụ sập hoàn toàn và không thể hồi phục.
*   **Circuit Breaker** (*Bộ ngắt mạch bảo vệ*): Mẫu tự động ngắt gọi tới dịch vụ đang lỗi liên tục trong một khoảng thời gian để hệ thống có thời gian hồi phục.
*   **Cascading Failure** (*Lỗi sụp đổ dây chuyền*): Một mắt xích phía sau chậm hoặc sập kéo theo toàn bộ các dịch vụ gọi đồng bộ phía trước bị nghẽn luồng và sập theo.
*   **Backpressure** (*Áp suất ngược / Điều tiết tải đầu vào*): Cơ chế hãm tốc độ nhận yêu cầu hoặc message khi tầng xử lý phía dưới đã đầy (ví dụ qua `SemaphoreSlim` hoặc `Channel` có giới hạn dung lượng).

---

## 🛡️ Nhóm 3: Bảo Mật, Zero-Trust & Service Mesh

*   **Zero-Trust** (*Kiến trúc không mặc định tin cậy*): Triết lý *"không tin cậy bất kỳ kết nối nào kể cả trong mạng nội bộ"* — mọi kết nối đều phải xác thực danh tính, mã hóa và kiểm tra quyền hạn tối thiểu.
*   **Defense-in-Depth** (*Phòng thủ nhiều lớp*): Kết hợp nhiều hàng rào độc lập (Edge WAF → JWT/RBAC → Envoy mTLS → XFCC + Enum Whitelist → Parameterized Query / Semaphore) để khi một lớp bị xuyên thủng vẫn còn lớp sau chặn lại.
*   **Least Privilege** (*Nguyên tắc đặc quyền tối thiểu*): Mỗi service, Pod, tài khoản hoặc DB user chỉ được cấp đúng quyền và cổng tối thiểu cần thiết để hoạt động.
*   **Lateral Movement** (*Di chuyển ngang trong mạng nội bộ*): Kịch bản kẻ tấn công sau khi chiếm được một service phụ sẽ lợi dụng mạng nội bộ để tấn công tiếp sang các service lõi như `AccountService`.
*   **mTLS (Mutual TLS)** (*Bảo mật tầng truyền tải xác thực hai chiều*): Cả Server lẫn Client đều phải trình chứng chỉ số hợp lệ do CA tin cậy ký trước khi thiết lập kết nối.
*   **Option 3A (`Mtls` — App-level mTLS)** (*Xác thực mTLS trực tiếp ở tầng ứng dụng*): Ứng dụng .NET/Kestrel tự cấu hình TLS và kiểm tra Client Certificate mà không cần Envoy/Service Mesh (tiện cho debug local hoặc môi trường không cài sidecar).
*   **Option 3B (`ServiceMesh` — Envoy Sidecar)** (*Xác thực mTLS qua lưới dịch vụ Envoy*): Ủy thác toàn bộ TLS 1.3 mTLS cho Envoy Sidecar đứng cạnh ứng dụng; app chỉ nghe `h2c` trên `127.0.0.1` và kiểm tra danh tính qua header XFCC.
*   **Envoy Sidecar** (*Proxy phụ trợ đi kèm cùng Pod*): Container Envoy chạy song hành trong cùng network namespace với mỗi microservice để mã hóa, lọc và kiểm soát toàn bộ traffic ra/vào. Xem thêm tại [Docker/Envoy/README.md](Docker/Envoy/README.md).
*   **SPIFFE & SVID** (*Chuẩn định danh dịch vụ & Chứng chỉ định danh workload*):
    *   *SPIFFE (Secure Production Identity Framework for Everyone):* Chuẩn định danh dịch vụ dạng URI không phụ thuộc IP, ví dụ `spiffe://cluster.local/ns/npon-v2/sa/sso-controller`.
    *   *SVID (SPIFFE Verifiable Identity Document):* Chứng chỉ X.509 (hoặc JWT) chứa SPIFFE ID trong trường SAN dùng để chứng minh danh tính workload.
*   **XFCC (`x-forwarded-client-cert`)** (*Header chuyển tiếp thông tin chứng chỉ client*): HTTP header do Envoy tự động chèn vào khi chuyển tiếp request tới app nội bộ, mang danh tính (`URI`, `Subject`, `DNS`) của chứng chỉ đã xác thực.
*   **`SANITIZE_SET`** (*Chế độ làm sạch và ghi đè header XFCC*): Chỉ thị bảo mật trong Envoy bắt buộc **xóa sạch mọi header `x-forwarded-client-cert` giả** từ bên ngoài và chỉ gán lại giá trị từ chứng chỉ mTLS thật vừa bắt tay.
*   **SDS (Secret Discovery Service)** (*Dịch vụ cấp phát khóa/chứng chỉ động*): API gRPC của Envoy cho phép nhận chứng chỉ và private key trực tiếp vào RAM qua Unix socket mà không cần reload Envoy hay đọc file tĩnh.
*   **SPIRE** (*Hệ thống quản lý & cấp phát danh tính SPIFFE tự động*): Tự động chứng thực workload (attestation) và xoay vòng SVID qua SDS mỗi ~1 giờ.
*   **`cert-manager` & `cert-manager-csi-driver-spiffe`** (*Trình tự động cấp & gia hạn chứng chỉ trên Kubernetes*): Tự động phát hành, gắn vào Pod dưới dạng CSI volume và gia hạn chứng chỉ SPIFFE trước khi hết hạn cho các team muốn vận hành nhẹ nhàng hơn SPIRE.
*   **Linkerd** (*Lưới dịch vụ siêu nhẹ viết bằng Rust*): Tự động chèn sidecar, tự xoay vòng mTLS mỗi 24h và cân bằng tải L7 gRPC mà không cần viết cấu hình YAML Envoy thủ công.
*   **Certificate Rotation** (*Xoay vòng / gia hạn chứng chỉ tự động*): Thay mới chứng chỉ định kỳ trước khi hết hạn không gây downtime (đã có `CertificateRotationService` cho Option 3A).
*   **`EInterServiceIdentity` (Enum Whitelist)** (*Danh sách trắng định danh dịch vụ gõ mạnh*): Enum trong `NpOn.Core` (`CommonEnums`) liệt kê các dịch vụ nội bộ được phép giao tiếp (`Sso`, `AccountService`, `QueryService` — trước đây là `GeneralService`, `QueryDeployCli`, `TrackerService`) kèm alias giữa Option 3A và K8s/Docker SPIFFE để chặn lateral movement.
*   **Strict Microservice Mode vs Mixed Gateway Mode** (*Chế độ siết chặt toàn bộ endpoint vs Chế độ hỗn hợp Gateway*):
    *   *Strict Mode (`protectAllNonAnonymousEndpoints: true`):* Bật trên các microservice nội bộ; mọi endpoint không gắn `[AllowAnonymous]` (kể cả HTTP thường, `/metrics`, `/api/*`) đều bắt buộc xác thực liên dịch vụ.
    *   *Mixed Gateway Mode (`SSO`):* Cho phép REST `/api` đi qua lớp JWT/Cookie người dùng, nhưng mọi request `application/grpc` (kể cả trên `/api/*`) vẫn bắt buộc qua xác thực liên dịch vụ.
*   **`UseForwardedHeaders` / XFF Spoofing / `KnownProxies` / `RawRemoteIp`** (*Chuyển tiếp IP proxy / Giả mạo IP nguồn / Proxy tin cậy / IP socket gốc*):
    *   *XFF Spoofing:* Kỹ thuật giả mạo header `X-Forwarded-For: 127.0.0.1` để đánh lừa server tin rằng request đến từ proxy nội bộ.
    *   *Phòng thủ trong `NpOn.Net-V2`:* Envoy chặn ở rìa bằng `use_remote_address: true` + `xff_num_trusted_hops: 0`; .NET chỉ chạy `UseForwardedHeaders()` ở Gateway với `KnownProxies`/`KnownIPNetworks` tường minh và `GrpcServerAuthMiddleware` luôn kiểm tra IP TCP socket gốc (`RawRemoteIpContextItemKey`).
*   **JWT (JSON Web Token)** (*Thẻ thông hành xác thực dạng JSON có chữ ký số*): Chuẩn token chứa các claim định danh/phiên được ký điện tử (`HS256`/`RS256`) dùng cho cả xác thực người dùng cuối và fallback liên dịch vụ.
*   **RBAC (Role-Based Access Control)** (*Kiểm soát truy cập theo vai trò*): Phân quyền chi tiết tới từng `Controller/Action` (`PermissionValidationMiddleware` + bảng `acc_srv_account_permission_controller`).
*   **Token Revocation / Blacklist** (*Thu hồi token / Danh sách đen*): Vô hiệu hóa JWT ngay lập tức trước thời hạn hết hạn bằng cách lưu JTI/Session đã đăng xuất hoặc bị khóa vào Dragonfly/Redis.
*   **PBKDF2 / Argon2id / Salt** (*Thuật toán băm mật khẩu chậm kèm chuỗi muối*): Làm chậm quá trình băm để chống tấn công dò mật khẩu bằng bảng cầu vồng (rainbow table) hoặc GPU brute-force.
*   **Timing Attack & `CryptographicOperations.FixedTimeEquals`** (*Tấn công đo thời gian & So sánh thời gian hằng số*): Tấn công suy đoán chuỗi bí mật dựa vào thời gian so sánh (`==` dừng sớm khi sai ký tự đầu). `FixedTimeEquals` luôn so sánh đủ độ dài trong thời gian không đổi.
*   **WAF (Web Application Firewall)** (*Tường lửa ứng dụng Web*): Đặt ở Edge Gateway/Cloudflare để lọc SQLi, XSS, payload độc hại và bot trước khi chạm vào ứng dụng.
*   **Rate Limiting** (*Giới hạn tần suất truy cập*): Khống chế số request theo IP/Token tại Gateway nhằm chống brute-force và DDoS tầng ứng dụng.
*   **CORS (Cross-Origin Resource Sharing)** (*Chính sách chia sẻ tài nguyên khác nguồn*): Quy định của trình duyệt kiểm soát domain frontend nào được phép gọi API sang backend.
*   **DataProtection Keys** (*Khóa bảo vệ dữ liệu ASP.NET Core*): Bộ khóa mã hóa cookie và token nội bộ của ASP.NET Core, cần gắn volume riêng với quyền đọc hạn chế (`/home/app/.aspnet/DataProtection-Keys`).
*   **5 Cấp độ An toàn HTTT Việt Nam** (*Khung phân loại an toàn hệ thống thông tin theo pháp luật VN*): Phân từ Cấp độ 1 đến Cấp độ 5 theo **Nghị định 85/2016/NĐ-CP**, **Thông tư 12/2022/TT-BTTTT** và **TCVN 11930:2017** (hệ thống Y tế/dữ liệu cá nhân quy mô lớn thường yêu cầu từ Cấp độ 3 trở lên).
*   **OWASP API Security Top 10 & CWE Top 25** (*Top 10 lỗ hổng bảo mật API & Top 25 điểm yếu phần mềm nguy hiểm nhất*): Bộ chuẩn quốc tế đánh giá các rủi ro như BOLA/IDOR, Injection, Broken Auth, Resource Consumption...

---

## ⚡ Nhóm 4: Truy Cập Dữ Liệu Hợp Nhất & Hiệu Năng (Unified UDAL & Zero-Allocation)

*   **Unified UDAL (Unified Data Access Layer)** (*Tầng truy cập dữ liệu hợp nhất*): Lớp truy cập dữ liệu tự phát triển của `NpOn.Net-V2`, trừu tượng hóa nhiều hệ CSDL dưới một pipeline cực nhanh, kiểm soát kết nối chặt chẽ và không tạo rác bộ nhớ.
*   **Dynamic IL Emit (`System.Reflection.Emit` / `DynamicMethod`)** (*Sinh mã trung gian IL động lúc chạy*): Tạo trực tiếp tập lệnh IL OpCodes trong bộ nhớ để gán dữ liệu từ DataReader/Row sang Object với tốc độ tương đương code C# viết tay, loại bỏ hoàn toàn Reflection trên hot-path.
*   **IL Evaluation Stack (`OpCodes`)** (*Ngăn xếp đánh giá lệnh IL*): Ngăn xếp thực thi của CLR khi viết IL Emit (`Box`, `Castclass`, `Unbox_Any`, `Pop`). Mọi hàm IL sinh ra bắt buộc phải cân bằng stack tuyệt đối để tránh `InvalidProgramException`.
*   **Zero-Allocation** (*Lập trình không cấp phát rác bộ nhớ*): Hạn chế tối đa hoặc triệt tiêu hoàn toàn việc cấp phát đối tượng mới trên Managed Heap trong vòng lặp nóng (hot-path), giảm áp lực cho Garbage Collector.
*   **`ObjectPoolStore` (`IObjectPoolStore`)** (*Kho tái sử dụng đối tượng wrapper*): Kho lưu và cấp lại các wrapper kết quả truy vấn (`NpOnWrapperResult`, row/cell containers) dựa trên `ConcurrentBag`.
*   **`ArrayPool<T>`** (*Kho mượn/trả mảng tái sử dụng*): Dùng `ArrayPool<object?>.Shared` để lưu dữ liệu phẳng (flat data) mà không tạo mảng rác liên tục.
*   **`WrapperCacheStore`** (*Bộ đệm lưu delegate đã biên dịch*): Lưu trữ các delegate IL Emit và metadata truy vấn để chỉ biên dịch đúng 1 lần duy nhất (zero recompilation).
*   **L1 / L2 Caching** (*Bộ nhớ đệm 2 tầng: Cục bộ RAM & Phân tán*):
    *   *L1 Cache:* Lưu ngay trong RAM của từng tiến trình (`WrapperCacheStore`).
    *   *L2 Cache:* Lưu phân tán dùng chung giữa nhiều instance qua **Dragonfly / Redis**.
*   **`SemaphoreSlim` Connection Throttling** (*Điều tiết kết nối đồng thời bằng Semaphore*): Giới hạn số kết nối DB mở đồng thời tối đa trên mỗi instance, bảo vệ Postgres/Cassandra khỏi quá tải kết nối.
*   **Connection Pool Starvation** (*Cạn kiệt hồ kết nối*): Tình trạng toàn bộ kết nối trong pool bị giữ kín hoặc rò rỉ khiến các request mới phải chờ vô tận và timeout hàng loạt.
*   **PgBouncer** (*Bộ gom & tái sử dụng kết nối PostgreSQL*): Proxy quản lý connection pool siêu nhẹ đặt trước PostgreSQL (chế độ Transaction Pooling), giúp tránh vượt `max_connections` khi scale ngang nhiều Pod microservice.
*   **`NpOnTypeConverter`** (*Bộ chuyển đổi kiểu dữ liệu toàn năng*): Chuyển đổi hai chiều giữa .NET (Primitive, Guid, Enum, DateOnly/TimeOnly, Array, Object/JSONB) và các DB engine.
*   **Driver Parity (PostgreSQL vs ScyllaDB/Cassandra)** (*Tính đối xứng chuẩn mực giữa các driver CSDL*): Quy chuẩn bắt buộc đảm bảo mọi tính năng, null-safety (`row.IsNull(c)`), 22 kiểu CQL, stress test và benchmark trên Postgres đều phải đạt chuẩn tương đương trên ScyllaDB/Cassandra.
*   **Dynamic Master Query (`tblmaster`, `fld_query_master`, `generic_formula`, `mlg_srv_locale`)** (*Truy vấn, công thức & đa ngôn ngữ động từ CSDL*): Định nghĩa câu lệnh SQL/biểu thức/tài nguyên ngôn ngữ trong bảng metadata của `QueryService` (trước đây gọi là `GeneralService`) thay vì hardcode rải rác, nạp sẵn vào cache L1/L2.
*   **GC Gen0 / Gen1 / Gen2 & Zero GC Leak** (*Các thế hệ thu gom rác & Không rò rỉ GC*): Gen0/Gen1 là rác ngắn hạn; Gen2 kích hoạt thu gom toàn phần (Full GC) gây khựng ứng dụng. Hệ thống kiểm định bắt buộc **Gen2 = 0** trên bài test 10,000 iterations.
*   **Throughput / Latency P95-P99 / Jitter** (*Thông lượng / Độ trễ phân vị 95–99 / Độ rung dao động độ trễ*):
    *   *Throughput:* Số bản ghi hoặc request xử lý được mỗi giây.
    *   *Latency P95 / P99:* Độ trễ ở ngưỡng 95% / 99% (phản ánh 5% / 1% request chậm nhất).
    *   *Jitter:* Độ dao động bất ổn của độ trễ giữa các lần chạy.
*   **3-Way Benchmark & Rotated Execution (`Test/NpOn.OmsDapper`)** (*Đo chuẩn 3 chiều có xoay vòng khử định kiến cache*): So sánh trực diện `Unified UDAL` vs `Dapper` vs `EF Core (AsNoTracking)` trên 4 chỉ số (Throughput, Latency, GC, DLL Footprint).
*   **`Riok.Mapperly`** (*Trình sinh mã ánh xạ đối tượng lúc biên dịch*): Source Generator tạo code map DTO/Entity tại compile-time thay cho AutoMapper dùng Reflection lúc chạy.

---

## 🔄 Nhóm 5: Giao Dịch Phân Tán (`NpOn.Saga`), Messaging & Hệ Sinh Thái Database

Xem tài liệu chuyên sâu tại [Common/Saga/NpOn.Saga/ARCHITECTURE.md](Common/Saga/NpOn.Saga/ARCHITECTURE.md).

*   **Saga Pattern** (*Mẫu giao dịch phân tán theo chuỗi bù trừ*): Quản lý giao dịch trải dài qua nhiều microservices bằng chuỗi giao dịch cục bộ kết hợp sự kiện và hành động hoàn tác bù trừ (Compensating Transaction) khi có bước thất bại, thay thế 2PC (*Cam kết hai pha*).
*   **Eventual Consistency** (*Tính nhất quán sau cùng*): Dữ liệu giữa các microservices không cần khóa cứng để đồng bộ tức thì, nhưng đảm bảo hội tụ về trạng thái đúng sau khi xử lý xong chuỗi sự kiện.
*   **Non-blocking Local Transaction (Lock-Free)** (*Giao dịch cục bộ không khóa phân tán*): Không giữ Distributed Lock chéo nhiều service; mỗi service chỉ commit nhanh giao dịch nội bộ rồi nhả kết nối ngay.
*   **Optimistic Concurrency Control (Entity Versioning)** (*Kiểm soát xung đột lạc quan theo phiên bản thực thể*): Dùng cột `version` (`WHERE version = @expected_version`), chặn triệt để mất dữ liệu khi ghi đè đồng thời (Lost Update).
*   **Transactional Outbox** (*Hộp thư đi giao dịch*): Ghi bản ghi sự kiện vào bảng Outbox trong **cùng transaction DB** với dữ liệu nghiệp vụ để tránh lỗi Dual-Write (DB lưu xong nhưng gửi Kafka/RabbitMQ bị rớt), sau đó đẩy bất đồng bộ ra broker.
*   **Transactional Inbox (Idempotency & Causality Guard)** (*Hộp thư đến chống trùng lặp & kiểm tra nhân quả*): Lưu vết message đã xử lý để đảm bảo chạy lại nhiều lần không sai lệch dữ liệu (Idempotent Consumer) và kiểm tra thứ tự phiên bản (`event.pre_version == last_applied_version`).
*   **Native `MERGE` Auditing (`RETURNING (xmax = 0)` / `OUTPUT $action`)** (*Kiểm toán gộp bản ghi gốc của DB*): Tận dụng câu lệnh gốc (Postgres `xmax = 0`, MSSQL `OUTPUT $action`) để vừa Insert/Update vừa phân loại bản ghi phục vụ Audit trong đúng 1 vòng truy vấn.
*   **Binary Protocol `COPY` (`NpgsqlBinaryImporter` / `SqlBulkCopy` / `LOAD DATA`)** (*Nạp lô dữ liệu qua giao thức nhị phân*): Ghi lô dữ liệu Audit ở tầng nhị phân (đạt 200,000–350,000+ records/s) thay cho các lệnh `INSERT` rời rạc.
*   **`System.Threading.Channels`** (*Kênh truyền đệm bất đồng bộ tốc độ cao*): Hàng đợi bộ nhớ lock-free của .NET dùng để gom batch bản ghi Audit đẩy sang DB chuyên biệt.
*   **Dead Letter Queue (DLQ) & Poison Message** (*Hàng đợi thư chết & Tin nhắn độc*):
    *   *Poison Message:* Tin nhắn lỗi cấu trúc hoặc gây exception lặp đi lặp lại làm kẹt consumer.
    *   *DLQ:* Hàng đợi cách ly — sau tối đa 3 lần retry thất bại, message lỗi buộc phải chuyển sang DLQ kèm cảnh báo để không làm tắc luồng chính.
*   **Hệ sinh thái Data & Message Broker trong `Docker/` & `Kubernetes/`:**
    *   *PostgreSQL:* CSDL quan hệ chính (`account`, `general`), hỗ trợ mạnh kiểu **JSONB** (*JSON nhị phân đánh chỉ mục*).
    *   *Dragonfly / Redis:* In-memory cache & Pub/Sub siêu tốc (Dragonfly tương thích Redis tối ưu đa luồng).
    *   *RabbitMQ (AMQP 0-9-1):* Message broker định tuyến linh hoạt cho tác vụ nền và Saga Outbox/Inbox.
    *   *Kafka / RedPanda:* Streaming event bus thông lượng cực cao cho luồng dữ liệu AIoT thời gian thực (RedPanda tương thích API Kafka viết bằng C++, không cần JVM/ZooKeeper).
    *   *ClickHouse (OLAP):* CSDL cột chuyên phân tích, lưu log tracking và dữ liệu chuỗi thời gian tốc độ cực cao (`TrackerService`).
    *   *ScyllaDB / Cassandra (CQL):* CSDL NoSQL phân tán độ trễ thấp viết bằng C++ (ScyllaDB tương thích Cassandra).
    *   *YugabyteDB / CockroachDB:* CSDL SQL phân tán (Distributed SQL) tương thích giao thức PostgreSQL, chịu lỗi đa node.
    *   *MongoDB (BSON), MSSQL, MySQL:* Các driver phụ trợ được tích hợp sẵn trong tầng `Common/DataProviders/NpOn.Data.*` (trước đây là `Common/Infrastructures`).
    *   *Neo4j (Cypher):* CSDL đồ thị (Graph Database) truy vấn quan hệ phức tạp.
    *   *Trino:* Engine truy vấn SQL liên hợp (*Federated SQL*) chạy truy vấn chéo nhiều nguồn dữ liệu.
    *   *Elasticsearch / Kibana:* Bộ máy tìm kiếm toàn văn và lưu trữ/trực quan hóa log tập trung.

---

## 🛠️ Nhóm 6: Định Danh, Quy Chuẩn Code, Build & DevOps / Observability

*   **UUID v7 (RFC 9562) & `IndexerMode`** (*Định danh duy nhất toàn cầu sắp xếp theo thời gian*): Định danh 128-bit mặc định toàn hệ thống (`Guid.CreateVersion7()`), giúp triệt tiêu hiện tượng phân mảnh B-Tree / Page Splits trên chỉ mục Database.
*   **UUID v4 / COMB GUID / `ShortGuid`** (*Các biến thể định danh chuyên biệt*): `v4` (ngẫu nhiên hoàn toàn cho Nonce/Security token để giấu thời gian tạo), `COMB` (tối ưu thứ tự byte cho Clustered Index của MSSQL), `ShortGuid` (chuỗi 22 ký tự URL-safe Base64).
*   **Strongly-Typed Enum & No Magic Numbers** (*Enum gõ mạnh & Cấm hằng số trần*): Bắt buộc dùng Enum có `[Display(Name = "...")]` bằng tiếng Anh cho mọi trạng thái/cấu hình, cấm dùng số nguyên trần (`0`, `1`, `2`, `-1`) trong logic nghiệp vụ.
*   **CPM (Central Package Management)** (*Quản lý gói NuGet tập trung*): Quản lý toàn bộ phiên bản thư viện tại duy nhất file [Directory.Packages.props](Directory.Packages.props); các file `.csproj` con không được khai báo `Version="..."`.
*   **Local NuGet Feed (`artifacts/packages` & [build-common.ps1](build-common.ps1))** (*Kho gói NuGet cục bộ tăng tốc build*): Đóng gói thư viện `Protos/`, `Common/` và Contracts/Definitions thành `.nupkg` cục bộ theo **2 pha DAG** (Pha 1: `Protos` + `Common`; Pha 2: Contracts/Definitions/Service Interfaces; kiểm tra MD5 hash để chỉ build lại phần thay đổi), giúp build microservices chỉ mất 1–2 giây.
*   **Chiseled Container Image** (*Docker image tối giản siêu nhẹ không shell*): Image của Microsoft (`aspnet:10.0-preview-noble-chiseled`) không chứa `bash`/`sh`, không package manager, chạy user non-root (~137–210 MB), thu hẹp tối đa bề mặt tấn công.
*   **Pod & Shared Network Namespace (`network_mode: "service:..."`)** (*Cụm container dùng chung ngăn xếp mạng*): App .NET và Envoy sidecar dùng chung `localhost` (`127.0.0.1`), giúp ẩn hoàn toàn cổng nội bộ khỏi thế giới bên ngoài.
*   **Healthz Probe Listener (`:15021`)** (*Cổng kiểm tra sức khỏe riêng trên Envoy*): Cổng HTTP để Kubelet kiểm tra readiness/liveness (`/healthz/ready`, `/healthz/app`) mà không cần mở cổng app `40004`/`40000` hay trang quản trị `envoy-admin:9901` ra ClusterIP.
*   **HPA & KEDA** (*Tự động co giãn tải Kubernetes theo CPU/RAM & Sự kiện*):
    *   *HPA (Horizontal Pod Autoscaler):* Tăng/giảm số Pod dựa theo CPU/RAM.
    *   *KEDA:* Scale Pod theo sự kiện thực tế (Consumer Group Lag của Kafka hoặc số lượng message trong RabbitMQ).
*   **`NetworkPolicy` & `SecurityContext`** (*Tường lửa phân vùng mạng & Ngữ cảnh bảo mật container K8s*): Tạo luật chặn/mở kết nối giữa các Pod (`NetworkPolicy`) và khóa quyền container (`runAsNonRoot`, `readOnlyRootFilesystem`, `allowPrivilegeEscalation: false`).
*   **Kustomize / Rancher / Cloudflare WARP + Nginx Balancer** (*Bộ công cụ điều phối K8s & Hạ tầng mạng biên*): Quản lý cluster và cân bằng tải biên trong [Kubernetes/README.md](Kubernetes/README.md) và `Docker/`.
*   **GHCR & GitHub Actions CI/CD** (*Kho chứa image & Quy trình tích hợp/triển khai tự động*): Tự động kiểm thử, build chiseled container, đẩy lên GitHub Container Registry và giữ lại tối đa 2 phiên bản tại [manifests/CI_CD_WORKFLOW_FLOW.md](manifests/CI_CD_WORKFLOW_FLOW.md).
*   **Git Hook 2-Tier Shield** (*Lá chắn kiểm tra 2 tầng trước khi đẩy code*): Hook cục bộ (`.githooks/pre-push`) chặn code lỗi tại máy dev kết hợp CI gate trên đám mây.
*   **Agent Harness ([run-harness.ps1](run-harness.ps1))** (*Bộ khung kiểm định tự động 5 giai đoạn*): Chạy tuần tự Phân tích kiến trúc → Unit Test → Benchmark hiệu năng → Báo cáo Markdown → Chẩn đoán lỗi.
*   **Observability Stack (Prometheus / Grafana / Loki / ELK)** (*Hệ thống quan sát, thu thập chỉ số & nhật ký tập trung*): Nằm trong `Kubernetes/03-search-observability/`.
*   **DevSecOps (`SAST` / `SCA` / `DAST` / `SIEM`)** (*Tích hợp bảo mật tự động vào quy trình phát triển*): Quét mã nguồn tĩnh (`SAST`), quét lỗ hổng thư viện (`SCA`), quét ứng dụng đang chạy (`DAST`) và gom log cảnh báo an ninh (`SIEM`).
*   **Tus Media Upload** (*Giao thức tải tệp lớn hỗ trợ tạm dừng/tiếp tục*): Chuẩn mở cho phép upload gián đoạn không mất dữ liệu (`IsUseTusMedia`).

---

## 📖 Bảng Tra Cứu Nhanh Chữ Viết Tắt (A–Z)

| Viết tắt | Tên đầy đủ | Dịch sang Tiếng Việt & Giải thích ngắn gọn |
| :--- | :--- | :--- |
| **AIoT** | Artificial Intelligence of Things | Trí tuệ nhân tạo kết hợp Internet vạn vật (trọng tâm Y tế của `NpOn.Net-V2`). |
| **AMQP** | Advanced Message Queuing Protocol | Giao thức hàng đợi tin nhắn nâng cao dùng bởi RabbitMQ. |
| **BFF** | Backend for Frontend | Lớp backend trung gian phục vụ riêng cho từng domain hoặc loại client. |
| **BSON** | Binary JSON | Định dạng lưu trữ JSON nhị phân của MongoDB. |
| **CPM** | Central Package Management | Quản lý phiên bản gói NuGet tập trung qua `Directory.Packages.props`. |
| **CQL** | Cassandra Query Language | Ngôn ngữ truy vấn của ScyllaDB và Apache Cassandra. |
| **CQRS** | Command Query Responsibility Segregation | Tách biệt mô hình lệnh ghi (`Command`) và mô hình truy vấn đọc (`ReadModel`). |
| **CSI** | Container Storage Interface | Giao diện gắn ổ đĩa/volume động (như `csi-driver-spiffe`) trên K8s. |
| **CWE** | Common Weakness Enumeration | Danh mục chuẩn phân loại điểm yếu bảo mật phần mềm. |
| **DAST** | Dynamic Application Security Testing | Kiểm thử bảo mật động trên ứng dụng đang chạy. |
| **DDD** | Domain-Driven Design | Thiết kế phần mềm hướng miền nghiệp vụ. |
| **DLQ** | Dead Letter Queue | Hàng đợi thư chết cách ly các message lỗi sau khi hết số lần thử lại. |
| **DSL** | Domain-Specific Language | Ngôn ngữ đặc tả chuyên biệt (như công thức/query động). |
| **GC** | Garbage Collector | Bộ thu gom rác quản lý bộ nhớ tự động của .NET CLR. |
| **GHCR** | GitHub Container Registry | Kho lưu trữ Docker/OCI image trên GitHub (`ghcr.io`). |
| **gRPC** | gRPC Remote Procedure Call | Giao thức gọi hàm từ xa hiệu năng cao chạy trên HTTP/2 + Protobuf. |
| **h2c** | HTTP/2 Cleartext | HTTP/2 không mã hóa TLS (chỉ dùng nội bộ loopback sau Envoy). |
| **HPA** | Horizontal Pod Autoscaler | Bộ tự động co giãn số lượng Pod theo chiều ngang trên Kubernetes. |
| **IL** | Intermediate Language | Mã trung gian của .NET trước khi JIT biên dịch sang mã máy. |
| **JSONB** | JSON Binary | Kiểu dữ liệu JSON lưu dạng nhị phân có đánh chỉ mục của PostgreSQL. |
| **JWT** | JSON Web Token | Thẻ thông hành xác thực dạng JSON có chữ ký số. |
| **KEDA** | Kubernetes Event-driven Autoscaling | Công cụ tự động co giãn Pod theo độ dài hàng đợi/sự kiện. |
| **mTLS** | Mutual Transport Layer Security | Bảo mật TLS xác thực chứng chỉ số song phương cả hai đầu kết nối. |
| **OLAP** | Online Analytical Processing | Hệ thống xử lý phân tích dữ liệu lớn trực tuyến (ClickHouse). |
| **OWASP** | Open Worldwide Application Security Project | Tổ chức chuẩn bảo mật ứng dụng Web/API hàng đầu thế giới. |
| **PBKDF2** | Password-Based Key Derivation Function 2 | Thuật toán dẫn xuất khóa / băm mật khẩu lặp nhiều vòng. |
| **RBAC** | Role-Based Access Control | Kiểm soát truy cập dựa trên vai trò. |
| **RPC** | Remote Procedure Call | Cơ chế gọi hàm ở dịch vụ khác qua mạng như gọi hàm cục bộ. |
| **S2S** | Server-to-Server | Giao tiếp trực tiếp giữa các dịch vụ máy chủ với nhau. |
| **SAST** | Static Application Security Testing | Quét lỗ hổng bảo mật tĩnh ngay trên mã nguồn. |
| **SCA** | Software Composition Analysis | Phân tích & quét lỗ hổng từ thư viện/NuGet bên thứ ba. |
| **SDS** | Secret Discovery Service | Dịch vụ cấp và xoay vòng chứng chỉ trực tiếp vào RAM cho Envoy. |
| **SIEM** | Security Information and Event Management | Hệ thống quản lý thông tin & sự kiện an ninh tập trung. |
| **SPIFFE** | Secure Production Identity Framework for Everyone | Chuẩn khung định danh dịch vụ sản xuất dạng URI (`spiffe://...`). |
| **SPIRE** | SPIFFE Runtime Environment | Hệ thống tự động cấp phát và xoay vòng chứng chỉ chuẩn SPIFFE. |
| **SSO** | Single Sign-On | Hệ thống đăng nhập và xác thực tập trung một lần. |
| **SVID** | SPIFFE Verifiable Identity Document | Chứng chỉ số chứng minh danh tính dịch vụ theo chuẩn SPIFFE. |
| **UDAL** | Unified Data Access Layer | Tầng truy cập dữ liệu hợp nhất tối ưu của `NpOn.Net-V2`. |
| **UUID v7** | Universally Unique Identifier Version 7 | Định danh duy nhất toàn cầu phiên bản 7 tăng dần theo thời gian (RFC 9562). |
| **WAF** | Web Application Firewall | Tường lửa bảo vệ ứng dụng Web/API trước tấn công HTTP. |
| **XFCC** | X-Forwarded-Client-Cert | Header Envoy dùng truyền thông tin Client Cert đã xác thực. |
| **XFF** | X-Forwarded-For | Header truyền địa chỉ IP gốc của client qua reverse proxy. |
| **YARP** | Yet Another Reverse Proxy | Thư viện reverse proxy hiệu năng cao nền tảng .NET. |

---

## 🇻🇳 Phụ Lục Cuối File: Bảng Đối Chiếu Thuật Ngữ Song Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

> Bảng tổng hợp chuẩn hóa toàn bộ thuật ngữ dùng trong **NpOn.Net-V2** theo cấu trúc **Tiếng Anh → Dịch Tiếng Việt → Mô tả Tiếng Việt** để đồng bộ với kỹ năng [.agents/skills/bilingual-glossary-documentation/SKILL.md](.agents/skills/bilingual-glossary-documentation/SKILL.md).

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Advisory** | Khuyến nghị cải thiện | Phát hiện mức thấp (`Low`) không chặn phê duyệt nếu đã kiểm chứng an toàn chức năng và kiến trúc. |
| **Anti-Reverse-DI** | Chống đảo ngược phụ thuộc | Nguyên tắc cấm tầng lõi `Common/` tham chiếu ngược lên `MicroServices/*` hoặc `Controllers/*`. |
| **API Gateway** | Cổng giao tiếp API tập trung | Điểm vào thống nhất cho mọi client bên ngoài gọi vào hệ thống microservices. |
| **Argon2id** | Thuật toán băm mật khẩu Argon2id | Thuật toán băm mật khẩu hiện đại kháng GPU/ASIC dùng bộ nhớ và độ phức tạp tùy biến. |
| **ArrayPool** | Kho tái sử dụng mảng | Kho cấp/trả mảng dùng chung (`ArrayPool<object?>.Shared`) giúp tránh cấp phát mảng rác liên tục. |
| **Auto-Approval Conditions** | Điều kiện tự động phê duyệt | Tập hợp điều kiện cứng (`10/10 PASS`, `0 Blocker`, bằng chứng mới nhất) cho phép hệ thống chốt duyệt tự động hợp lý. |
| **Backpressure** | Áp suất ngược / Điều tiết tải | Cơ chế hãm tốc độ tiếp nhận khi tầng xử lý dưới đầy để tránh sập do quá tải. |
| **BFF (Backend for Frontend)** | Lớp backend theo miền/giao diện | Service API tách riêng theo từng miền nghiệp vụ hoặc client (`MedicalBff`, `IoTBff`) gọi xuống microservices. |
| **Binary Protocol COPY** | Nạp lô qua giao thức nhị phân | Ghi hàng loạt dữ liệu tốc độ cực cao qua luồng nhị phân (`NpgsqlBinaryImporter`, `SqlBulkCopy`). |
| **Blacklist / Token Revocation** | Danh sách đen / Thu hồi token | Cơ chế lưu vết JWT bị đăng xuất hoặc khóa vào Redis/Dragonfly để từ chối trước hạn. |
| **Blocker** | Lỗi chặn phê duyệt | Vi phạm mức `Critical` hoặc `High` bắt buộc phải sửa và kiểm chứng lại trước khi chấp thuận milestone. |
| **Captive Dependency** | Phụ thuộc bị giam cầm vòng đời | Lỗi DI khi dịch vụ `Singleton` giữ tham chiếu `Scoped` hoặc `IDisposable` `Transient`, gây rò rỉ hoặc lỗi đồng thời (`ValidateScopes` phát hiện lúc khởi động). |
| **Cascading Failure** | Lỗi sụp đổ dây chuyền | Sự cố một service chậm/chết kéo sập toàn bộ chuỗi service gọi đồng bộ phía trước. |
| **Central Package Management (CPM)** | Quản lý gói NuGet tập trung | Kiểm soát thống nhất mọi phiên bản thư viện tại `Directory.Packages.props`, cấm ghi version ở `.csproj` con. |
| **Certificate Rotation** | Xoay vòng / gia hạn chứng chỉ | Tự động thay mới chứng chỉ mTLS trước khi hết hạn mà không gây gián đoạn dịch vụ. |
| **Chiseled Container Image** | Image container tối giản không shell | Docker image siêu nhẹ của .NET chạy user non-root, không có shell/package manager để giảm bề mặt tấn công. |
| **Circuit Breaker** | Bộ ngắt mạch bảo vệ | Mẫu thiết kế tự động ngưng gọi tới dịch vụ đang lỗi liên tục để hệ thống hồi phục. |
| **Code-First gRPC** | gRPC ưu tiên mã nguồn C# | Khai báo hợp đồng gRPC trực tiếp qua Interface và `[DataContract]` C# bằng `protobuf-net.Grpc`. |
| **COMB GUID** | Định danh kết hợp thời gian cho SQL Server | Biến thể GUID tối ưu thứ tự byte cuối giúp tránh phân mảnh Clustered Index trên MSSQL. |
| **Command / ReadModel** | Mô hình lệnh ghi / Mô hình dữ liệu đọc | Tách biệt dữ liệu đầu vào ghi và dữ liệu trả về chỉ đọc theo tư duy CQRS. |
| **Configuration Precedence** | Thứ tự ưu tiên cấu hình | Quy tắc nạp `appsettings.yaml` trước rồi tới biến môi trường (EnvVars) và tham số truyền tay để đảm bảo khả năng ghi đè khi deploy. |
| **Connection Pool Starvation** | Cạn kiệt hồ kết nối | Tình trạng mọi kết nối DB bị giữ hết khiến request mới phải chờ vô tận và timeout. |
| **CORS** | Chính sách chia sẻ tài nguyên khác nguồn | Cơ chế trình duyệt kiểm soát domain frontend nào được phép gọi API sang backend. |
| **CQL** | Ngôn ngữ truy vấn Cassandra | Ngôn ngữ thao tác dữ liệu của Cassandra và ScyllaDB (gồm 22 kiểu dữ liệu chuẩn kiểm thử). |
| **DataProtection Keys** | Khóa bảo vệ dữ liệu ứng dụng | Bộ khóa mã hóa cookie và token nội bộ của ASP.NET Core, gắn volume bảo mật riêng. |
| **Dead Letter Queue (DLQ)** | Hàng đợi thư chết | Hàng đợi cách ly message lỗi sau khi vượt quá số lần thử lại tối đa (3 lần). |
| **Deadline / Timeout** | Hạn chót / Thời gian chờ tối đa | Giới hạn thời gian thực thi tối đa (`60s`) cho mỗi cuộc gọi gRPC hoặc route Envoy. |
| **Defense-in-Depth** | Phòng thủ nhiều lớp | Xếp nhiều lớp bảo vệ độc lập từ Edge WAF, JWT, mTLS, XFCC đến Parameterized Query. |
| **DevSecOps** | Tích hợp bảo mật vào vòng đời DevOps | Quy trình quét SAST, SCA, DAST và giám sát SIEM tự động trong CI/CD. |
| **Disjoint File Ownership** | Quyền sở hữu tệp tách rời | Nguyên tắc chia vùng tệp ghi độc lập giữa các tác nhân/phiên song song để tránh xung đột ghi đè. |
| **Domain-Driven Design (DDD)** | Thiết kế hướng miền nghiệp vụ | Phân chia hệ thống theo các domain độc lập với ranh giới tách bạch giữa Contract, Adapter và Service. |
| **Driver Parity** | Tính đối xứng chuẩn mực giữa driver DB | Bảo đảm ScyllaDB/Cassandra có đầy đủ test, null-safety và hiệu năng tương đương PostgreSQL. |
| **DTO Immutability** | Tính bất biến của đối tượng truyền tải | Sử dụng `record` với `init` cho Options/Result DTO mới, đồng thời bảo vệ các `*RModel` đang map bằng IL Emit. |
| **Dual-Pipeline gRPC** | Đường ống kép HTTP/1.1 + HTTP/2 | Phục vụ đồng thời REST JSON cho web/mobile và gRPC binary cho hệ thống hiệu năng cao. |
| **Dynamic IL Emit** | Sinh mã trung gian IL động lúc chạy | Dùng `DynamicMethod` sinh mã byte trực tiếp để map dữ liệu nhanh ngang code viết tay, bỏ Reflection. |
| **Dynamic Master Query** | Truy vấn động cấu hình từ CSDL | Quản lý câu SQL mẫu, công thức và đa ngôn ngữ tập trung trong bảng metadata của `QueryService` (trước đây gọi là `GeneralService`). |
| **Early Return** | Thoát hàm sớm | Kết thúc ngay phương thức khi điều kiện không thỏa hoặc tính năng bị tắt để giữ code phẳng dễ đọc. |
| **East-West Traffic** | Lưu lượng nội bộ Đông–Tây | Giao tiếp giữa các microservices với nhau bên trong mạng nội bộ / Kubernetes cluster. |
| **Edge Cases** | Trường hợp biên | Các tình huống đầu vào rỗng, timeout, lỗi mạng hoặc cấu hình thiếu mà `Gate 2 Challenger` phải chủ động thử thách. |
| **Envoy Sidecar** | Proxy phụ trợ Envoy đi kèm Pod | Container proxy đứng sát mỗi service để xử lý TLS 1.3 mTLS, SANITIZE_SET XFCC và chia tải L7. |
| **Eventual Consistency** | Tính nhất quán sau cùng | Dữ liệu đa service tự động hội tụ về trạng thái đúng qua sự kiện bất đồng bộ mà không cần lock toàn cục. |
| **Evidence-First Audit Method** | Phương pháp kiểm toán dựa trên bằng chứng | Quy trình review bắt buộc trích dẫn `file:line` thực tế và output lệnh build/test/harness vừa chạy. |
| **Explicit Peer Handoff** | Bàn giao tường minh từ tác nhân đồng cấp | Thông điệp xác nhận chuyển quyền sở hữu tệp từ phiên/tác nhân khác trước khi tác nhân nhận bàn giao được phép chỉnh sửa. |
| **Exponential Backoff** | Giãn cách thử lại theo cấp số nhân | Tăng dần thời gian nghỉ giữa các lần retry khi dịch vụ đích tạm thời không khả dụng. |
| **Federated SQL (Trino)** | Truy vấn SQL liên hợp đa nguồn | Truy vấn phân tích gộp dữ liệu từ nhiều hệ CSDL khác nhau qua một câu SQL duy nhất. |
| **Fluent Extension Methods** | Phương thức mở rộng gọi chuỗi liên tiếp | Các hàm mở rộng `AddNpOn*`/`With*`/`UseNpOn*`/`MapNpOn*` trả về chính builder hoặc container để nối chuỗi `.Method()` tự nhiên. |
| **Garbage Collector (GC Gen0/1/2)** | Bộ thu gom rác theo thế hệ | Cơ chế dọn bộ nhớ CLR; hệ thống hướng tới `Gen2 = 0` trên hot-path để tránh khựng ứng dụng. |
| **Global Mutable State** | Trạng thái tĩnh thay đổi toàn cục | Biến `static` bị ghi đè khi chạy (như cache cấu hình tĩnh hoặc logger tĩnh), phá vỡ cô lập giữa các host và bài test song song. |
| **gRPC** | Gọi hàm từ xa hiệu năng cao (HTTP/2) | Giao thức RPC nhị phân dùng Protobuf trên HTTP/2 cho liên lạc liên dịch vụ cực nhanh. |
| **Guard Clauses** | Mệnh đề kiểm tra biên đầu hàm | Các lệnh kiểm tra đầu vào ngay đầu phương thức (`ArgumentNullException.ThrowIfNull`) giúp bắt lỗi sớm và giảm lồng ghép sâu. |
| **h2c (HTTP/2 Cleartext)** | HTTP/2 nội bộ không mã hóa TLS | Kênh HTTP/2 chạy trên `127.0.0.1` giữa Envoy Sidecar và app .NET trong cùng Pod. |
| **Headless Service** | Dịch vụ Kubernetes không IP ảo | Service cấu hình `clusterIP: None` trả về IP từng Pod để Envoy cân bằng tải gRPC tầng L7. |
| **Healthz Probe Listener** | Cổng kiểm tra sức khỏe riêng trên Envoy | Listener `:15021` phục vụ Kubelet kiểm tra trạng thái mà không lộ cổng app hay admin ra ClusterIP. |
| **Horizontal Pod Autoscaler (HPA)** | Tự động co giãn Pod theo CPU/RAM | Thành phần K8s tự tăng/giảm số lượng bản sao Pod theo mức tải tài nguyên. |
| **`HttpEdgeProgram` / `GrpcWorkerProgram`** | Lớp nền Host Edge & gRPC Worker | Hai lớp nền trong `NpOn.Hosting.AspNetCore` tách biệt Gateway/BFF (MVC/CORS/JWT, thay `HttpCommonProgram`) khỏi gRPC Microservice nội bộ gọn nhẹ. |
| **Hybrid Architecture** | Kiến trúc lai đồng bộ & sự kiện | Dùng gRPC cho đọc/truy vấn nhanh và Kafka/RabbitMQ + Saga cho ghi nặng/IoT. |
| **Idempotency** | Tính bất biến khi lặp lại | Đảm bảo xử lý cùng một message nhiều lần chỉ tạo ra đúng một kết quả duy nhất (Transactional Inbox). |
| **IL Evaluation Stack** | Ngăn xếp đánh giá lệnh IL | Ngăn xếp của CLR khi phát sinh OpCodes; bắt buộc cân bằng push/pop để tránh lỗi runtime. |
| **`INpOnDbFactoryRegistry`** | Bộ đăng ký nhà máy kết nối CSDL | Registry trung tâm trong `NpOn.Data` (thay thế `GenericDbFactory`) quản lý và điều phối kết nối đa provider `NpOn.Data.*`. |
| **Jitter** | Độ dao động bất ổn của độ trễ | Sự chênh lệch thất thường giữa thời gian phản hồi nhanh nhất và chậm nhất. |
| **JSONB** | Dữ liệu JSON nhị phân | Kiểu JSON tối ưu của PostgreSQL cho phép lưu trữ và đánh chỉ mục tốc độ cao. |
| **Junior Readability** | Độ dễ đọc cho lập trình viên mới | Tiêu chuẩn cấu trúc code phẳng ($\le 3$ cấp), tên rõ nghĩa, có XML `<summary>` để lập trình viên mới đọc hiểu nhanh. |
| **JWT (JSON Web Token)** | Thẻ thông hành JSON có chữ ký số | Token chứa thông tin phiên/quyền hạn dùng xác thực stateless giữa client và service. |
| **KEDA** | Tự động co giãn Pod theo sự kiện | Công cụ scale Pod Kubernetes dựa vào lag hàng đợi Kafka hoặc RabbitMQ. |
| **KeepAlive** | Tín hiệu ping giữ kết nối | Gói tin định kỳ giữ kết nối HTTP/2 sống lâu và phát hiện sớm kết nối bị ngắt. |
| **Kestrel** | Máy chủ web lõi của .NET | Web server hiệu năng cao chạy HTTP/1.1, HTTP/2 và mTLS cho mọi dịch vụ `NpOn.Net-V2`. |
| **L1 / L2 Caching** | Bộ nhớ đệm 2 tầng RAM & Phân tán | Kết hợp cache cục bộ siêu tốc trong tiến trình (`WrapperCacheStore`) và cache chia sẻ Redis/Dragonfly. |
| **L4 vs L7 Load Balancing** | Cân bằng tải tầng TCP vs tầng Request | L4 chia theo kết nối TCP (dễ dính 1 Pod với HTTP/2); L7 chia đều từng request gRPC. |
| **Lateral Movement** | Di chuyển ngang tấn công nội bộ | Kẻ tấn công chiếm 1 service phụ rồi leo thang gọi trái phép sang service lõi như `AccountService`. |
| **Latency P95 / P99** | Độ trễ phân vị 95% / 99% | Ngưỡng thời gian phản hồi tối đa của 95% hoặc 99% request nhanh nhất. |
| **Least Privilege** | Nguyên tắc đặc quyền tối thiểu | Chỉ cấp đúng quyền, đúng danh tính whitelist và đúng cổng mạng tối thiểu cần thiết. |
| **Linkerd** | Lưới dịch vụ siêu nhẹ (Rust) | Service Mesh tự động gắn sidecar, xoay cert mTLS 24h và L7 LB mà không cần YAML Envoy phức tạp. |
| **Local NuGet Feed** | Kho gói NuGet cục bộ | Thư mục `artifacts/packages` chứa `.nupkg` đóng gói theo 2 pha DAG giúp tăng tốc build microservices. |
| **Magic Numbers** | Hằng số trần vô nghĩa trong code | Các số nguyên trần (`0`, `1`, `2`, `-1`) bị cấm; bắt buộc thay bằng Strongly-Typed Enum hoặc hằng số có tên. |
| **Mixed Gateway Mode** | Chế độ xác thực hỗn hợp tại Gateway | Cho phép REST `/api` xác thực JWT/Cookie người dùng nhưng luôn chặn kiểm tra mọi cuộc gọi gRPC. |
| **Modular Monolith** | Đơn khối mô-đun hóa | Tổ chức code tách biệt domain trong 1 ứng dụng chạy chung tiến trình, chưa tách deploy độc lập. |
| **Monolithic Gateway** | Cổng vào nguyên khối bị phình to | Gateway ôm quá nhiều nghiệp vụ dẫn đến tắc nghẽn build/deploy khi nhiều team cùng sửa. |
| **mTLS (Mutual TLS)** | Xác thực TLS hai chiều | Cả Server và Client đều phải xác minh chứng chỉ số tin cậy lẫn nhau. |
| **Multi-Agent Cross-Review** | Kiểm soát chéo đa tác nhân | Cơ chế dùng các tác nhân độc lập (Review & Challenger) thẩm định chéo thay đổi của tác nhân thực thi. |
| **Native MERGE Auditing** | Kiểm toán gộp bản ghi gốc của DB | Dùng `RETURNING (xmax = 0)` hoặc `OUTPUT $action` để phân loại Insert/Update trong 1 lệnh. |
| **NetworkPolicy** | Tường lửa phân vùng mạng Pod K8s | Chính sách K8s kiểm soát Pod nào được phép nói chuyện với Pod/Database nào. |
| **Non-blocking Local Transaction** | Giao dịch cục bộ không khóa phân tán | Commit giao dịch nội bộ nhanh trong vài ms thay vì giữ lock chéo nhiều microservices. |
| **North-South Traffic** | Lưu lượng từ ngoài vào hệ thống | Traffic đi từ thiết bị người dùng/IoT qua Edge Gateway vào các BFF/SSO. |
| **ObjectPoolStore** | Kho tái sử dụng đối tượng wrapper | Lưu và tái sử dụng các container kết quả DB (`NpOnWrapperResult`) giúp đạt Zero-Allocation. |
| **Observability Stack** | Hệ sinh thái giám sát & log tập trung | Tổ hợp Prometheus, Grafana, Loki và Elasticsearch/Kibana theo dõi sức khỏe hệ thống. |
| **Optimistic Concurrency Control** | Kiểm soát xung đột lạc quan | Kiểm tra cột `version` khi cập nhật để chống ghi đè dữ liệu cũ (Lost Update). |
| **Option 3A / Option 3B** | mTLS tầng App / mTLS tầng ServiceMesh | Hai chế độ bảo mật liên dịch vụ: Kestrel tự giữ cert (3A) hoặc ủy quyền cho Envoy Sidecar (3B). |
| **Options Pattern** | Mẫu cấu hình định kiểu mạnh | Đóng gói cấu hình vào lớp/record Options qua `IOptions<T>` và kiểm định bằng `ValidateOnStart()`. |
| **Parallel-Session Handoff Gate** | Cổng kiểm soát bàn giao phiên song song | Rào chắn ngăn tác nhân sửa tệp của phiên song song đang chạy khi chưa có xác nhận bàn giao hoàn tất. |
| **Payload Limit** | Giới hạn kích thước dữ liệu truyền | Mức trần `30 MB` cho thông điệp gRPC và HTTP body nhằm chống tấn công cạn RAM (OOM). |
| **PBKDF2** | Thuật toán dẫn xuất khóa băm mật khẩu | Băm mật khẩu nhiều vòng kèm salt nhằm làm chậm tấn công dò mật khẩu. |
| **PgBouncer** | Proxy gom kết nối PostgreSQL | Bộ đệm pooling đứng trước Postgres giúp nhiều Pod chia sẻ số kết nối giới hạn an toàn. |
| **Poison Message** | Tin nhắn độc gây lỗi lặp | Message hỏng dữ liệu khiến consumer crash lặp đi lặp lại cần cách ly sang DLQ. |
| **Ports** | Cổng giao tiếp trừu tượng | Interface đặt tại tầng trung lập `Common/` để tách nghiệp vụ khỏi triển khai gRPC/DB cụ thể ở tầng ngoài. |
| **Protobuf** | Định dạng tuần tự hóa nhị phân | Cấu trúc dữ liệu nhị phân gọn nhẹ do Google thiết kế làm nền cho gRPC. |
| **Rate Limiting** | Giới hạn tần suất truy cập | Chặn bớt request vượt ngưỡng theo IP/Token tại Gateway để chống brute-force và DoS. |
| **RBAC** | Kiểm soát truy cập theo vai trò | Phân quyền người dùng chi tiết theo vai trò và từng `Controller/Action`. |
| **Read-Only Audit** | Kiểm toán chỉ đọc | Trạng thái đánh giá mã nguồn và xuất báo cáo review mà không chỉnh sửa trực tiếp tệp trong repository. |
| **Redis Broadcast** | Phát sóng đồng bộ qua Redis Pub/Sub | Cơ chế thông báo tức thời giữa các node để đồng bộ hoặc xóa cache cũ. |
| **Retry Storm** | Bão thử lại gây sập hệ thống | Nhiều client cùng lúc retry dồn dập vào một dịch vụ đang quá tải. |
| **Saga Pattern** | Mẫu giao dịch phân tán chuỗi bù trừ | Chia giao dịch đa dịch vụ thành các bước cục bộ kèm hành động bù trừ khi lỗi. |
| **SANITIZE_SET** | Làm sạch và ghi đè header XFCC | Cấu hình Envoy xóa XFCC giả từ ngoài và chỉ gán danh tính từ kết nối mTLS đã xác thực. |
| **Schema-First gRPC** | gRPC ưu tiên hợp đồng `.proto` | Dùng file `.proto` làm chuẩn giao tiếp duy nhất đóng gói thành NuGet (`NpOn.*.Proto`). |
| **SDS (Secret Discovery Service)** | Dịch vụ cấp phát chứng chỉ động | Giao thức Envoy nhận cert/key trực tiếp trên RAM qua socket không cần đọc file đĩa. |
| **SecurityContext** | Ngữ cảnh bảo mật container K8s | Thiết lập quyền tối thiểu cho Pod (`runAsNonRoot`, `readOnlyRootFilesystem`, drop capabilities). |
| **SemaphoreSlim Throttling** | Điều tiết kết nối bằng Semaphore | Giới hạn số luồng mở kết nối DB đồng thời để chống tràn connection pool. |
| **Service Locator Anti-Pattern** | Phản mẫu Bộ định vị dịch vụ | Truyền `IServiceProvider` vào logic nghiệp vụ để tự resolve phụ thuộc, làm ẩn hợp đồng constructor và khó kiểm thử. |
| **Shared Network Namespace** | Dùng chung không gian mạng container | Cho phép Envoy và app giao tiếp qua `127.0.0.1` và chặn truy cập trực tiếp cổng plaintext từ ngoài. |
| **ShortGuid** | Định danh GUID rút gọn an toàn URL | Chuỗi Base64 URL-safe dài 22 ký tự biểu diễn GUID gọn nhẹ cho URL và header. |
| **SPIFFE / SVID** | Chuẩn định danh & chứng chỉ workload | Định danh URI (`spiffe://...`) gắn trong chứng chỉ X.509 để nhận diện microservice độc lập IP. |
| **SPIRE** | Hệ thống cấp phát danh tính SPIFFE | Thành phần hạ tầng tự động xác thực Pod và xoay vòng SVID qua SDS theo giờ. |
| **SSO (Single Sign-On)** | Hệ thống đăng nhập một lần | Dịch vụ quản lý đăng nhập, phiên, token và phân quyền tập trung (`NpOn.SSO`). |
| **Startup Validation** | Kiểm định cấu hình lúc khởi động | Bật `ValidateOnStart()`, `ValidateOnBuild`, `ValidateScopes` để phát hiện thiếu cấu hình hoặc lỗi DI ngay khi app khởi chạy. |
| **StorageAdapter** | Bộ chuyển đổi tầng lưu trữ | Lớp cô lập logic truy vấn DB/gRPC nội bộ khỏi tầng nghiệp vụ của microservice. |
| **Strict Microservice Mode** | Chế độ bảo vệ nghiêm ngặt toàn bộ route | Bắt buộc mọi endpoint không gắn `[AllowAnonymous]` trên microservice phải qua xác thực liên dịch vụ. |
| **Strongly-Typed Enum** | Kiểu liệt kê định kiểu mạnh | Quy chuẩn định nghĩa trạng thái/cấu hình bằng Enum kèm `[Display(Name = "...")]` tiếng Anh. |
| **Test Seams** | Điểm nối kiểm thử | Các thành viên công khai hoặc forwarder `[Obsolete]` được giữ ổn định để bộ unit/security test tiếp tục kiểm chứng an toàn. |
| **Thin Edge Gateway** | Cổng biên mỏng ở rìa hệ thống | Gateway chỉ làm TLS, WAF, Rate Limit và định tuyến (`/api/*`) tới các BFF độc lập. |
| **Throughput** | Thông lượng xử lý | Số lượng bản ghi hoặc request mà hệ thống hoàn thành trong một giây. |
| **Timing Attack / FixedTimeEquals** | Tấn công đo thời gian / So sánh hằng số | Ngăn lộ chuỗi bí mật qua chênh lệch thời gian so sánh bằng `CryptographicOperations.FixedTimeEquals`. |
| **Transactional Inbox** | Hộp thư đến chống trùng giao dịch | Lưu vết thông điệp đã xử lý và kiểm tra version để đảm bảo Idempotency. |
| **Transactional Outbox** | Hộp thư đi đồng bộ giao dịch | Lưu sự kiện cùng transaction DB nghiệp vụ để loại bỏ rủi ro mất tin Dual-Write. |
| **Unified UDAL** | Tầng truy cập dữ liệu hợp nhất | Kiến trúc lõi truy vấn đa CSDL siêu tốc kết hợp Semaphore, ObjectPool và IL Emit. |
| **UUID v7** | Định danh duy nhất sắp xếp theo thời gian | Chuẩn `Guid.CreateVersion7()` mặc định giúp chống phân mảnh chỉ mục B-Tree trong DB. |
| **WAF (Web Application Firewall)** | Tường lửa ứng dụng Web | Lớp lọc tấn công HTTP phổ biến (SQLi, XSS, Bot) tại rìa ngoài trước khi vào ứng dụng. |
| **WrapperCacheStore** | Kho đệm delegate biên dịch | Cache vĩnh viễn các hàm mapping IL Emit đã sinh để tránh biên dịch lại. |
| **XFCC (`x-forwarded-client-cert`)** | Header danh tính chứng chỉ từ Envoy | Header chứa SPIFFE URI và Subject của service gọi để app kiểm tra phân quyền whitelist. |
| **XFF Spoofing** | Giả mạo IP qua header X-Forwarded-For | Tấn công chèn IP giả `127.0.0.1` vào header để qua mặt kiểm tra proxy; chặn bằng IP socket gốc. |
| **Zero-Allocation** | Không cấp phát rác bộ nhớ | Tối ưu hot-path để không tạo đối tượng thừa trên heap, bảo vệ hiệu năng GC. |
| **Zero-Trust** | Kiến trúc không mặc định tin cậy | Mọi giao tiếp nội bộ đều phải xác thực danh tính, mã hóa và kiểm tra quyền tối thiểu. |
