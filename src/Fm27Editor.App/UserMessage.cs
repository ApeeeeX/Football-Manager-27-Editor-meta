using Fm27Editor.Core.Game;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Competitions;
using Fm27Editor.Core.Diagnostics;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public static class UserMessage
{
    /// <summary>The short text shown to the player. The full exception goes to the log, so a bug report shows where it failed.</summary>
    public static string For(Exception error)
    {
        FlightRecorder.Current?.Log("error", error.ToString());
        return Text(error);
    }

    /// <summary>Why two clubs cannot be swapped, in words the player can act on.</summary>
    public static string ClubSwapRefusal(ClubSwapRefusedException error) => error.Reason switch
    {
        Core.Competitions.ClubSwapRefusal.SeasonStarted => Loc.F("{0} has already played its first round, so its clubs cannot be swapped this season.", error.Subject),
        Core.Competitions.ClubSwapRefusal.DifferentCountry => Loc.S("Choose a club from the same country."),
        Core.Competitions.ClubSwapRefusal.SameDivision => Loc.F("Both clubs play in {0}. Choose a club from another division.", error.Subject),
        Core.Competitions.ClubSwapRefusal.NoSeniorTeam => Loc.F("{0} has no senior team in a league.", error.Subject),
        Core.Competitions.ClubSwapRefusal.NoTable => Loc.F("{0} has no league table yet, so its clubs cannot be swapped.", error.Subject),
        Core.Competitions.ClubSwapRefusal.FixturesIncomplete => Loc.F("The fixture list of {0} is not complete yet.", error.Subject),
        Core.Competitions.ClubSwapRefusal.PointsAdjustment => Loc.F("{0} has a points adjustment and cannot be swapped.", error.Subject),
        _ => Loc.S("Choose two different clubs."),
    };

    internal static string Text(Exception error) => error switch
    {
        ClubSwapRefusedException ex => ClubSwapRefusal(ex),
        GameNotRunningException ex => Loc.S(ex.Message),
        SaveChangedException ex => Loc.S(ex.Message),
        UnsupportedBuildException => Loc.S("This game version is not supported"),
        PartialClauseWriteException => Loc.S("Some clause fields may have been saved. Reload before retrying."),
        GameNotReadyException => Loc.T("The game is loading a save or has no save loaded. Wait until it is in game, then press Load Game.",
            "FM đang tải save hoặc chưa có save. Chờ vào game rồi nhấn Load Game."),
        StaleObjectException { Message: "Manager appointment changed" } =>
            Loc.T("The manager changed after you opened this page. Reload staff and select the club again to review both names.",
                "Ghế HLV đã thay đổi sau khi mở trang. Tải lại nhân viên và chọn lại CLB để kiểm tra tên cả hai HLV."),
        InvalidOperationException { Message: "Manager position already occupied" } =>
            Loc.T("This club already has a manager. Select Only clubs without a manager, or move the incumbent to a vacant post first.",
                "CLB này đã có HLV trưởng. Bật bộ lọc chỉ CLB trống ghế hoặc chuyển HLV đương nhiệm sang một ghế trống trước."),
        InvalidOperationException { Message: "Position occupied" } =>
            Loc.T("This post is filled. Move the current holder first or choose a vacant team.",
                "Vị trí này đã có người. Chuyển người đương nhiệm trước hoặc chọn đội còn trống vị trí."),
        InvalidOperationException { Message: "Shared staff post" } =>
            Loc.T("This post is shared with another role. Choose a vacant post or separate the roles in FM first.",
                "Người giữ vị trí này đang kiêm nhiệm. Chọn vị trí còn trống hoặc tách chức vụ trong FM trước."),
        InvalidOperationException { Message: "Player controls post" } =>
            Loc.T("A human manager controls this team. Choose another team or resign in FM first.",
                "Đội này do người chơi quản lý. Hãy chọn đội khác hoặc từ chức trong FM trước."),
        InvalidOperationException { Message: "Club-wide role" } =>
            Loc.T("This role covers the club. Select First team or choose a squad coaching role.",
                "Chức vụ này phụ trách cả CLB. Chọn Đội một hoặc chọn chức vụ huấn luyện của từng đội."),
        InvalidOperationException { Message: "Choose another position" } =>
            Loc.T("Choose another role or team, or change the wage.", "Chọn chức vụ hoặc đội khác, hoặc thay đổi lương."),
        InvalidOperationException { Message: "Director slot unavailable" or "No staff squad" } =>
            Loc.T("This post could not be verified. Reload the save and select another club or send a bug report.",
                "Chưa xác minh được vị trí. Tải lại save rồi chọn CLB khác hoặc gửi báo lỗi."),
        InvalidOperationException { Message: "Manager slot unavailable" } =>
            Loc.T("This edition has no verified manager position. Use FM to appoint a manager.",
                "Chưa xác minh được vị trí HLV trưởng trên phiên bản này. Hãy bổ nhiệm trong FM."),
        InvalidOperationException { Message: "Not a first-team manager" } =>
            Loc.T("This move needs a verified first-team post at both clubs. Use FM's staff appointment for a youth or reserve manager.",
                "Cần xác minh ghế HLV trưởng đội một ở cả hai CLB. Với HLV đội trẻ hoặc dự bị, hãy dùng chức năng bổ nhiệm trong FM."),
        InvalidOperationException { Message: "Human managers and unusual staff objects cannot be moved" } =>
            Loc.T("Use the job centre in FM for a human manager. The staff mover handles computer-controlled staff.",
                "Với HLV người chơi, hãy dùng Trung tâm việc làm trong FM. Công cụ chuyển nhân viên áp dụng cho nhân sự do máy quản lý."),
        InvalidOperationException { Message: "Source club directly references this staff member" or "Source team directly references this staff member" } =>
            Loc.T("The old club still lists this person in another post. End that appointment in FM, then reload before moving.",
                "CLB cũ vẫn giữ người này ở một chức vụ khác. Hãy kết thúc chức vụ đó trong FM rồi tải lại trước khi chuyển."),
        InvalidOperationException { Message: "Cannot verify reserve team membership" } =>
            Loc.T("The player's squads disagree. Check the loan and move the player to the parent club's first team in FM when eligible, then reload.",
                "Thông tin đội thi đấu và hợp đồng chưa khớp. Kiểm tra hợp đồng mượn, đưa cầu thủ về đội một CLB chủ quản trong FM khi đủ điều kiện rồi tải lại."),
        InvalidOperationException { Message: "This loan's purchase terms have not been verified for a transfer" or "Transfers of loans with contract clauses have not been verified" or "A transfer to the borrowing club has not been verified" } =>
            Loc.T("A direct move could leave loan terms in place. Use the purchase option in FM if available, or end the loan in FM before retrying.",
                "Chuyển trực tiếp có thể để lại điều khoản mượn. Dùng quyền mua trong FM nếu có hoặc kết thúc hợp đồng mượn trong FM rồi thử lại."),
        StaleObjectException { Message: "The player is not uniquely present in both loan squads" or "Ambiguous loan squad membership" } =>
            Loc.T("The player is missing or listed twice in the loan squads. Recall the player in FM if allowed, then reload the editor.",
                "Cầu thủ bị thiếu hoặc xuất hiện trùng trong đội hình cho mượn. Gọi về trong FM nếu được phép rồi tải lại editor."),
        StaleObjectException { Message: "The current loan could not be verified" } =>
            Loc.T("No readable loan links these clubs. Check Contract in FM. If on loan, recall when eligible. Otherwise attach a bug report with the player ID.",
                "Không đọc được hợp đồng mượn giữa hai CLB. Kiểm tra mục Hợp đồng trong FM. Nếu đang cho mượn, gọi về khi được phép. Nếu không, gửi báo lỗi kèm ID cầu thủ."),
        StaleObjectException { Message: "The player's teams changed while planning" } =>
            Loc.T("The playing team and loan contract disagree. Check which squad the player is registered with.",
                "Đội đang thi đấu khác đội trên hợp đồng mượn. Hãy kiểm tra đội đăng ký cầu thủ."),
        InvalidOperationException { Message: "Staff contract or job is not supported" } =>
            Loc.T("This post is outside the supported departments. Use FM to end the current appointment, then use the free staff signing screen for an available role.",
                "Chức vụ hiện tại nằm ngoài các bộ phận được hỗ trợ. Nếu muốn đổi vai trò, hãy kết thúc bổ nhiệm trong FM rồi ký nhân viên tự do ở vị trí được hỗ trợ."),
        InvalidOperationException { Message: "Staff has no readable contract" } =>
            Loc.T("No standard staff contract was found. Check the job in FM. Use FM for board appointments or sign the person as free staff if unattached.",
                "Không tìm thấy hợp đồng nhân viên thông thường. Kiểm tra chức vụ trong FM. Với ban lãnh đạo, dùng chức năng của FM. Nếu đã rời CLB, hãy ký theo diện tự do."),
        InvalidOperationException { Message: "The game's offer list reached the supported limit" } =>
            Loc.T("The offer list is full. Continue in FM and retry when a slot is free.", "Danh sách đề nghị đã đầy. Bấm Continue trong FM và thử lại khi có chỗ trống."),
        InvalidOperationException { Message: "Missing player ID or birth date" } =>
            Loc.T("Missing player ID or birth date. Reload the save in the editor.", "Thiếu ID hoặc ngày sinh cầu thủ. Hãy tải lại save trong editor."),
        StaleObjectException { Message: "Age did not match review after writing" } =>
            Loc.T("Age verification failed. Stop editing and check History before saving in FM.", "Tuổi sau khi ghi khác bản xem trước. Dừng sửa và kiểm tra lịch sử trước khi lưu trong FM."),
        StaleObjectException ex when ex.Message.Contains("verification failed", StringComparison.Ordinal) =>
            Loc.S("The saved values did not match. Changes were rolled back. Reload and report this issue."),
        StaleObjectException { Message: "Edit history changed since review" } =>
            Loc.T("History changed. Review the changes again before undoing.", "Lịch sử đã thay đổi. Xem lại các thay đổi trước khi hoàn tác."),
        StaleObjectException => Loc.S("Game data changed. Reload before retrying."),
        MemoryAccessException => Loc.S("Couldn't access game data. Check that a save is loaded and retry."),
        AggregateException => Loc.S("The edit failed and could not be fully restored. Reload your backup save before continuing."),
        OverflowException or FormatException => Loc.S("Enter a valid number within the allowed range"),
        ArgumentOutOfRangeException => Loc.S("Value is outside the allowed range"),
        System.ComponentModel.Win32Exception ex => Loc.F("Windows error {0}: {1}", ex.NativeErrorCode, ex.Message),
        _ => Loc.VietnameseTable.ContainsKey(error.Message) ? Loc.S(error.Message)
            : Loc.IsVi ? Loc.S("The operation could not be completed. See the diagnostic log for details.") : error.Message
    };
}
