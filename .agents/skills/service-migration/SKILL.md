---
name: service-migration
description: "Quy chuẩn kiến trúc và bảo mật cho MicroServices/Migration (NpOn.MigrationService): di trú dữ liệu hai chiều PostgreSQL <-> ScyllaDB/Cassandra, BẮT BUỘC tra cứu query/template qua GeneralService, kiểm soát whitelist định danh CQL chống injection, đối xứng 22 kiểu dữ liệu Driver Parity và Zero GC Leak."
---

# Kỹ Năng Thiết Kế & Kiểm Định `MicroServices/Migration` (Migration Service Skill)

Tài liệu này quy định các tiêu chuẩn an toàn dữ liệu, hiệu năng và bảo mật cho **dịch vụ chuyển đổi & đồng bộ dữ liệu đa engine (`MicroServices/Migration`)** giữa **PostgreSQL** và **ScyllaDB / Apache Cassandra**.

---

## 1. Kiến Trúc & Phạm Vi `NpOn.MigrationService`

- **Giao tiếp & Bảo mật liên dịch vụ (`Program.cs`)**:
  - Lắng nghe gRPC tại cổng `40002`, kế thừa `HttpCommonProgram`, áp dụng hợp đồng **Schema-First gRPC** (`NpOn.Migration.Proto` / `CassandraMigrationProtoGrpcService`) song song Code-First (`ICassandraMigration`).
  - Whitelist `AllowedInterServiceIdentities`: `Sso`, `MigrationService`.
  - Kết nối đồng thời `IPostgresFactoryWrapper` (`AddPostgres`) và `ICassandraFactoryWrapper` (`AddCassandra`) thông qua tầng truy cập hợp nhất **Unified UDAL**.

---

## 2. QUY CHUẨN BẮT BUỘC: Tra Cứu Query & Template Qua `GeneralService`

- **Không Hardcode SQL/CQL Phân Tán**:
  - Mọi câu lệnh đọc phân trang nguồn (`keyset pagination`), truy vấn metadata tìm khóa chính (`information_schema.key_column_usage`), và template chuyển đổi CQL **BẮT BUỘC** được quản lý tập trung tại `GeneralService` (`tblmaster` + `fld_query_master`) và giải quyết qua `FldMasterProtoService.GetExecCommand` (`NpOn.General.Proto`).
  - Khi cần bổ sung bảng mới vào danh sách di trú (`TransferTable`), phải định nghĩa mã query và schema tham số tại `GeneralService` thay vì cộng chuỗi SQL trực tiếp trong `CassandraMigration.cs`.

---

## 3. Chống CQL & SQL Injection: Identifier Whitelisting & Parameterized Binding

- **Rủi ro Injection khi di trú bảng động**:
  - Tuyệt đối không nội suy giá trị dữ liệu trực tiếp vào chuỗi truy vấn kiểu `$"WHERE {sortColumn} > '{lastId}'"` (vi phạm **CWE-89: SQL/CQL Injection**).
- **Quy tắc Bắt buộc 2 Lớp**:
  1. **Whitelist định danh CQL/SQL (`TableName`, `Keyspace`, `SortColumn`)**:
     - Trước khi truyền vào `NpOnWrapperResultQueryBuilder.ToQueryBuilder(EDbLanguage.Cql).WithTable(tableName)` hoặc câu lệnh đọc nguồn, mọi tên bảng và tên cột động **BẮT BUỘC** phải khớp tập bảng cho phép (enum/whitelist cố định) và vượt qua regex xác thực định danh `^[a-zA-Z_][a-zA-Z0-9_]*$`.
  2. **Parameterized Binding cho mọi giá trị dữ liệu**:
     - Giá trị con trỏ phân trang (`@last_id`, `@page_size`, `@table_name`) bắt buộc truyền qua `INpOnDbCommandParam` có kiểu dữ liệu tường minh (`NpgsqlDbType`, `ECassandraDbType`), tuyệt đối không ghép chuỗi `'...'`.

---

## 4. Đối Xứng 22 Kiểu Dữ Liệu & Null-Safety (`Driver Parity Standard`)

Tuân thủ tuyệt đối **Mục 10 của `AGENTS.md`** khi chuyển đổi qua lại giữa `NpOn.PostgresExtCm` và `NpOn.CassandraExtCm`:

- **22 kiểu dữ liệu CQL bắt buộc ánh xạ chính xác qua `NpOnTypeConverter` & Dynamic IL Emit**:
  1. **Số học & Nguyên thủy (10 kiểu)**: `uuid` (`Guid`), `ascii` (`string`), `bigint` (`long`), `smallint` (`short`), `tinyint` (`sbyte`), `int` (`int`), `double` (`double`), `float` (`float`), `decimal` (`decimal`), `boolean` (`bool`).
  2. **Nhị phân & Định danh thời gian (2 kiểu)**: `blob` (`byte[]`), `timeuuid` (`TimeUuid` → `Guid`).
  3. **Thời gian (4 kiểu)**: `date` (`LocalDate` → `DateTime`/`DateOnly`), `time` (`LocalTime` → `TimeSpan`/`TimeOnly`), `timestamp` (`DateTimeOffset`/`DateTime`), `duration` (`TimeSpan`).
  4. **Mạng & Số nguyên lớn (2 kiểu)**: `inet` (`System.Net.IPAddress`), `varint` (`System.Numerics.BigInteger`).
  5. **Tập hợp & Cấu trúc (4 kiểu)**: `list<T>` (`List<T>`/`T[]`), `set<T>` (`HashSet<T>`/`ISet<T>`), `map<K,V>` (`Dictionary<K,V>`/`IDictionary<K,V>`), `tuple<...>`, cùng Strongly-Typed Enums.
- **Bảo đảm Null-Safety Tuyệt Đối**:
  - Khi đọc từ `Cassandra.Row`, luôn kiểm tra `row.IsNull(c)` trước khi gọi `row.GetValue(Type, c)` để triệt tiêu lỗi `NullReferenceException` do **Tombstone** (*Dấu xóa bản ghi trong Cassandra/ScyllaDB*).
  - Trường hợp null được lưu an toàn trong `FlatData` và chuyển về giá trị mặc định hoặc kiểu nullable tương ứng.

---

## 5. Zero GC Leak, Object Pooling & Tối Ưu Hot-Path Di Trú

- **Pre-Allocated Pooling (`IObjectPoolStore`)**:
  - `NpOn.MigrationService/Program.cs` cấp phát sẵn `ObjectPoolStore().PreAllocate(() => new NpOnWrapperResult(), 1000)` để tái sử dụng wrapper giữa các lô đồng bộ (500–5,000 dòng/lô).
  - Mọi buffer dữ liệu phẳng tái sử dụng từ `ArrayPool<object?>.Shared`.
- **Dynamic IL Emit & Static Caching**:
  - Ánh xạ dòng dữ liệu thông qua delegate đã biên dịch và cache vĩnh viễn (`GetOrCreateRowMapper` trong `WrapperCacheStore`), `CassandraCell<T>` cache tĩnh `DbType`, và `PrimaryKeyCache` (`ConcurrentDictionary<string, HashSet<string>>`) cache khóa chính.
  - Chuẩn kiểm thử hiệu năng bắt buộc: Throughput ánh xạ **> 10,000 ops/sec**, **GC Gen2 = 0** (Zero GC Leak) và chịu tải stress concurrency tối thiểu 50 task / 20 thread song song.

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **ArrayPool** | Kho tái sử dụng mảng | Sử dụng `ArrayPool<object?>.Shared` cho dữ liệu phẳng để tránh cấp phát rác bộ nhớ khi di trú lô lớn. |
| **CQL (Cassandra Query Language)** | Ngôn ngữ truy vấn Cassandra | Ngôn ngữ thao tác dữ liệu của ScyllaDB/Cassandra hỗ trợ đầy đủ 22 kiểu dữ liệu chuẩn kiểm thử. |
| **CQL Identifier Whitelisting** | Kiểm duyệt danh sách trắng tên bảng/cột | Chỉ cho phép tên bảng/cột hợp lệ (`^[a-zA-Z_][a-zA-Z0-9_]*$`) để ngăn chặn injection động. |
| **Driver Parity** | Tính đối xứng chuẩn mực giữa driver DB | Đảm bảo `NpOn.CassandraExtCm` có đầy đủ test, null-safety và hiệu năng ngang bằng PostgreSQL. |
| **Dynamic IL Emit** | Sinh mã trung gian IL động lúc chạy | Sinh delegate ánh xạ dòng đọc từ Postgres/Cassandra với tốc độ native và không dùng Reflection. |
| **Keyset Pagination** | Phân trang theo khóa con trỏ | Đọc tuần tự theo cột sắp xếp (`sortColumn`) thay cho `OFFSET` lớn giúp tốc độ ổn định khi bảng hàng triệu dòng. |
| **Null-Safety** | An toàn xử lý giá trị rỗng | Kiểm tra `row.IsNull(c)` trước khi đọc `Cassandra.Row` để tránh lỗi `NullReferenceException`. |
| **ObjectPoolStore** | Kho tái sử dụng đối tượng wrapper | Cấp phát trước 1,000 `NpOnWrapperResult` trong `MigrationService` để giảm áp lực Garbage Collector. |
| **Parameterized Binding** | Gán tham số tách biệt khỏi câu lệnh | Truyền giá trị lọc qua `INpOnDbCommandParam` thay vì nối chuỗi, chặn triệt để CWE-89. |
| **PrimaryKeyCache** | Bộ nhớ đệm khóa chính bảng | `ConcurrentDictionary` lưu cache metadata khóa chính CQL nhằm loại bỏ truy vấn lặp trên hot-path. |
| **Tombstone** | Dấu xóa bản ghi trong Cassandra/ScyllaDB | Bản ghi đánh dấu đã xóa trả về giá trị null khi đọc; cần `row.IsNull(c)` để xử lý an toàn. |
| **Zero GC Leak** | Không rò rỉ bộ nhớ thu gom rác | Đạt `GC Gen2 = 0` khi ánh xạ 10,000 vòng lặp dữ liệu giữa PostgreSQL và ScyllaDB. |
