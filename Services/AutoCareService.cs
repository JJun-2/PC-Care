using PcCare.Core;

namespace PcCare.Services;

/// <summary>
/// 자동 관리 스케줄러 (30초마다 한 번 깨어나서 할 일만 하고 다시 쉼)
/// - 주기적 메모리 정리 / 메모리 부족 시 즉시 정리
/// - 주 1회 임시 파일 정리
/// - 광고 설정 다시 적용 (Windows 업데이트가 되돌리는 경우)
/// - 사용자가 직접 바꾼 설정 감지 → 잠금
/// - 예약 백업, 디스크 부족 알림, 설정 점검 알림
/// </summary>
public sealed class AutoCareService
{
    readonly AppHost H;
    System.Threading.Timer _timer;
    int _busy;
    DateTime _lastIntervalClean = DateTime.Now, _lastThresholdClean = DateTime.MinValue;
    DateTime _lastUserCheck = DateTime.MinValue, _lastDiskAlert = DateTime.MinValue, _lastPeriodicScan = DateTime.Now;
    int _highCount;
    int _lastPreCleanHour = -1;
    public DateTime NextClean => _lastIntervalClean.AddMinutes(H.S.AutoCleanIntervalMin);
    /// <summary>게임 중(설정) 또는 작업 모드 중에는 정리·백업을 쉼. 작업 모드에서도 메모리가 아주 부족하면 쉬는 프로그램만 정리</summary>
    public bool Paused => (H.Game.Boosted && H.S.Game.PauseAutoCare) || H.Work.Active;

    public AutoCareService(AppHost h) => H = h;

    public void Start() => _timer = new System.Threading.Timer(_ => Tick(), null, 20_000, 30_000);
    public void Stop() { _timer?.Dispose(); _timer = null; }

    public string Status
    {
        get
        {
            if (!H.S.AutoCleanEnabled) return "꺼짐";
            if (Paused) return "게임 중 일시 정지";
            return H.S.NotifyOnly ? "알림만" : $"켜짐 (다음 {NextClean:HH:mm}, {H.S.RamThresholdPercent}% 넘으면 즉시)";
        }
    }

    async void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var s = H.S;
            var now = DateTime.Now;

            // 1) 메모리
            bool workOnly = H.Work.Active && !H.Game.Boosted; // 작업 모드: 정해진 시간 정리는 쉬고, 메모리가 넘칠 때만
            if (s.AutoCleanEnabled && (!Paused || workOnly))
            {
                var load = SysInfo.Memory().load;
                _highCount = load >= s.RamThresholdPercent ? _highCount + 1 : 0;
                bool threshold = _highCount >= 2 && (now - _lastThresholdClean).TotalMinutes >= 5; // 1분 이상 지속
                bool interval = now >= NextClean && load >= 60 && !workOnly; // 메모리가 넉넉하면 비울 필요 없음 (오히려 느려짐)
                if (now >= NextClean && !interval && !workOnly) _lastIntervalClean = now;
                // 사용 기록으로 배운 "메모리가 자주 부족한 시간대"가 시작되면 미리 정리
                if (s.LearnPreClean && s.PreCleanHours.Contains(now.Hour) && now.Minute < 3 && _lastPreCleanHour != now.Hour)
                {
                    _lastPreCleanHour = now.Hour;
                    interval = true;
                    Log.Info($"학습한 시간대({now.Hour}시) 미리 정리");
                }
                if (threshold || interval)
                {
                    if (s.NotifyOnly)
                    {
                        if (threshold) H.Notify("메모리 부족", $"메모리 사용률 {load}% - 정리가 필요합니다", true);
                    }
                    else
                    {
                        var r = workOnly ? await H.Memory.LightCleanAsync() : await H.Memory.CleanAsync(deep: threshold && SysInfo.IsAdmin, auto: true);
                        if (threshold) H.Notify("메모리 자동 정리", r);
                    }
                    if (threshold) _lastThresholdClean = now;
                    _lastIntervalClean = now;
                    _highCount = 0;
                }
            }

            // 2) 주 1회 임시 파일 정리
            if (s.AutoJunkWeekly && !Paused && !s.NotifyOnly && (now - s.LastJunkClean).TotalDays >= 7)
            {
                string r;
                using (var task = H.BeginTask("용량 자동 정리")) { r = await H.Disk.QuickCleanAsync(auto: true); task.Result = r; }
                H.Notify("용량 자동 정리", r);
            }

            // 3) 사용자 변경 감지 + 광고 재적용 (10분마다)
            if ((now - _lastUserCheck).TotalMinutes >= 10)
            {
                _lastUserCheck = now;
                var changed = H.Tweaks.CheckUserChanges();
                if (changed.Count > 0)
                    H.Notify("내 설정 유지", $"직접 바꾼 설정은 앞으로 건드리지 않습니다: {string.Join(", ", changed)}");
                if (s.AdChoice == "block" && (now - s.LastAdReapply).TotalHours >= 6)
                {
                    int n = H.Tweaks.ApplyAds();
                    s.LastAdReapply = now; H.Save();
                    if (n > 0) Log.Act($"Windows 가 다시 켠 광고 설정 {n}개를 다시 껐습니다");
                }
            }

            // 4) 예약 백업
            var b = s.Backup;
            if (b.Scheduled && !Paused && !H.Backup.Running && (now - b.LastBackup).TotalHours >= b.IntervalHours)
            {
                H.Notify("예약 백업", "백업을 시작합니다");
                var r = await H.Backup.RunAsync();
                H.Notify("예약 백업", r, r.Contains("실패"));
            }

            // 5) 디스크 부족 알림 (하루 한 번)
            if (s.LowDiskAlert && (now - _lastDiskAlert).TotalHours >= 24)
            {
                var d = SysInfo.SysDrive;
                if (d is { IsReady: true } && 100.0 * d.AvailableFreeSpace / d.TotalSize < s.LowDiskPercent)
                {
                    _lastDiskAlert = now;
                    H.Notify("디스크 공간 부족", $"{d.Name} 남은 공간 {SysInfo.Gb(d.AvailableFreeSpace)}. 눌러서 정리하세요.", true, "disk");
                }
            }

            // 6) 설정 점검 알림 (6시간마다 가벼운 검사)
            if (s.PeriodicCheck && !Paused && (now - _lastPeriodicScan).TotalHours >= s.PeriodicCheckHours)
            {
                _lastPeriodicScan = now;
                var issues = await H.Diag.ScanAsync(light: true);
                int warn = issues.Count(i => i.Sev >= Severity.Warning);
                if (warn > 0) H.Notify("PC 점검", $"확인이 필요한 항목 {warn}개가 있습니다. 눌러서 확인하세요.", true, "diagnose");
            }
            H.RaiseStatus();
        }
        catch (Exception ex) { Log.Error("자동 관리", ex); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }
}
