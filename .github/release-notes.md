## FM 27.2.1+2536568

- Supports Steam and Xbox Game Pass on Windows, and Steam and Football Manager Touch (Apple Arcade) on Apple silicon Macs.
- **Club squads** — The editor identifies the first team from the club's team list and rechecks playing-team links if the squad appears empty.
- **Staff moves** — Move staff into empty departments and retain more existing roles. Both destination pickers now wait for the full club list.
- **Immediate transfers** — Players on loan can move from a reserve squad at either club when their membership and contract are verified. Ambiguous cases still stop before writing.

Back up your save before editing. The new move logic was tested in game on Windows. Mac checks used simulated memory with the Steam and Touch profiles.

## Which file do I download?

| File | For |
|---|---|
| `Fm27Editor.exe` | Windows desktop editor |
| `Fm27Editor-mac-arm64.dmg` | Mac desktop editor for Steam and Touch |
| `Fm27Editor.Tools.exe` | Windows command-line tools for advanced users |

**Windows 10/11 x64** — Run the editor directly. No installer or .NET download is required.

**macOS 13+** — Drag the app from the DMG to Applications. The app is ad-hoc signed and has not been notarised by Apple. If blocked, use **System Settings → Privacy & Security → Open Anyway**. macOS may request an administrator password to install or update the helper.

**Steam on Mac** — Open the updated editor first. Follow **Set up** if prompted, then restart FM through Steam to load the updated plugin. Leave SIP enabled.

[All supported game builds](https://github.com/Jackhamerp24/Football-Manager-27-Editor/blob/{TAG}/README.md#supported-platforms-and-builds)

## FM 27.2.1+2536568 trên Windows và Mac

- Hỗ trợ Steam và Xbox Game Pass trên Windows, Steam và Football Manager Touch (Apple Arcade) trên Mac chip Apple.
- **Đội hình CLB** — Editor xác định đội một từ danh sách đội của CLB và kiểm tra lại đội đang thi đấu của từng cầu thủ nếu danh sách trống.
- **Chuyển nhân viên** — Có thể chuyển vào phòng ban trống và giữ thêm một số chức danh hiện tại. Khi chuyển cầu thủ hoặc nhân viên, editor chờ tải đủ danh sách CLB trước khi cho chọn.
- **Chuyển nhượng ngay** — Hỗ trợ cầu thủ thuộc đội dự bị của CLB chủ quản hoặc CLB mượn khi xác minh được hợp đồng và đội hình. Editor vẫn dừng trước khi ghi nếu dữ liệu chưa rõ.

Hãy sao lưu save trước khi chỉnh sửa. Các thay đổi về chuyển người đã được kiểm tra trong game trên Windows. Trên Mac, các bài kiểm tra dùng bộ nhớ mô phỏng với profile Steam và Touch.

## Tải file nào?

| File | Dùng để |
|---|---|
| `Fm27Editor.exe` | Editor cho Windows |
| `Fm27Editor-mac-arm64.dmg` | Editor cho Mac, dùng cho cả Steam và Touch |
| `Fm27Editor.Tools.exe` | Công cụ dòng lệnh cho Windows |

**Windows 10/11 x64** — Chạy trực tiếp file editor, không cần cài thêm .NET.

**macOS 13+** — Kéo app từ file DMG vào Applications. App được ký ad-hoc và chưa qua công chứng của Apple. Nếu bị chặn, vào **System Settings → Privacy & Security → Open Anyway**. macOS có thể hỏi mật khẩu quản trị viên để cài hoặc cập nhật helper.

**Steam trên Mac** — Mở editor mới trước. Làm theo hướng dẫn **Set up** nếu được yêu cầu, rồi khởi động lại FM qua Steam để nạp plugin mới. Giữ SIP bật.

[Danh sách phiên bản game được hỗ trợ](https://github.com/Jackhamerp24/Football-Manager-27-Editor/blob/{TAG}/README.vi.md)

## Verify / Kiểm chứng

Built by GitHub Actions from commit `{SHA}` (tag `{TAG}`). Compare hashes with `SHA256SUMS.txt`, or check the signed build attestation:

Được GitHub Actions build từ commit `{SHA}` (tag `{TAG}`). So hash với `SHA256SUMS.txt`, hoặc kiểm chứng thực build có chữ ký:

```
gh attestation verify Fm27Editor.exe --repo Jackhamerp24/Football-Manager-27-Editor
gh attestation verify Fm27Editor-mac-arm64.dmg --repo Jackhamerp24/Football-Manager-27-Editor
```
