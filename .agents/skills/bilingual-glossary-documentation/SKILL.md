---
name: bilingual-glossary-documentation
description: Chuẩn hóa và dịch song ngữ Anh-Việt toàn bộ thuật ngữ kỹ thuật trong NpOn.Net-V2; tự động sinh mục đối chiếu Thuật ngữ Tiếng Anh -> Dịch Tiếng Việt -> Mô tả Tiếng Việt ở cuối mỗi tài liệu Markdown (README, GLOSSARY, báo cáo kiến trúc/bảo mật).
---

# Kỹ Năng Chuẩn Hóa & Dịch Thuật Ngữ Song Ngữ (Bilingual Glossary & Documentation Skill)

Kỹ năng này hướng dẫn AI Agent và Developer chuẩn hóa cách dịch thuật ngữ kỹ thuật sang **Tiếng Việt** trong toàn bộ hệ sinh thái **NpOn.Net-V2**, đồng thời đảm bảo mọi tài liệu kỹ thuật đều có **bảng đối chiếu Thuật ngữ Tiếng Anh → Dịch sang Tiếng Việt → Mô tả Tiếng Việt ở cuối file** để đội ngũ kỹ thuật và AI Agent đọc hiểu thống nhất.

---

## 1. Khi Nào Cần Kích Hoạt Kỹ Năng Này

Kích hoạt ngay khi thực hiện một trong các tác vụ sau:
1. Tạo mới hoặc cập nhật từ điển thuật ngữ [GLOSSARY.md](../../../GLOSSARY.md), [README.md](../../../README.md), hoặc các tài liệu `ARCHITECTURE.md`.
2. Người dùng yêu cầu dịch các thuật ngữ kỹ thuật sang Tiếng Việt hoặc ánh xạ ngược thuật ngữ Tiếng Việt sang Tiếng Anh kèm giải thích.
3. Viết báo cáo kiểm định kiến trúc, rà soát bảo mật, tối ưu hiệu năng hoặc tài liệu vận hành DevOps cần phần phụ lục giải thích thuật ngữ ở cuối file.

---

## 2. Quy Chuẩn Trình Bày Thuật Ngữ Song Ngữ

### 2.1 Quy tắc dịch trong nội dung chính
*   Ở lần xuất hiện đầu tiên hoặc tiêu đề mục, luôn viết theo mẫu:
    `**English Term** (*Dịch sang Tiếng Việt*)`
    *Ví dụ:* `**Thin Edge Gateway** (*Cổng biên mỏng*)`, `**Dynamic IL Emit** (*Sinh mã trung gian IL động lúc chạy*)`, `**Lateral Movement** (*Di chuyển ngang trong mạng nội bộ*)`.
*   **Giữ nguyên tên định danh mã nguồn** (`ObjectPoolStore`, `SemaphoreSlim`, `EInterServiceIdentity`, `CommonProgram`) và **tên sản phẩm/giao thức chuẩn quốc tế** (`Envoy`, `YARP`, `gRPC`, `PostgreSQL`, `ScyllaDB`, `SPIFFE`, `XFCC`) bên cạnh phần dịch nghĩa Tiếng Việt tự nhiên, tránh dịch máy cứng nhắc làm mất nghĩa chuyên ngành.
*   Mọi thuật ngữ mới phát sinh phải đối chiếu với nguồn sự thật duy nhất tại [GLOSSARY.md](../../../GLOSSARY.md) để giữ đồng bộ bản dịch giữa các file.

### 2.2 Quy tắc bắt buộc ở cuối file Markdown
Ở **cuối mỗi tài liệu Markdown kỹ thuật** (hoặc khi người dùng yêu cầu xuất danh sách thuật ngữ), **BẮT BUỘC** tạo một mục phụ lục theo đúng cấu trúc bảng 3 cột sau:

```markdown
## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **English Term** | Bản dịch Tiếng Việt chuẩn | Mô tả ngắn gọn vai trò và ngữ cảnh áp dụng trong NpOn.Net-V2. |
```

---

## 3. Quy Trình Thực Thi 4 Bước

1. **Bước 1 — Quét & Trích xuất thuật ngữ:**
   - Rà soát các thay đổi trong `Common/`, `Controllers/`, `MicroServices/`, `Protos/`, `Docker/`, `Kubernetes/`, `.github/` hoặc trong tài liệu mục tiêu.
   - Ghi nhận toàn bộ thuật ngữ tiếng Anh về kiến trúc, mạng/gRPC, bảo mật/Zero-Trust, hiệu năng/UDAL, Saga/DB và DevOps/Observability chưa có hoặc vừa mới xuất hiện.
2. **Bước 2 — Chuẩn hóa ánh xạ Anh ↔ Việt:**
   - Nếu đầu vào là tiếng Việt (hoặc viết tắt tiếng Việt không dấu), ánh xạ về **thuật ngữ Tiếng Anh chuẩn quốc tế** trước, rồi mới chuẩn hóa cột `Dịch sang Tiếng Việt` và `Mô tả Tiếng Việt`.
   - Đối chiếu với bảng quy chuẩn ở Mục 4 và [GLOSSARY.md](../../../GLOSSARY.md) để tránh một thuật ngữ có hai cách dịch khác nhau.
3. **Bước 3 — Cập nhật nội dung & Bảng cuối file:**
   - Bổ sung dạng `**English Term** (*Dịch sang Tiếng Việt*)` vào nội dung chính nếu thiếu.
   - Sắp xếp và bổ sung đầy đủ vào bảng 3 cột `| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |` ở **cuối file**.
   - Đồng bộ thuật ngữ mới vào [GLOSSARY.md](../../../GLOSSARY.md) nếu đây là thuật ngữ dùng chung toàn hệ thống.
4. **Bước 4 — Kiểm chứng (Validation):**
   - Kiểm tra bảng Markdown cuối file không bị lệch số cột (`|` ở mỗi dòng phải khớp bảng 3 cột), không trùng lặp khóa thuật ngữ Tiếng Anh.
   - Kiểm tra mọi liên kết tới file trong repository đều tồn tại thực tế.

---

## 4. Bảng Quy Chuẩn Dịch Thuật Ngữ Cốt Lõi `NpOn.Net-V2`

| Nhóm | Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt chuẩn |
| :--- | :--- | :--- |
| **Gateway / BFF** | Thin Edge Gateway | Cổng biên mỏng |
| **Gateway / BFF** | Monolithic Gateway | Cổng giao tiếp nguyên khối phình to |
| **Gateway / BFF** | BFF (Backend for Frontend) | Dịch vụ trung gian theo miền/giao diện |
| **Mạng & gRPC** | Headless Service (`clusterIP: None`) | Dịch vụ Kubernetes không IP ảo |
| **Mạng & gRPC** | L4 vs L7 Load Balancing | Cân bằng tải tầng Giao vận vs Ứng dụng |
| **Mạng & gRPC** | h2c (HTTP/2 Cleartext) | Giao thức HTTP/2 không mã hóa |
| **Mạng & gRPC** | Backpressure | Điều tiết áp lực ngược |
| **Mạng & gRPC** | Cascading Failure | Lỗi sập dây chuyền |
| **Bảo mật** | Zero-Trust | Kiến trúc bảo mật không tin cậy mặc định |
| **Bảo mật** | Lateral Movement | Tấn công di chuyển ngang nội bộ |
| **Bảo mật** | mTLS (Mutual TLS) | Bảo mật tầng truyền tải xác thực hai chiều |
| **Bảo mật** | XFF Spoofing | Giả mạo header IP nguồn `X-Forwarded-For` |
| **Bảo mật** | Timing Attack | Tấn công dò bí mật qua độ trễ thời gian |
| **Hiệu năng / UDAL** | Dynamic IL Emit | Sinh mã trung gian IL động lúc chạy |
| **Hiệu năng / UDAL** | Zero-Allocation | Không cấp phát bộ nhớ rác trên hot-path |
| **Hiệu năng / UDAL** | Connection Pool Starvation | Cạn kiệt hồ kết nối cơ sở dữ liệu |
| **Hiệu năng / UDAL** | Driver Parity | Tính đối xứng ngang hàng giữa các driver |
| **Saga / Data** | Optimistic Concurrency Control | Kiểm soát xung đột đồng thời lạc quan |
| **Saga / Data** | Transactional Outbox / Inbox | Hộp thư đi / đến gắn giao dịch CSDL |
| **Saga / Data** | Dead Letter Queue (DLQ) | Hàng đợi thư chết (cách ly lỗi) |
| **DevOps** | Chiseled Container Image | Ảnh container tối giản không shell |
| **DevOps** | Shared Network Namespace | Dùng chung không gian mạng giữa các container |
| **DevOps** | CPM (Central Package Management) | Quản lý gói thư viện tập trung |
