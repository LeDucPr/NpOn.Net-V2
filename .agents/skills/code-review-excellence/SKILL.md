---
name: code-review-excellence
description: Kỹ năng review code đỉnh cao theo chuẩn Google Engineering Practices và Microsoft .NET Clean Architecture, kiểm soát zero-allocation, cấm magic numbers, và bảo toàn ranh giới phân tầng.
---

# Kỹ Năng Review Code Đỉnh Cao (Code Review Excellence Skill)

Quy chuẩn review mã nguồn này được tổng hợp từ **Google Engineering Practices (eng-practices)** và **Microsoft .NET Architecture Best Practices**, được thiết kế riêng cho hệ sinh thái hiệu năng cao NpOn.Net-V2.

Mọi AI Bot khi đọc, đánh giá hoặc tạo mới mã nguồn phải duyệt qua danh sách kiểm tra (Review Checklist) sau:

---

## 1. Kiểm Soát Ranh Giới Kiến Trúc (Architecture & Layer Boundaries)
- [ ] **Gateway Isolation**: Các Controller trong `Controllers/` KHÔNG chứa bất kỳ tham chiếu nào tới `NpgsqlConnection`, `SqlConnection` hay DB driver nào. Mọi giao tiếp với backend phải qua gRPC Code-First (`protobuf-net.Grpc`).
- [ ] **Domain & DTO Immutability**: Các Domain Entity, Options và Result DTO mới ưu tiên định nghĩa bằng `record` với thuộc tính `init-only` (`public string Name { get; init; }`); riêng các `*RModel` được Dynamic IL Emit ánh xạ trực tiếp, `NpOnBaseGrpcObject` và Protobuf DTO giữ `{ get; set; }` khả biến (đồng bộ với Mục 6) trừ khi đã vượt qua toàn bộ `DynamicObjectMapper`, `FieldMap` và `ProtobufRoundTrip` tests.
- [ ] **Central Package Management**: Không có thẻ `<PackageReference>` nào chứa thuộc tính `Version="..."` trong các file `.csproj`.

---

## 2. Kiểm Soát Hiệu Năng & Zero-Allocation (Performance & Allocations)
- [ ] **Cấm Reflection trên Hot-Path**: Tuyệt đối không gọi `Type.GetProperty()`, `PropertyInfo.SetValue()`, hoặc các bộ mapper reflection chậm. Bắt buộc dùng **Dynamic IL Emit** (`DynamicMethod`).
- [ ] **IL Evaluation Stack Balance**: Mọi đoạn mã sinh IL phải bảo đảm stack cân bằng: tiêu thụ hết giá trị đã push lên stack, gọi `OpCodes.Pop` khi discard return value, và `OpCodes.Box` khi chuyển Value Type sang `object`.
- [ ] **Buffer & Wrapper Pooling**: Các đối tượng wrapper trung gian (`NpOnWrapperResult`, cell/row buffers) phải được mượn từ `ArrayPool<T>` hoặc `IObjectPoolStore` và hoàn trả trong khối `finally`.
- [ ] **Zero GC Leak**: Chạy vòng lặp 10,000 lần phải đạt: **Gen0 = 0, Gen1 = 0, Gen2 = 0**.

---

## 3. Quy Chuẩn Kiểu Dữ Liệu & Cấm Magic Numbers
- [ ] **No Magic Numbers**: Không dùng số nguyên trần (`0`, `1`, `2`, `-1`) để đại diện cho trạng thái, thao tác CRUD, hoặc phân loại. Bắt buộc sử dụng Strongly-Typed Enum (`ERepositoryAction`, `EMergeClassification`, `ESagaStatus`).
- [ ] **Type Mapping Safety**: Sử dụng `NpOnTypeConverter` để đảm bảo chuyển đổi an toàn cho Guids, Enums, Nullables, DateTime/DateOnly, Arrays, và JSONB complex types.

---

## 4. Quản Lý Đồng Thời & Saga Resiliency (Concurrency & Saga)
- [ ] **Optimistic Concurrency Control (OCC)**: Mọi thao tác cập nhật hoặc Merge trên thực thể tham gia Saga bắt buộc kiểm tra `WHERE version = @expected_version`.
- [ ] **Dual-Write Protection**: Event Outbox bắt buộc được ghi trong cùng một `NpgsqlTransaction` với câu lệnh nghiệp vụ.
- [ ] **Idempotent Inbox**: Consumer phải kiểm tra `saga_inbox` và `saga_inbox_entity_state` để loại bỏ duplicate và bảo vệ tính thứ tự nhân quả (Causality Order).

---

## 5. Vệ Sinh Mã Nguồn (Cleanliness & Diagnostics)
- [ ] **No Diagnostic Printfs**: Tuyệt đối không để lại `Console.WriteLine` trong mã nguồn sản phẩm.
- [ ] **Async/Await Hygiene**: Không bao giờ sử dụng `.Result` hoặc `.Wait()` gây thread pool starvation / deadlock. Luôn sử dụng `await` hoặc `ValueTask<T>`.

---

## 6. Fluent Extension `.Method()` & Độ Dễ Đọc Cho Junior (**Junior Readability**)
- [ ] **Quy ước tiền tố Fluent `.Method()`**: `IServiceCollection` dùng `AddNpOn*` (TUYỆT ĐỐI không đặt tên `Use*` trên `IServiceCollection`, chỉ giữ `[Obsolete]` forwarder nếu cần bảo toàn test seam); Sub-builder `INpOn*Builder` dùng `With*`; `IApplicationBuilder` dùng `UseNpOn*`; `IEndpointRouteBuilder` dùng `MapNpOn*`.
- [ ] **Không tham số `out` trong DI Extensions**: Không viết `AddDefaultKestrelListenConfig(out protocols)` — chuyển sang Options/Fluent builder và kiểm định `ValidateOnBuild = true` + `ValidateScopes = true`.
- [ ] **Độ sâu lồng ghép $\le 3$ & Guard Clauses**: Dùng `ArgumentNullException.ThrowIfNull(...)` và **Early Return** (*Thoát hàm sớm*) ở đầu hàm để giữ luồng code phẳng cho lập trình viên mới đọc hiểu.
- [ ] **Bảo toàn Stack Trace & Kỷ luật lỗi**: Luôn dùng `throw;` (tuyệt đối cấm `throw e;`), đúng log level (`LogWarning` gọi `logger.LogWarning`), không dùng bitwise `&` trên `bool`, không để chuỗi thông báo/comment thiếu chuyên nghiệp.
- [ ] **XML Documentation & An toàn DTO Immutability**: Có `/// <summary>` trên mọi `public` API; dùng `record` cho Options/Result DTO mới nhưng không ép chuyển các `*RModel`/`NpOnBaseGrpcObject`/Entity được IL Emit ánh xạ nếu chưa pass toàn bộ `DynamicObjectMapper`, `FieldMap` và `ProtobufRoundTrip` tests.

---

## 7. Liên Kết Quy Chuẩn Mở Rộng (Cross-References)

- **Kiến trúc Fluent Extension `.Method()` chuẩn `.NET 10`** (`AddNpOn*`/`With*`/`UseNpOn*`/`MapNpOn*`, `IOptions<T>` + `ValidateOnStart`, tách Host/SDK): xem [dotnet-fluent-extension-architecture](../dotnet-fluent-extension-architecture/SKILL.md).
- **Quy trình Kiểm soát chéo & Bộ tiêu chí 10 điểm (`CR-01`–`CR-10`)**: xem [cross-review-governance](../cross-review-governance/SKILL.md).
- **Clean Code & Readability C#/.NET 10** (đặt tên `_camelCase`/`s_camelCase`, **Guard Clauses**, độ sâu lồng ghép $\le 3$, XML docs, bảo vệ hot-path IL Emit): xem [csharp-clean-code](../csharp-clean-code/SKILL.md).
- **Clean System Boundaries & DI** (cấm **Service Locator**, **Captive Dependency**, `BuildServiceProvider()`, static callback side-effects, tách `HttpCommonProgram` khỏi Microservices): xem [clean-boundaries-di](../clean-boundaries-di/SKILL.md).
- **Observability & Correlation** (W3C `traceparent` / `TraceId` + `CorrelationId`, `[LoggerMessage]` zero-allocation, `SensitiveDataMasker`, Dual-Tier Fallback chống mất log): xem [observability-logging-correlation](../observability-logging-correlation/SKILL.md).

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Captive Dependency** | Phụ thuộc bị giam cầm vòng đời | Lỗi DI khi `Singleton` giữ `Scoped` hoặc `IDisposable` `Transient`, gây lỗi đồng thời và rò rỉ tài nguyên. |
| **Dynamic IL Emit** | Sinh mã trung gian IL động lúc chạy | Tạo delegate ánh xạ bằng `DynamicMethod` đạt tốc độ native, tuyệt đối không thay bằng Reflection trên hot-path. |
| **Early Return** | Thoát hàm sớm | Trả về ngay đầu hàm khi không thỏa điều kiện để giữ luồng xử lý chính phẳng và dễ đọc. |
| **Fluent Extension Methods** | Phương thức mở rộng gọi chuỗi liên tiếp | Chuỗi gọi `AddNpOn*().With*()` / `UseNpOn*()` / `MapNpOn*()` chuẩn .NET không dùng `out` param hay `Use*` trên `IServiceCollection`. |
| **Gateway Isolation** | Cô lập cổng giao tiếp Gateway | Đảm bảo `Controllers/` không chứa bất kỳ driver DB hay logic lưu trữ trực tiếp nào. |
| **Guard Clauses** | Mệnh đề kiểm tra biên đầu hàm | Kiểm tra điều kiện bất hợp lệ ngay đầu phương thức (`ThrowIfNull`) để giảm lồng ghép sâu. |
| **Junior Readability** | Độ dễ đọc cho lập trình viên mới | Yêu cầu code phẳng ($\le 3$ cấp), guard clauses rõ ràng, `throw;` chuẩn và không chứa chuỗi phản cảm. |
| **Magic Numbers** | Con số ma thuật vô nghĩa | Số nguyên trần thay cho trạng thái/loại hành động, bị cấm để nhường chỗ cho Strongly-Typed Enums. |
| **Optimistic Concurrency Control (OCC)** | Kiểm soát xung đột đồng thời lạc quan | Xác minh `version` khi cập nhật thực thể Saga để ngăn ghi đè sai thứ tự mà không cần khóa DB. |
| **Zero-Allocation** | Không cấp phát bộ nhớ rác | Tối ưu vòng lặp bằng `ArrayPool<T>`, `IObjectPoolStore` và `[LoggerMessage]` để giữ `GC Gen2 = 0`. |


