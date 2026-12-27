## FM 27.2.1+2536568

- Supports Steam and Xbox Game Pass on Windows, and Steam and Football Manager Touch (Apple Arcade) on Apple silicon Macs.
- **Mass Edit age fix** — Review ages and birth dates together. The editor verifies both after writing and detects shared player-coach birthdays. Updating cannot recover previously changed dates. Use Undo while available or restore an earlier save.
- **Staff appointments** — Change roles inside a club or during a move. Select a youth or reserve squad, appoint a director of football, or replace a manager. Eligible first-team managers can swap jobs or sign new contracts. News and career history are unchanged.
- **Transfers and Undo** — More reserve-team contracts are supported. Review affected records before applying changes and see how far an interrupted Undo progressed.
- **Report a bug** — Create a local ZIP with recent changes, errors and a timeline. Review it before posting to GitHub or emailing it privately. Nothing is sent automatically.

Back up your save before editing. Staff changes were checked after Continue on Windows Steam and Game Pass. Persistence after a full restart remains unverified. New Mac staff changes were tested in simulation only. Touch lacks some appointment options.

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
- **Sửa lỗi tuổi trong Mass Edit** — Xem và kiểm tra cả tuổi lẫn ngày sinh, kể cả khi cầu thủ kiêm nhiệm công việc huấn luyện. Bản cập nhật không tự khôi phục ngày sinh đã sửa sai. Hãy dùng Undo nếu còn lịch sử hoặc nạp bản sao lưu cũ.
- **Bổ nhiệm nhân viên** — Đổi chức vụ trong CLB hoặc khi chuyển đội. Chọn đội trẻ, đội dự bị, bổ nhiệm giám đốc bóng đá hoặc thay HLV. HLV trưởng đội một đủ điều kiện có thể đổi chỗ hoặc ký hợp đồng mới. Tin tức và lịch sử nghề nghiệp chưa thay đổi.
- **Chuyển nhượng và Undo** — Hỗ trợ thêm hợp đồng ở đội dự bị. Xem trước đối tượng bị ảnh hưởng và theo dõi tiến độ khi Undo bị gián đoạn.
- **Báo lỗi** — Tạo ZIP chứa các thao tác gần đây, lỗi và diễn biến theo thời gian. Bạn có thể kiểm tra rồi đăng lên GitHub hoặc gửi riêng qua email. Editor không tự gửi dữ liệu.

Hãy sao lưu save trước khi chỉnh sửa. Các thay đổi nhân viên đã được kiểm tra sau Continue trên Steam và Game Pass cho Windows. Chưa xác minh sau khi tắt game rồi mở lại. Trên Mac, các thay đổi mới về nhân viên chỉ được kiểm thử mô phỏng. Touch thiếu một số lựa chọn bổ nhiệm.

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
