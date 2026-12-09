# Rule 09: Agent Heartbeat & Proof-of-Progress Watchdog

- **Bắt buộc báo cáo tiến độ (`[heartbeat]`)**: Mọi subagent, swarm worker hoặc teamwork pipeline chạy tác vụ dài (> 90–120 giây) phải gửi nhịp tim tiến độ định kỳ kèm **bằng chứng thực tế** (file đã tạo/đọc, lệnh/test đã pass, container đang chạy, hoặc điểm tắc nghẽn cụ thể) — cấm im lặng hoàn toàn.
- **Cấm hoàn tất trong im lặng (`Silent Completion`)**: Worker xong việc bắt buộc phát `[done]` kèm danh sách file/kết quả về coordinator ngay lập tức.
- **Bằng chứng khi chạy lâu**: Nếu quá 3 phút chưa xong, phải trích dẫn bằng chứng tiến triển mới (ví dụ từ output lệnh hoặc 5–8 dòng cuối `transcript.jsonl`); nếu không có tiến triển mới sau 2 nhịp kiểm tra thì phải báo `[blocked]` hoặc để coordinator cắt/thay thế.
- Chi tiết quy trình và mẫu lệnh xem tại: `.agents/skills/agent-heartbeat-watchdog/SKILL.md`.
