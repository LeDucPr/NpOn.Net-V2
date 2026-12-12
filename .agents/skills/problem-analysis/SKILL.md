---
name: problem-analysis
description: "Kỹ năng chuyên gia phân tích vấn đề và phản biện kiến trúc trước khi cài đặt cho NpOn.Net-V2: đối chiếu giả thuyết với luồng code thực tế, săn lỗi bất biến (RYOW, Cache Poisoning, OCC, Read-Modify-Write, Writable CTE), loại bỏ over-engineering và chốt phương án tối giản an toàn."
---

# Kỹ Năng Chuyên Gia Phân Tích Vấn Đề (`Problem & Invariant Analysis Skill`)

Kỹ năng này chuẩn hóa quy trình **phân tích phản biện trước khi viết code (*Pre-Implementation Problem Analysis*)** trong **NpOn.Net-V2**, giúp phân tách rạch ròi giữa **độ phức tạp thiết yếu (*Essential Complexity*)** và **kỹ thuật hóa quá mức (*Over-Engineering*)** dựa trên bằng chứng mã nguồn thực tế thay vì lý thuyết chung chung.

---

## 1. Khi Nào Cần Kích Hoạt

Kích hoạt trước khi thiết kế hoặc sửa mã nguồn khi gặp một trong các tình huống:
1. Đề xuất tính năng hạ tầng diện rộng (Read-Replica Routing, Caching, Saga, Multi-Engine Failover, Sharding, Security Gate).
2. Có hai phương án đối lập: một phương án "đầy đủ nhưng phức tạp" và một phương án "đơn giản hơn nhưng có thể ẩn chứa edge-case".
3. Cần kiểm toán dữ liệu cấu hình trung tâm (`tblmaster`, schema, quyền RBAC, hợp đồng gRPC) trước khi cập nhật hàng loạt.

---

## 2. Quy Trình Phân Tích 5 Bước Dựa Trên Bằng Chứng Thực Tế

### Bước 1 — Tách Biến Giả Thuyết & Phạm Vi Thật (*Decompose the Thesis*)
- Viết lại luận điểm của đề xuất thành các khẳng định kiểm chứng được (*falsifiable claims*).
- Xác định rõ **những gì đã hoạt động đúng ở hiện tại** và **chi phí/ràng buộc không được phá vỡ** (Zero-Breaking-Change, Dynamic IL Emit, Zero-Allocation, Strongly-Typed Enums).

### Bước 2 — Truy Vết Luồng Thực Tế Trong Mã Nguồn (*Evidence-First Code Trace*)
- Không phán đoán theo sách giáo khoa; đọc thẳng các luồng gọi thật từ `Controllers/` → `MicroServices/*/Service/` → `*StorageAdapter/` → `Common/` → `PgSQLTable/*.sql`.
- Mọi nhận định phải kèm **đường dẫn tệp + số dòng chính xác**.

### Bước 3 — Săn Lỗi Bất Biến Ẩn (*Invariant & Failure-Mode Hunt*)
Bắt buộc rà soát 6 nhóm bất biến dễ gãy nhất trong hệ thống phân tán `NpOn.Net-V2`:
1. **Read-Your-Own-Writes (RYOW)** cùng request và **xuyên request (*Cross-Request RYOW*)** (ví dụ: ghi DB rồi dựng lại cache hoặc request kế tiếp đọc ngay).
2. **Cache Poisoning** (*Nhiễm độc bộ nhớ đệm*): dữ liệu trễ bị ghi vào L1/L2 (600s) hoặc Redis (8 giờ) kèm version mới.
3. **Read-Modify-Write (RMW) & Uniqueness Invariants**: đọc bản ghi cũ rồi ghi đè toàn bộ (lost update) hoặc kiểm tra trùng/duy nhất một bản ghi active/default.
4. **Optimistic Concurrency Control (OCC) & Locks**: các câu `SELECT version_id`, `SELECT pg_advisory_xact_lock`, `SELECT ... FOR UPDATE`, `GET_LOCK` chạy ngoài hoặc trong transaction.
5. **False-Read / Mutating Queries**: Writable CTE bắt đầu bằng `WITH ... (DELETE/INSERT/UPDATE)`, `SELECT fn_mutate()`, `CALL` DDL, `ExecuteFuncParams` thiếu thân hàm, hoặc `BulkCopy`/`BulkMerge` gắn nhầm cờ read-only/retryable.
6. **Static / Cross-Host State Leaks**: trường `static` lưu host/version/cache bị chia sẻ nhầm giữa Primary và Replica.

### Bước 4 — Cắt Bỏ Độ Phức Tạp Thừa (*Ruthless Simplification*)
- Với từng cơ chế đề xuất (ví dụ `AsyncLocal` scope, decorator, enum mới, cấu hình mới): hỏi *"Nếu bỏ nó đi, lỗ hổng cụ thể nào (kèm file + dòng) sẽ mở ra? Có cách giải nào không cần code nghiệp vụ phải biết đến hạ tầng không?"*
- Ưu tiên **Fail-Safe Default** (*mặc định an toàn khi chưa rõ*): chưa gắn nhãn → đi đường an toàn nhất (Primary / không retry).

### Bước 5 — Chốt Phương Án & Báo Cáo Kiểm Chứng (*Decision-Ready Output*)
Trình bày ngắn gọn, thẳng thắn gồm 4 phần:
1. **Kết luận thẳng**: Phần nào của đề xuất ban đầu đúng 100%, phần nào có rủi ro thật.
2. **Danh sách lỗi thực tế** (kèm mã file/dòng và mức độ nghiêm trọng).
3. **Phương án tối giản đã bịt hết lỗ hổng** (so sánh trước/sau về số điểm chạm code nghiệp vụ).
4. **Danh sách mục cần người dùng xác nhận** (các hàm/bảng nằm ngoài repo hoặc đánh đổi nghiệp vụ) trước khi sửa file.

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Cache Poisoning** | Nhiễm độc bộ nhớ đệm | Dữ liệu cũ đọc từ node bị trễ bị lưu vào cache TTL dài (L2/Redis), làm sai lệch trạng thái hệ thống kéo dài. |
| **Cross-Request RYOW** | Đọc lại dữ liệu vừa ghi xuyên yêu cầu | Request B đọc ngay kết quả vừa được Request A ghi trước đó (ví dụ khóa tài khoản xong request kế tiếp kiểm tra quyền). |
| **Essential Complexity** | Độ phức tạp thiết yếu | Mức độ phức tạp tối thiểu bắt buộc phải có để bảo vệ tính đúng đắn và an toàn dữ liệu của bài toán. |
| **Fail-Safe Default** | Mặc định an toàn khi chưa rõ | Quy tắc đẩy các lệnh chưa phân loại hoặc mơ hồ về nhánh an toàn nhất (Primary, không tự retry) để tránh hỏng dữ liệu. |
| **Falsifiable Claim** | Khẳng định kiểm chứng được | Giả thuyết kỹ thuật được phát biểu rõ ràng để kiểm tra đúng/sai trực tiếp trên mã nguồn thực tế. |
| **Invariant** | Bất biến hệ thống | Quy tắc đúng đắn không bao giờ được vi phạm (như chỉ 1 địa chỉ mặc định, quyền đã thu hồi không được sống lại). |
| **Over-Engineering** | Kỹ thuật hóa quá mức | Đưa thêm lớp trừu tượng hoặc cơ chế phức tạp (như `AsyncLocal` scope rải khắp service) khi không thực sự cần thiết. |
| **Read-Modify-Write (RMW)** | Đọc - Sửa - Ghi | Luồng đọc trạng thái cũ để tính toán rồi ghi đè lại, dễ mất cập nhật nếu đọc dữ liệu trễ từ Replica. |
| **Writable CTE** | Biểu thức bảng tạm có ghi dữ liệu | Câu SQL mở đầu bằng `WITH` nhưng chứa `INSERT`/`UPDATE`/`DELETE`, bắt buộc thực thi trên Primary. |
