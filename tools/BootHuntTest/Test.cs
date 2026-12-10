using System.Text.Json;
using PcCare.Core; using PcCare.Services;
static class T {
  static int fails = 0;
  static void Check(string what, bool ok, string extra = "") { Console.WriteLine($"  {(ok ? "통과" : "실패")}  {what}{(ok || extra == "" ? "" : "  → " + extra)}"); if (!ok) fails++; }

  // 스크린샷과 같은 상태를 파일로 만들어 둠: 후보 41개를 모두 끈 상태(1단계 시험 중), 재시작 전
  static (AppHost h, BootHunt b, List<HuntItem> items) Setup(string dir) {
    Environment.SetEnvironmentVariable("HUNT_DATA", dir); Directory.CreateDirectory(dir); Shell.Calls.Clear(); Shell.FailArgs.Clear();
    var h = new AppHost(); var items = new List<HuntItem>();
    foreach (var n in new[] { "StartApp1", "StartApp2", "StartApp3", "SecTray", "StartApp4" }) {
      items.Add(new HuntItem { Kind = "run", Id = n, Name = n, Location = "사용자 레지스트리", Risk = n == "StartApp4" ? 1 : 2 });
      h.Startup.Entries.Add(new StartupEntry { Name = n, Location = "사용자 레지스트리", Command = "x", Enabled = false }); }
    items.Add(new HuntItem { Kind = "svc", Id = "SecAntiSvc", Name = "보안 서비스 A", Orig = "auto", Protected = true, Risk = 2 });
    items.Add(new HuntItem { Kind = "svc", Id = "SecSvcB", Name = "보안 서비스 B", Orig = "auto", Protected = true, Risk = 2 });
    items.Add(new HuntItem { Kind = "svc", Id = "SampleSvc1", Name = "Sample Service 1", Orig = "delayed-auto", Risk = 1 });
    items.Add(new HuntItem { Kind = "svc", Id = "SampleSvc2", Name = "Sample Service 2", Orig = "auto", Risk = 1 });
    items.Add(new HuntItem { Kind = "task", Id = "\\SampleTask", Name = "SampleTask", Risk = 1 });
    items.Add(new HuntItem { Kind = "pccare", Id = "self", Name = "PC Care 자동 기능", Risk = 1 });
    for (int i = 0; i < 30; i++) items.Add(new HuntItem { Kind = "svc", Id = "svc" + i, Name = "서비스" + i, Orig = "auto", Risk = 0 });
    var st = new HuntState { Active = true, Phase = "clean", All = items, Started = DateTime.Now, TestBoot = null };
    File.WriteAllText(Path.Combine(dir, "boothunt.json"), JsonSerializer.Serialize(st));
    return (h, null, items); }

  static bool IsOn(BootHunt b, HuntItem i) { var st = b.StatusOf(i); return st == "괜찮음 (켬)" || st == "시험 중 (켬)" || st == "켜져 있음"; }
  static string LastCfg(string svc) { var c = Shell.Calls.LastOrDefault(x => x.StartsWith("sc.exe config \"" + svc + "\"") || x.StartsWith("config \"" + svc + "\"")); if (c == null) return "(없음)"; var k = c.IndexOf("start= "); return c[(k + 7)..]; }
  // 가짜 PC: 켜진 범인이 하나라도 있으면 그 시험 부팅은 멈춤. 후보 41개를 모두 끈 상태(1단계)에서 시작
  static (int reboots, int guard) Auto(string root, string name, string[] bad, out BootHunt bOut, out AppHost hOut)
  { var (h, _, _) = Setup(Path.Combine(root, name)); var b = Load(h); hOut = h; bOut = b; b.State.Auto = true; var badSet = bad.ToHashSet(); int guard = 0;
    foreach (var e in h.Startup.Entries) e.Enabled = true; // 시작 프로그램은 원래 켜져 있던 것
    while (b.State.Active && guard++ < 80) {
      b.State.TestBoot = DateTime.Now;
      bool froze = b.State.All.Any(i => badSet.Contains(BootHunt.Key(i)) && IsOn(b, i) && !(i.Kind == "run" && false));
      // 시작 프로그램은 실제 켜짐 여부로 판단 (가짜 레지스트리)
      b.DecideAsync(froze).GetAwaiter().GetResult(); }
    return (Shell.Calls.Count(c => c.StartsWith("shutdown.exe /r /t")), guard); }
  static BootHunt Load(AppHost h) => new BootHunt(h);

  static int Main() {
    var root = Path.Combine(Path.GetTempPath(), "hunt-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
    // 이 시험 장치는 실제 BootHunt.cs 를 가져다 씀. 아래 시나리오 A 가 이번 사용자 신고와 똑같은 동작.
    Console.WriteLine("시나리오 A: 1단계(모두 끈 상태)에서 시작 프로그램 3개를 체크하고 '체크한 것 켜기'");
    { var (h, _, items) = Setup(Path.Combine(root, "a")); var b = Load(h);
      Check("시작 상태: 모두 '꺼 둠 (시험)'", items.Where(i => !i.Protected).All(i => b.StatusOf(b.State.All.First(x => BootHunt.Key(x) == BootHunt.Key(i))) == "꺼 둠 (시험)"));
      var keys = new[] { "run:StartApp1", "run:StartApp2", "run:StartApp3" };
      var msg = b.ManualAsync(keys, false).GetAwaiter().GetResult();
      Console.WriteLine("  화면 메시지: " + msg);
      string S(string k) => b.StatusOf(b.State.All.First(x => BootHunt.Key(x) == k));
      Check("StartApp1 → '켜져 있음'", S("run:StartApp1") == "켜져 있음", S("run:StartApp1"));
      Check("StartApp2 → '켜져 있음'", S("run:StartApp2") == "켜져 있음", S("run:StartApp2"));
      Check("StartApp3 → '켜져 있음'", S("run:StartApp3") == "켜져 있음", S("run:StartApp3"));
      Check("체크 안 한 SecTray 는 그대로 꺼 둠", S("run:SecTray") == "꺼 둠 (직접)", S("run:SecTray"));
      Check("체크 안 한 서비스·예약 작업도 꺼 둔 채", S("svc:SampleSvc1") == "꺼 둠 (직접)" && S("task:\\SampleTask") == "꺼 둠 (직접)" && S("pccare:self") == "꺼 둠 (직접)");
      Check("자체 보호 항목은 그대로 표시", S("svc:SecAntiSvc") == "끌 수 없음 (자체 보호)");
      Check("실제로 Windows 시작 프로그램 3개가 켜짐", h.Startup.Entries.Where(e => keys.Select(k => k[4..]).Contains(e.Name)).All(e => e.Enabled));
      Check("체크 안 한 시작 프로그램은 꺼진 채", !h.Startup.Entries.First(e => e.Name == "SecTray").Enabled && !h.Startup.Entries.First(e => e.Name == "StartApp4").Enabled);
      Check("메시지가 '3개를 켰습니다'", msg.Contains("3개를 켰습니다"), msg);
      Check("상태 줄 Summary 가 직접 고른 모드로 바뀜", b.Summary().StartsWith("직접 고른 모드:"), b.Summary());
      Console.WriteLine("  상태 줄: " + b.Summary());
      var b2 = Load(h);   // 프로그램을 껐다 켠 것처럼 파일에서 다시 읽기
      Check("껐다 켜도(파일 저장) 켠 항목은 '켜져 있음' 유지", b2.StatusOf(b2.State.All.First(x => BootHunt.Key(x) == "run:StartApp2")) == "켜져 있음");
      // 이어서: 하나를 다시 끄고, 서비스 하나를 켜 봄
      var m2 = b.ManualAsync(new[] { "run:StartApp2" }, true).GetAwaiter().GetResult();
      Check("'체크한 것 끄기' → StartApp2 '꺼 둠 (직접)'", S("run:StartApp2") == "꺼 둠 (직접)", S("run:StartApp2"));
      var m3 = b.ManualAsync(new[] { "svc:SampleSvc1", "svc:SampleSvc2" }, false).GetAwaiter().GetResult();
      Check("서비스 켜기 → '켜져 있음' + sc config/start 실행", S("svc:SampleSvc1") == "켜져 있음" && Shell.Calls.Any(c => c.Contains("config \"SampleSvc1\" start= delayed-auto")) && Shell.Calls.Any(c => c.Contains("start \"SampleSvc1\"")), string.Join(" | ", Shell.Calls.TakeLast(4)));
      Check("서비스 끄기 → sc stop 도 즉시 실행", b.ManualAsync(new[] { "svc:SampleSvc1" }, true).GetAwaiter().GetResult() != null && Shell.Calls.Any(c => c.Contains("stop \"SampleSvc1\"")));
    }
    Console.WriteLine("시나리오 B: 켜려는 시작 프로그램이 지워진 경우 (실패는 숨기지 않고 알림)");
    { var (h, _, _) = Setup(Path.Combine(root, "b")); h.Startup.Entries.RemoveAll(e => e.Name == "StartApp2"); var b = Load(h);
      var msg = b.ManualAsync(new[] { "run:StartApp2", "run:StartApp1" }, false).GetAwaiter().GetResult(); Console.WriteLine("  화면 메시지: " + msg);
      Check("실패한 StartApp2 는 꺼 둔 채로 두고 이유를 알림", b.StatusOf(b.State.All.First(x => x.Id == "StartApp2")) == "꺼 둠 (직접)" && msg.Contains("켜지 못한 것 1개") && msg.Contains("StartApp2"), msg);
      Check("성공한 StartApp1 는 켜짐", b.StatusOf(b.State.All.First(x => x.Id == "StartApp1")) == "켜져 있음"); }
    Console.WriteLine("시나리오 C: '범인만 꺼 두고 끝내기'를 범인 없이 누름");
    { var (h, _, _) = Setup(Path.Combine(root, "c")); var b = Load(h);
      var msg = b.StopAsync(true).GetAwaiter().GetResult(); Console.WriteLine("  화면 메시지: " + msg);
      Check("아무것도 바꾸지 않고 안내", msg.Contains("아직 범인을 찾지 못했") && b.State.Active && !Shell.Calls.Any(), msg); }
    Console.WriteLine("시나리오 D: 진행 중이 아닐 때 '모두 끄고 직접 켜 보기' → 체크한 것만 켜기 → 모두 켜면 끝");
    { var dir = Path.Combine(root, "d"); Directory.CreateDirectory(dir); Environment.SetEnvironmentVariable("HUNT_DATA", dir); Shell.Calls.Clear();
      var h = new AppHost(); foreach (var n in new[] { "AAA", "BBB" }) h.Startup.Entries.Add(new StartupEntry { Name = n, Location = "사용자 레지스트리", Enabled = true });
      var st = new HuntState { All = new() { new HuntItem { Kind = "run", Id = "AAA", Name = "AAA", Location = "사용자 레지스트리" }, new HuntItem { Kind = "run", Id = "BBB", Name = "BBB", Location = "사용자 레지스트리" } } };
      File.WriteAllText(Path.Combine(dir, "boothunt.json"), JsonSerializer.Serialize(st)); var b = Load(h);
      b.ManualAsync(b.State.All.Select(BootHunt.Key), true).GetAwaiter().GetResult();
      Check("모두 끔 → 둘 다 '꺼 둠 (직접)'", b.State.All.All(i => b.StatusOf(i) == "꺼 둠 (직접)") && h.Startup.Entries.All(e => !e.Enabled));
      b.ManualAsync(new[] { "run:AAA" }, false).GetAwaiter().GetResult();
      Check("AAA 만 켬 → AAA '켜져 있음', BBB '꺼 둠'", b.StatusOf(b.State.All[0]) == "켜져 있음" && b.StatusOf(b.State.All[1]) == "꺼 둠 (직접)");
      b.ManualAsync(new[] { "run:BBB" }, false).GetAwaiter().GetResult();
      Check("전부 켜면 범인 찾기가 끝남(진행 중 아님)", !b.State.Active && b.State.All.All(i => b.StatusOf(i) == "켜져 있음")); }
    Console.WriteLine("시나리오 E: 관리자가 아니면 (켜기 거절은 이유를 알림)");
    { var (h, _, _) = Setup(Path.Combine(root, "e")); var b = Load(h); SysInfo.IsAdmin = false;
      var msg = b.ManualAsync(new[] { "run:StartApp2" }, false).GetAwaiter().GetResult(); SysInfo.IsAdmin = true;
      Check("'관리자 권한이 필요합니다' 안내", msg.Contains("관리자 권한")); }
    // ---- 완전 자동 모드: 가짜 PC 가 '범인이 켜져 있으면 멈춘다'는 규칙으로 동작
    Console.WriteLine("시나리오 F: 완전 자동 — 범인 1개 (svc17), 후보 41개");
    { var r = Auto(root, "f", new[] { "svc:svc17" }, out var b, out var h);
      Check("범인이 svc17 하나로 확정", b.State.Culprits.SequenceEqual(new[] { "svc:svc17" }), string.Join(",", b.State.Culprits));
      Check("끝나면 진행 중 아님 + 결론 문구", !b.State.Active && b.State.Conclusion.Contains("범인을 찾았습니다"), b.State.Conclusion);
      Check("범인만 꺼 두고(disabled) 나머지 서비스는 원래대로(auto)", LastCfg("svc17") == "disabled" && Enumerable.Range(0, 30).Where(n => n != 17).All(n => LastCfg("svc" + n) == "auto") && LastCfg("SampleSvc1") == "delayed-auto");
      Check("시험 때마다 shutdown /r 로 자동 재시작 예약", r.reboots >= 4 && Shell.Calls.Count(c => c.StartsWith("shutdown.exe /r /t")) == r.reboots, r.reboots.ToString());
      Check("재시작 횟수가 후보 41개에 비해 적음 (20번 이하)", r.reboots <= 20, r.reboots.ToString());
      Console.WriteLine($"  자동 재시작 {r.reboots}번 · 결론: {b.State.Conclusion}"); }
    Console.WriteLine("시나리오 G: 완전 자동 — 범인 2개 (의심 낮은 svc3 + 의심 높은 SecTray), 하나 찾아도 끝까지");
    { var r = Auto(root, "g", new[] { "svc:svc3", "run:SecTray" }, out var b, out var h);
      Check("범인 2개 모두 찾음", b.State.Culprits.OrderBy(x => x).SequenceEqual(new[] { "run:SecTray", "svc:svc3" }), string.Join(",", b.State.Culprits));
      Check("두 범인만 꺼진 채", !h.Startup.Entries.First(e => e.Name == "SecTray").Enabled && h.Startup.Entries.Where(e => e.Name != "SecTray").All(e => e.Enabled) && LastCfg("svc3") == "disabled" && LastCfg("svc4") == "auto");
      Console.WriteLine($"  자동 재시작 {r.reboots}번"); }
    Console.WriteLine("시나리오 H: 완전 자동 — 켜도 멈추지 않음 (범인 없음)");
    { var r = Auto(root, "h", new string[0], out var b, out var h);
      Check("범인 없음 결론 + 모두 원래대로", !b.State.Active && b.State.Culprits.Count == 0 && b.State.Conclusion.Contains("멈춤이 다시 나오지 않음") && h.Startup.Entries.All(e => e.Enabled) && Enumerable.Range(0, 30).All(n => LastCfg("svc" + n) == "auto"), b.State.Conclusion);
      Console.WriteLine($"  자동 재시작 {r.reboots}번"); }
    Console.WriteLine("시나리오 I: 완전 자동 — 모두 끈 상태에서도 멈춤 (프로그램 탓 아님)");
    { var (h, _, _) = Setup(Path.Combine(root, "i")); var b = Load(h); b.State.Auto = true; b.State.TestBoot = DateTime.Now;
      b.DecideAsync(true).GetAwaiter().GetResult();
      Check("프로그램 탓 아님 결론 + 끝남 + 재시작 예약 없음", !b.State.Active && b.State.Conclusion.Contains("프로그램 탓이 아닙니다") || b.State.Conclusion.Contains("스스로 꺼지지 않는"), b.State.Conclusion);
      Check("자동 재시작 예약 안 함", !Shell.Calls.Any(c => c.StartsWith("shutdown.exe /r"))); }
    Console.WriteLine("시나리오 K: 완전 자동 시작 버튼 (모두 끄고 → 자동 실행 등록 → 90초 뒤 재시작 예약)");
    { var dir = Path.Combine(root, "k"); Directory.CreateDirectory(dir); Environment.SetEnvironmentVariable("HUNT_DATA", dir); Shell.Calls.Clear();
      var h = new AppHost(); foreach (var n in new[] { "AAA", "BBB" }) h.Startup.Entries.Add(new StartupEntry { Name = n, Location = "사용자 레지스트리", Enabled = true }); var b = Load(h);
      var msg = b.StartAsync(null, true, 10).GetAwaiter().GetResult(); Console.WriteLine("  화면 메시지: " + msg);
      Check("모두 끔 + 1단계 + 자동 켜짐 + 시험 시간 10분", b.State.Phase == "clean" && b.State.Auto && b.State.PassMin == 10 && h.Startup.Entries.All(e => !e.Enabled));
      Check("관리자 자동 실행 등록", h.AutoStart.Enabled == 1 && h.S.AutoStart && h.S.AutoStartElevated);
      Check("복원 지점 뒤 90초 재시작 예약", Shell.Calls.Any(c => c.StartsWith("shutdown.exe /r /t 90")) && b.State.RebootAt != null);
      Check("안내문이 10분 기준", msg.Contains("10분"), msg); }
    Console.WriteLine("시나리오 J: 자동 재시작 취소 / 한도");
    { var (h, _, _) = Setup(Path.Combine(root, "j")); var b = Load(h); b.State.Auto = true; b.State.TestBoot = DateTime.Now;
      b.DecideAsync(false).GetAwaiter().GetResult();
      Check("통과 뒤 재시작이 예약됨", b.State.RebootAt != null && Shell.Calls.Any(c => c.StartsWith("shutdown.exe /r /t 120")) && b.Summary().Contains("초 뒤 자동 재시작"), b.Summary());
      var m = b.CancelRebootAsync().GetAwaiter().GetResult(); Console.WriteLine("  화면 메시지: " + m);
      Check("취소하면 shutdown /a, 예약 비움, 자동 끔, 상태는 유지", Shell.Calls.Contains("shutdown.exe /a") && b.State.RebootAt == null && !b.State.Auto && b.State.Active && b.State.Phase == "auto");
      b.State.Auto = true; b.State.Rounds = 40; Shell.Calls.Clear(); b.State.TestBoot = DateTime.Now;
      b.DecideAsync(false).GetAwaiter().GetResult();
      Check("40번 한도에 이르면 자동 재시작 안 하고 멈춤", !Shell.Calls.Any(c => c.StartsWith("shutdown.exe /r")) && !b.State.Auto, string.Join("|", Shell.Calls.Take(3)));
      b.StopAsync(false).GetAwaiter().GetResult();
      Check("그만두기 → 모두 원래대로, 자동 끔", !b.State.Active && !b.State.Auto); }
    Console.WriteLine(fails == 0 ? "\n=== 모든 시험 통과 ===" : $"\n=== 실패 {fails}건 ===");
    try { Directory.Delete(root, true); } catch { }
    return fails == 0 ? 0 : 1;
  }
}
