using Fm27Editor.Core.Diagnostics;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.App;

internal sealed partial class MassEditWindow
{
    int reviewId;
    static int nextReview;
    void Trace(string message) => FlightRecorder.Current?.Log("mass", $"review={reviewId} {message}");

    // Membership comes from the filter snapshot. Values come from the game, including earlier edits.
    internal static IReadOnlyList<T> RefreshTargets<T>(IReadOnlyList<T> snapshot, Func<T, ulong> address,
        Func<T, int?> id, Func<ulong, T?> reload, Func<IReadOnlyList<T>> loadAll) where T : class
    {
        var index = snapshot.Count > 1000 ? loadAll().DistinctBy(address).ToDictionary(address) : null;
        var result = new List<T>(snapshot.Count);
        foreach (var record in snapshot.DistinctBy(address))
        {
            var fresh = index == null ? reload(address(record)) : index.GetValueOrDefault(address(record));
            if (fresh is null || address(fresh) != address(record) || id(fresh) != id(record))
                throw new StaleObjectException("Target changed since selection");
            result.Add(fresh);
        }
        return result;
    }

    async Task ReviewAsync()
    {
        if (reviewing || choosingTargets) return;
        reviewing = true;
        apply.IsEnabled = false;
        scopeHost.IsEnabled = scopeBar.IsEnabled = clear.IsEnabled = choose.IsEnabled = false;
        reviewId = Interlocked.Increment(ref nextReview);
        try
        {
            CheckSession();
            SnapshotPlanInputs();
            var active = planFields.Where(f => f.ModeIndex != ModeNone).ToList();
            Trace($"scope={Scope} date={backend.Session.ReadGameDate():yyyy-MM-dd} playerMatch={planPlayerMatch} coachMatch={planCoachMatch} presetAll={planPresetAll} presetTu={planPresetTu}");
            foreach (var f in active) Trace($"input {f.Kind}/{f.Index} {f.Label} mode={(f.ModeIndex == ModeSet ? "set" : "delta")} value={f.Number} limits={f.Min}..{f.Max}");
            if ((planPlayerMatch && active.Any(f => f.Kind == Kind.PlayerQuality && (PlayerQuality)f.Index is PlayerQuality.CurrentAbility or PlayerQuality.PotentialAbility)) ||
                (planCoachMatch && active.Any(f => f.Kind == Kind.StaffField && (StaffMassField)f.Index is StaffMassField.CurrentAbility or StaffMassField.PotentialAbility)))
            {
                status.Text = Loc.T("Use Match CA to PA separately from CA or PA edits.", "Hãy dùng Match CA to PA riêng với chỉnh CA hoặc PA.");
                Trace("blocked: conflicting ability fields");
                return;
            }
            if (active.Any(f => f.ModeIndex is not (ModeSet or ModeChange)))
                throw new InvalidOperationException(Loc.T("Choose Set to or Change by.", "Chọn Đặt thành hoặc Thay đổi theo."));
            status.Text = Loc.T("Reading values for review…", "Đang đọc dữ liệu để kiểm tra…");
            var plans = await Task.Run(() =>
            {
                var result = new[] { PlayerPlan(), CoachPlan(), ClubPlan(), NationPlan() }.Where(p => p.Rows.Count > 0).ToList();
                if (result.Any(p => p.Rows.Any(r => r.Birth.HasValue)))
                    MassPlan.ResolveSharedBirths(result, PlayerAgeMassEdit.SharedBirthDates(
                        openedData?.Players ?? shownPlayers, openedData?.Staff ?? shownStaff, backend.Session.Profile));
                return result;
            });
            if (!IsVisible) return;
            CheckSession();
            foreach (var plan in plans)
            {
                Trace($"preview {plan.Scope} targets={plan.Targets} selected={plan.Selected} refused={plan.Rows.Count - plan.Selected}");
                foreach (var row in plan.Rows.Where(r => !r.CanApply).Take(5)) Trace($"refused {row.Name} {row.Field} {row.Note}");
            }
            if (plans.Count == 0)
            {
                status.Text = Loc.T("No changes. Check the target count, filters and field limits.", "Không có thay đổi. Kiểm tra số đối tượng, bộ lọc và giới hạn.");
                Trace("empty review");
                return;
            }
            status.Text = Loc.S("Review changes");
            var review = new MassEditReviewWindow(plans, WriteAsync, host);
            await review.ShowDialog(this);
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); Trace($"review failed {ex.GetType().Name}"); }
        finally
        {
            reviewing = false;
            scopeHost.IsEnabled = scopeBar.IsEnabled = clear.IsEnabled = choose.IsEnabled = true;
            apply.IsEnabled = backend.State.Status == ConnectionStatus.Connected && !backend.SaveChanged;
        }
    }

    async Task<int> WriteAsync(IReadOnlyList<MassPlan> plans, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        CheckSession();
        var selected = plans.SelectMany(plan => plan.Rows.Where(row => row.Include && row.CanApply)
            .Select(row => (plan.Scope, Row: row))).ToArray();
        int written = 0, done = 0, total = selected.Length;
        string scopes = string.Join(", ", plans.Select(p => p.Scope));
        var edits = backend.Edits;
        var before = edits.WriteCount;
        Trace($"apply {scopes} rows={total} excluded={plans.Sum(p => p.Rows.Count) - total}");
        progress?.Report((0, total));
        string outcome = "complete";
        int unchanged = 0;
        try
        {
            await Task.Run(() => edits.Execute("Mass edit", scopes, $"Mass edit: {scopes}", () =>
            {
                foreach (var (scope, row) in selected)
                {
                    ct.ThrowIfCancellationRequested();
                    CheckSession();
                    long old = edits.WriteCount;
                    if (done < 10 || done % 500 == 0) Trace($"row={done + 1} {scope} {row.Name} {row.Field} {row.Before} -> {row.After}");
                    using var context = Core.History.ChangeContext.Describe(new Core.History.ChangeLabel(
                        $"{scope} / {row.Name} / {row.Field}", Divisor: Math.Max(1, row.RatingScale), Parts: row.Parts,
                        Kind: row.Birth.HasValue ? Core.History.ChangeValueKind.Date :
                            row.RatingScale <= 1 ? Core.History.ChangeValueKind.Number :
                            scope == "Player" ? Core.History.ChangeValueKind.PlayerRating : Core.History.ChangeValueKind.StaffRating));
                    int count = row.Apply!();
                    if (old < 0 || edits.WriteCount > old) written += count;
                    else unchanged++;
                    row.Include = false;
                    done++;
                    if (done % 200 == 0) progress?.Report((done, total));
                }
            }), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { outcome = "cancelled"; }
        catch (Exception ex)
        {
            outcome = "failed";
            if (done < total)
            {
                var row = selected[done].Row;
                Trace($"failed row={done + 1} {row.Name} {row.Field} {row.Before} -> {row.After} {ex.GetType().Name}");
            }
            throw;
        }
        finally
        {
            Trace($"{outcome} completed={done}/{total} changed={written} unchanged={unchanged} journalWrites={edits.WriteCount - before}");
            status.Text = $"{done:N0}/{total:N0} · " + (outcome == "complete"
                ? Loc.T($"Changed {written:N0} · unchanged {unchanged:N0}. Check History.", $"Đã đổi {written:N0} · không đổi {unchanged:N0}. Xem lịch sử.")
                : Loc.T("Stopped. Check History before retrying.", "Đã dừng. Kiểm tra lịch sử trước khi thử lại."));
            progress?.Report((done, total));
            if (!backend.SaveChanged && backend.State.Status == ConnectionStatus.Connected && ReferenceEquals(openedSession, backend.Session))
                foreach (var scope in plans.Select(p => p.Scope).Concat(selected.Any(x => x.Row.SharedBirth)
                    ? new[] { "Player", "Coach" } : Array.Empty<string>()).Distinct())
                    try { await host.MassEditReloadAsync(scope); }
                    catch (Exception ex) { status.Text += " " + UserMessage.For(ex); }
        }
        return written;
    }
}
