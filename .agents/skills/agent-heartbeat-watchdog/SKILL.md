---
name: agent-heartbeat-watchdog
description: "Kỹ năng thúc đít & giám sát tiến độ Agent/Subagent/Swarm (Heartbeat & Proof-of-Progress Watchdog): ép buộc báo cáo nhịp tim định kỳ, kèm bằng chứng cụ thể đang xử lý khi tác vụ chạy lâu, phát hiện agent xong việc quên báo lại hoặc bị treo im lặng và thực thi escalated nudge / kill-replace."
---

# Kỹ Năng Giám Sát Nhịp Tim & Thúc Đít Agent (Agent Heartbeat & Stall Watchdog)

Kỹ năng này chống tình trạng subagent / swarm worker / teamwork chạy quá lâu trong im lặng, xong việc nhưng quên báo lại (`silent completion`), hoặc bị kẹt vòng lặp (`stall`) làm mất thời gian của người dùng.

---

## 1. Giao Ước Nhịp Tim Bắt Buộc Cho Mọi Worker / Subagent (Heartbeat Contract)

Mỗi khi điều phối viên (`coordinator`) giao việc cho subagent, swarm worker, hoặc chuỗi nhiều bước kéo dài **> 60 giây**, **BẮT BUỘC** nhúng 4 điều khoản sau vào `brief` / `Prompt`:

1. **Báo cáo ngay khi hoàn thành (`[done]`)**: Ngay khi hoàn tất mục tiêu hoặc bị chặn (`[blocked]`), worker phải gửi tin nhắn báo ngay về `@coordinator` (hoặc peer kế tiếp) — tuyệt đối không tự dừng im lặng ở trạng thái `waiting`.
2. **Nhịp tim kèm Bằng Chứng Tiến Độ (`[heartbeat]`)**: Nếu một bước chạy quá **90–120 giây** mà chưa xong toàn bộ, worker **BẮT BUỘC** phát 1 dòng `[heartbeat]` ngắn gọn chứa **bằng chứng thực tế** (không được chỉ nói "đang xử lý"):
   - Định dạng chuẩn:
     ```text
     [heartbeat] <bước đang làm> | Bằng chứng: <file đã tạo/sửa + dung lượng hoặc số dòng | lệnh đang chạy/đã pass | container/test vừa xong> | Bước tiếp theo: <việc kế tiếp> | ETA: ~<số>s
     ```
3. **Bằng Chứng Bắt Buộc Khi Xử Lý Quá Lâu (> 3 phút)**:
   - Phải đính kèm ít nhất 1 trong các bằng chứng kiểm chứng được:
     * Đường dẫn file đầu ra đã ghi dở / artifact / log task + timestamp mới nhất.
     * Output thực tế gần nhất (ví dụ: `3/5 DB tests passed: PG=OK, ClickHouse FINAL=OK, đang chạy ScyllaDB`).
     * Chỉ số tài nguyên hoặc trạng thái lệnh (`dotnet build` 0 errors, container `Up`, số dòng SQL/test đã chạy).
   - Nếu không có bằng chứng tiến triển mới sau 2 chu kỳ liên tiếp → tự báo `[blocked]` thay vì tiếp tục đốt thời gian và quota.
4. **Cấm Im Lặng Sau Khi Xong Việc**: Mọi worker khi xong tác vụ phải kết thúc bằng `[done] <tóm tắt ngắn> | Artifacts/Files: <danh sách>` rồi mới nghỉ.

---

## 2. Quy Trình Thúc Đít Của Coordinator (Watchdog Escalation Ladder)

Khi `coordinator` giám sát subagent / swarm / teamwork:

| Mốc thời gian im lặng | Hành động bắt buộc của Coordinator |
| :--- | :--- |
| **Kiểm tra trạng thái thực (T+90s – T+120s)** | Gọi `manage_subagents { Action: "list" }` hoặc `swarm { action: "status" }` + đọc 5–10 dòng cuối của `transcript.jsonl` (`Get-Content ... -Tail 8`) để kiểm tra `state`, `lastStepTime` và bằng chứng thực tế. |
| **Cấp 1 — Nhắc nhẹ (`Nudge`)** | Nếu worker ở trạng thái `waiting` (đã xong nhưng quên báo!) hoặc im lặng > 2 phút: gửi tin nhắn `send_message` / `post_message` yêu cầu trả lời ngay với `[heartbeat]` + bằng chứng cụ thể. |
| **Cấp 2 — Ép xuất bằng chứng (`Hard Check`, > 4 phút)** | Yêu cầu worker xả ngay kết quả trung gian ra file/báo cáo những phần đã xong, liệt kê đúng điểm tắc nghẽn và không chạy thêm vòng lặp thăm dò dư thừa. |
| **Cấp 3 — Cắt & Thay thế (`Kill & Takeover`, > 6 phút không có tiến triển mới)** | Nếu `lastStepTime` đứng im hoặc worker lặp lỗi cũ không có artifact/output mới: `kill` worker đó (nhớ dọn sạch theo Rule 12 Quota Guard) và tự xử lý trực tiếp phần còn lại hoặc giao worker mới với phạm vi hẹp hơn. |

---

## 3. Mẫu Chẩn Đoán Nhanh Bằng Chứng Hoạt Động (PowerShell)

```powershell
# 1. Xem trạng thái sống + mốc thời gian bước gần nhất của subagent (qua manage_subagents list)
# 2. Soi 8 dòng cuối transcript để lấy bằng chứng cụ thể đang làm gì (tiết kiệm token):
Get-Content "<transcript.jsonl>" -Tail 8 | ForEach-Object {
    if ($_.Length -gt 240) { $_.Substring(0, 240) + "..." } else { $_ }
}
```

---

## 4. Ràng Buộc An Toàn Quota (Kết Hợp `AGENTS.md` Mục 12)

- **Không poll vòng lặp vô hạn**: Chỉ kiểm tra khi người dùng hỏi, khi nhận wakeup từ hệ thống, hoặc khi đã qua ngưỡng thời gian rõ ràng.
- **Không tự bật cron/daemon nền** nếu người dùng không yêu cầu rõ trong tin nhắn hiện tại.
- **Dọn sạch 100% cuối phiên**: Khi hoàn tất mục tiêu, bắt buộc đóng/kill toàn bộ worker còn treo và xác minh `manage_subagents list` + `manage_task list` rỗng.

---

## 🇻🇳 Bảng Dịch & Mô Tả Thuật Ngữ (Tiếng Anh → Tiếng Việt → Mô Tả Tiếng Việt)

| Thuật ngữ Tiếng Anh | Dịch sang Tiếng Việt | Mô tả Tiếng Việt |
| :--- | :--- | :--- |
| **Heartbeat** | Nhịp tim báo cáo tiến độ | Tín hiệu cập nhật ngắn định kỳ từ agent đang chạy để chứng minh tác vụ vẫn sống và có tiến triển thực. |
| **Proof-of-Progress** | Bằng chứng tiến triển thực tế | Dữ liệu kiểm chứng được (file đã sinh, dòng log mới, số test đã pass, container đã lên) kèm trong mỗi heartbeat. |
| **Silent Completion** | Hoàn tất trong im lặng | Lỗi worker đã chạy xong nhưng quên gửi thông báo `[done]` về coordinator khiến cả dây chuyền bị đứng chờ. |
| **Stall Watchdog** | Bộ giám sát phát hiện treo | Cơ chế đối chiếu `lastStepTime`, trạng thái `waiting/working` và tiến độ thực tế để thúc đẩy hoặc thay thế worker bị kẹt. |
| **Escalation Ladder** | Nấc thang xử lý leo thang | Chuỗi hành động theo thời gian: Kiểm tra thực tế → Nhắc nhẹ (Nudge) → Ép xuất bằng chứng → Cắt & Thay thế. |
