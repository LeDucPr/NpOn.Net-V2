---
name: csharp-clean-code
description: "Quy chuẩn viết codebase C#/.NET 10 sạch, dễ đọc và dễ bảo trì cho NpOn.Net-V2: đặt tên theo dotnet/runtime, guard clauses, giảm lồng ghép nông, Single Responsibility, Strongly-Typed Enums cấm Magic Numbers, tài liệu XML ngắn gọn trên contract, đồng thời bảo toàn tuyệt đối Dynamic IL Emit và Zero-Allocation trên hot-path."
---

# Kỹ Năng Viết Mã C#/.NET 10 Sạch & Dễ Đọc (`C# Clean Code Skill`)

Kỹ năng này quy định tiêu chuẩn viết mã **C# / .NET 10** rõ ràng, dễ đọc, ít lỗi bảo trì cho **NpOn.Net-V2**, kết hợp chuẩn kỹ thuật của **.NET Runtime** với các bất biến hiệu năng (**Dynamic IL Emit** & **Zero-Allocation**) trong `AGENTS.md`.

> **Nguồn tham chiếu chuẩn thực hành từ GitHub:**
> - `https://github.com/dotnet/runtime/blob/main/docs/coding-guidelines/coding-style.md` (Allman braces, `_camelCase` / `s_camelCase`, visibility tường minh)
> - `https://github.com/YELANDAOKONG/CSharpCleanCodeSkill` (File-scoped namespaces, guard clauses, pattern matching, danh sách kiểm tra đọc hiểu)
> - `https://github.com/Aaronontheweb/dotnet-skills` & `https://github.com/Aaronontheweb/dotnet-cursor-rules` (Async/await hygiene, tránh over-abstraction, quản lý lỗi sạch)

---

## 1. Quy Chuẩn Đặt Tên, Định Dạng & Kiểu Dữ Liệu (`dotnet/runtime` + `.NET 10`)

- **Định dạng & Quy ước đặt tên nhất quán:**
  - Dùng **file-scoped namespaces** (`namespace MicroServices.Tracker.Service...;`), dấu ngoặc nhọn **Allman braces** xuống dòng, thụt lề 4 khoảng trắng.
  - Khai báo tường minh access modifier (`public`, `internal`, `private`, `sealed`) — ưu tiên `sealed` cho các lớp Service/Middleware/Handler không thiết kế để kế thừa.
  - Quy ước đặt tên: `PascalCase` cho class/record/method/property/enum; `camelCase` cho tham số & biến cục bộ; `_camelCase` cho private instance field; `s_camelCase` cho private static field; `t_camelCase` cho `[ThreadStatic]`.
- **Tính bất biến & An toàn Null (`<Nullable>enable</Nullable>`):**
  - Toàn bộ Domain Entity, Contract DTO và ReadModel dùng `record` với thuộc tính `init` hoặc `required` khi bắt buộc (`SystemLog`, `TrackerLogAddCommand`).
  - Không lạm dụng toán tử `!` (*null-forgiving operator*) để bịt miệng compiler; kiểm tra null tường minh hoặc dùng pattern matching (`is { Length: > 0 }`).
- **Strongly-Typed Enums & Cấm Tuyệt Đối Magic Numbers:**
  - Không dùng số nguyên trần (`0`, `1`, `2`, `-1`) cho trạng thái, phân loại hay mã lỗi; bắt buộc dùng Enum định kiểu mạnh (`ETrackerSeverityBucket`, `ETrackerLogCategory`, `ETrackerQueryCode`, `ESagaStatus`) kèm `[Display(Name = "...")]` bằng **Tiếng Anh**.
  - Các ngưỡng kỹ thuật dùng hằng số đặt tên tập trung trong lớp chuyên biệt (ví dụ `TrackerPipelineConstants`).

---

## 2. Kiểm Soát Độ Phức Tạp: **Guard Clauses** & **Shallow Nesting**

- **Thoát sớm ngay đầu hàm (**Early Return** / **Guard Clauses**):**
  - Sử dụng `ArgumentNullException.ThrowIfNull(arg)` và `ArgumentException.ThrowIfNullOrWhiteSpace(str)` thay cho khối `if (...) throw ...` dài dòng.
  - Kiểm tra điều kiện biên/lỗi trước và `return` sớm để phần logic chính nằm ở mức thụt lề thấp nhất.
- **Độ sâu lồng ghép tối đa ($\le 2\text{--}3$ cấp):**
  - Tránh "arrow code" (`if` lồng `foreach` lồng `if` lồng `try`). Khi vượt quá 3 cấp lồng ghép, tách thành các helper `private static` có tên mô tả rõ ý định.
  - Ưu tiên `switch` expression và pattern matching thay cho chuỗi `if / else if` dài (ví dụ `TrackerEnumExtensions.ToBucketLabel`).

---

## 3. **Single Responsibility**, Chống Over-Engineering & Chú Thích Có Giá Trị

- **Mỗi lớp / mỗi hàm làm trọn 1 trách nhiệm:**
  - Tránh "God Class" gộp vừa đọc HTTP stream, vừa mask regex, vừa phân loại severity, vừa gọi gRPC trong một hàm 200 dòng. Tách thành các hàm thuần túy dễ kiểm thử đơn vị (`ClassifyOutcome`, `ResolveTraceId`, `MaskJsonNode`).
  - **Chống Over-Engineering (*Kỹ thuật hóa quá mức*):** Không tạo interface + wrapper + factory thừa cho một helper nội bộ chỉ có duy nhất 1 cách cài đặt và không nằm trên ranh giới kiến trúc (chỉ tạo interface cho **Ports** tại ranh giới tầng hoặc điểm cần mock/đa triển khai).
- **Comment giải thích "Tại sao (Why)", không lặp lại "Cái gì (What)":**
  - Tên biến và tên hàm phải tự giải thích hành vi. Chỉ viết comment khi giải thích lý do nghiệp vụ, ràng buộc đồng bộ UTC (`ClickHouseDriver`), hay cảnh báo an toàn luồng.
  - **XML Documentation bắt buộc trên hợp đồng công khai:** Mọi interface, class/record DTO, Enum và extension method `public` phải có `/// <summary>...</summary>` (kèm `<param>`, `<returns>` nếu có tham số phức tạp) viết ngắn gọn, kết thúc bằng dấu chấm.

---

## 4. An Toàn Bất Đồng Bộ (`Async/Await`) & Quản Lý Tài Nguyên

- **Tuyệt đối không chặn luồng đồng bộ:** Cấm `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` trên request thread hay trong hàm `Add*()` khởi tạo DI (ngăn **ThreadPool Starvation** *Đói luồng* và Deadlock).
- **Truyền `CancellationToken` xuyên suốt:** Mọi phương thức I/O, gRPC, DB, Channel reader phải nhận `CancellationToken cancellationToken = default` và truyền xuống hạ nguồn; phân biệt rõ `OperationCanceledException` do tắt host với lỗi vận hành thực sự.
- **Giải phóng tài nguyên chuẩn mực:** Dùng `using` / `await using` hoặc `try ... finally` cho `CancellationTokenSource.CreateLinkedTokenSource`, `IServiceScope`, `SemaphoreSlim`, streams, và hoàn trả buffer về `ArrayPool<T>` / `IObjectPoolStore`.

---

## 5. Vùng Bảo Vệ Hot-Path (Tương Thích Tuyệt Đối `AGENTS.md`)

> [!IMPORTANT]
> **NGUYÊN TẮC CÂN BẰNG CLEAN CODE ↔ HIỆU NĂNG:**
> Không bao giờ "dọn code cho đẹp" bằng cách hy sinh các bất biến hiệu năng cốt lõi của `NpOn.Net-V2`:
> 1. **Tuyệt đối giữ nguyên Dynamic IL Emit (`System.Reflection.Emit.DynamicMethod`)** trong `PostgresMappingExtensions`, `BulkDomainRowExtractor`, `DynamicObjectMapper`, `JsonModeWithCache` — không thay bằng Reflection (`PropertyInfo.SetValue`).
> 2. **Cấm LINQ cấp phát heap, closure capture hoặc `$"..."` string interpolation** trong các vòng lặp đọc/ghi hàng nghìn bản ghi hoặc middleware mỗi request (`TrackerGatewayLoggingMiddleware`, `TrackerLogMetrics`, `UDAL` drivers); dùng `Span<T>`, `ArrayPool<T>`, `IObjectPoolStore` và `[LoggerMessage]`.
> 3. **Xác nhận không rớt chuẩn `Gen2 = 0`** qua `.\run-harness.ps1` sau mọi đợt refactor mã nguồn.

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Allman Braces** | Quy chuẩn xuống dòng dấu ngoặc nhọn | Đặt `{` và `}` trên dòng riêng theo chuẩn `dotnet/runtime` giúp khối lệnh dễ đọc và đối xứng. |
| **Closure Capture** | Bắt giữ biến qua bao đóng | Hiện tượng lambda/LINQ tạo đối tượng ẩn trên heap để giữ biến cục bộ, gây áp lực GC trên hot-path. |
| **Dynamic IL Emit** | Sinh mã trung gian IL động lúc chạy | Tạo delegate mapping bằng `DynamicMethod` đạt tốc độ native C#, vùng bảo vệ cấm thay thế bằng Reflection. |
| **Early Return** | Thoát hàm sớm | Kết thúc ngay phương thức khi gặp điều kiện không hợp lệ để giữ luồng xử lý chính phẳng và dễ theo dõi. |
| **File-Scoped Namespace** | Không gian tên phạm vi tệp | Cú pháp `namespace X;` từ C# 10 giúp loại bỏ một cấp thụt lề thừa cho toàn bộ file mã nguồn. |
| **Guard Clauses** | Mệnh đề kiểm tra biên đầu hàm | Các kiểm tra điều kiện tiên quyết (`ArgumentNullException.ThrowIfNull`) đặt ở đầu hàm chống lỗi null sớm. |
| **Magic Numbers** | Con số ma thuật vô nghĩa | Số nguyên trần (`0`, `1`, `2`, `-1`) không qua Strongly-Typed Enum hay hằng số đặt tên, bị cấm tuyệt đối trong `NpOn.Net-V2`. |
| **Over-Engineering** | Kỹ thuật hóa quá mức | Tạo thêm interface, lớp trừu tượng hay pattern phức tạp khi bài toán không đòi hỏi ranh giới hoặc đa hình. |
| **Pattern Matching** | Đối sánh mẫu biểu thức | Cú pháp C# hiện đại (`is`, `switch` expression) giúp kiểm tra kiểu/trạng thái ngắn gọn và an toàn kiểu. |
| **Shallow Nesting** | Cấu trúc lồng ghép nông | Giới hạn độ sâu `if`/`for`/`try` tối đa 2–3 cấp nhằm triệt tiêu code mũi tên khó đọc. |
| **Single Responsibility Principle** | Nguyên lý đơn trách nhiệm | Mỗi lớp hoặc phương thức chỉ đảm nhiệm một nhiệm vụ rành mạch, dễ đọc và dễ viết unit test độc lập. |
| **Strongly-Typed Enum** | Kiểu liệt kê định kiểu mạnh | Enum có ý nghĩa tường minh kèm `[Display(Name = "...")]` tiếng Anh thay cho mã số nguyên rời rạc. |
| **ThreadPool Starvation** | Cạn kiệt hồ luồng thực thi | Nghẽn toàn bộ request server do gọi `.Result` hoặc `.Wait()` chặn luồng bất đồng bộ trên ASP.NET Core. |
| **Zero-Allocation** | Không cấp phát bộ nhớ rác | Thiết kế hàm hot-path dùng `Span<T>`, `ArrayPool<T>`, `IObjectPoolStore` và `[LoggerMessage]` để giữ `GC Gen2 = 0`. |
