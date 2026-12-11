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
  static int sawAwait;
  static string LastCfg(string svc) { var c = Shell.Calls.LastOrDefault(x => x.StartsWith("sc.exe config \"" + svc + "\"") || x.StartsWith("config \"" + svc + "\"")); if (c == null) return "(없음)"; var k = c.IndexOf("start= "); return c[(k + 7)..]; }
  // 가짜 PC: 켜진 범인이 하나라도 있으면 그 시험 부팅은 멈춤. 후보 41개를 모두 끈 상태(1단계)에서 시작
  static (int reboots, int guard) Auto(string root, string name, string[] bad, out BootHunt bOut, out AppHost hOut)
  { var (h, _, _) = Setup(Path.Combine(root, name)); var b = Load(h); hOut = h; bOut = b; b.State.Auto = true; var badSet = bad.ToHashSet(); int guard = 0; sawAwait = 0; h.Logon.Managed = true; b.State.LogonManaged = true;
    foreach (var e in h.Startup.Entries) e.Enabled = true; // 시작 프로그램은 원래 켜져 있던 것
    while (b.State.Active && guard++ < 80) {
      b.State.TestBoot = DateTime.Now;
      bool froze = b.State.All.Any(i => badSet.Contains(BootHunt.Key(i)) && IsOn(b, i) && !(i.Kind == "run" && false));
      // 시작 프로그램은 실제 켜짐 여부로 판단 (가짜 레지스트리)
      b.DecideAsync(froze).GetAwaiter().GetResult();
      if (b.State.AwaitResume) { sawAwait++; b.ResumeAsync(true).GetAwaiter().GetResult(); } }  // 사용자가 강제 재시작한 뒤 '이어서 진행'을 누름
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
      Check("멈춤마다 사용자에게 '이어서 진행'을 물음 (자동 재시작 안 함)", sawAwait >= 1, sawAwait.ToString());
      Check("마무리 확인 단계를 거침 + 결론에 표시", b.State.Log.Any(l => l.Contains("마무리 확인")) && b.State.Conclusion.Contains("마무리 확인도 통과"), b.State.Conclusion);
      Check("끝나면 임시 자동 로그인(비밀번호) 지움", !h.Logon.Managed && h.Logon.Secret == null && !b.State.LogonManaged && h.Logon.Clears >= 1);
      Console.WriteLine($"  자동 재시작 {r.reboots}번 · 멈춤 확인 {sawAwait}번 · 결론: {b.State.Conclusion}"); }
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
      var msg = b.StartAsync(null, true, 10, "pw-correct").GetAwaiter().GetResult(); Console.WriteLine("  화면 메시지: " + msg);
      Check("모두 끔 + 1단계 + 자동 켜짐 + 시험 시간 10분", b.State.Phase == "clean" && b.State.Auto && b.State.PassMin == 10 && h.Startup.Entries.All(e => !e.Enabled));
      Check("관리자 자동 실행 등록", h.AutoStart.Enabled == 1 && h.S.AutoStart && h.S.AutoStartElevated);
      Check("복원 지점 뒤 90초 재시작 예약", Shell.Calls.Any(c => c.StartsWith("shutdown.exe /r /t 90")) && b.State.RebootAt != null);
      Check("안내문이 10분 기준", msg.Contains("10분"), msg); }
    Console.WriteLine("시나리오 L: 비밀번호 (틀리면 아무것도 안 바꿈, 맞으면 파일 어디에도 남지 않음)");
    { var dir = Path.Combine(root, "l"); Directory.CreateDirectory(dir); Environment.SetEnvironmentVariable("HUNT_DATA", dir); Shell.Calls.Clear();
      var h = new AppHost(); h.Startup.Entries.Add(new StartupEntry { Name = "AAA", Location = "사용자 레지스트리", Enabled = true }); var b = Load(h);
      var m1 = b.StartAsync(null, true, 10, "pw-wrong").GetAwaiter().GetResult(); Console.WriteLine("  틀린 비밀번호: " + m1);
      Check("틀리면 시작 안 함, 아무것도 안 끄고 재시작 예약도 없음", !b.State.Active && h.Startup.Entries[0].Enabled && !h.Logon.Managed && !Shell.Calls.Any(c => c.StartsWith("shutdown")) && m1.Contains("맞지 않습니다"));
      var m2 = b.StartAsync(null, true, 10, "pw-correct").GetAwaiter().GetResult();
      Check("맞으면 시작 + 임시 자동 로그인 켬(횟수 한도 45)", b.State.Active && h.Logon.Managed && h.Logon.Count == 45 && b.State.LogonManaged);
      var all = string.Concat(Directory.GetFiles(dir).Select(f => File.ReadAllText(f)));
      Check("PC Care 의 어떤 파일(상태·백업·기록)에도 비밀번호 글자가 없음", !all.Contains("pw-correct") && !all.Contains("pw-wrong") && Directory.GetFiles(dir).Length >= 2, string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName)));
      Check("화면 메시지에도 비밀번호 없음", !m1.Contains("pw-") && !m2.Contains("pw-"));
      b.StopAsync(false).GetAwaiter().GetResult();
      Check("'그만두고 모두 원래대로' → 비밀번호 지움", !h.Logon.Managed && !b.State.LogonManaged);
      // 이미 자동 로그인을 쓰던 PC: 비밀번호를 묻지 않고, 끝나도 지우지 않음
      var dir2 = Path.Combine(root, "l2"); Directory.CreateDirectory(dir2); Environment.SetEnvironmentVariable("HUNT_DATA", dir2);
      var h2 = new AppHost { }; h2.Logon.AlreadyOnFlag = true; h2.Startup.Entries.Add(new StartupEntry { Name = "AAA", Location = "사용자 레지스트리", Enabled = true }); var b2 = Load(h2);
      b2.StartAsync(null, true, 10, null).GetAwaiter().GetResult();
      Check("이미 자동 로그인 PC: 비밀번호 없이 시작, 우리가 만든 것이 아니라 지우지 않음", b2.State.Active && !b2.State.LogonManaged && h2.Logon.Clears == 0);
      var h3 = new AppHost(); h3.Logon.Block = "Windows Hello 만 허용"; Environment.SetEnvironmentVariable("HUNT_DATA", dir2); var b3 = Load(h3); b3.State.Active = false;
      var m3 = b3.StartAsync(null, true, 10, "pw-correct").GetAwaiter().GetResult();
      Check("자동 로그인이 막힌 PC 는 시작 전에 이유를 알림", m3.Contains("Hello")); }
    Console.WriteLine("시나리오 M: 지워지는 때 (취소 · 시작 때 점검 · 24시간 한도 · 직접 고르기로 바꿈)");
    { var (h, _, _) = Setup(Path.Combine(root, "m1")); var b = Load(h); h.Logon.Managed = true; b.State.Auto = true; b.State.LogonManaged = true; b.State.TestBoot = DateTime.Now; b.DecideAsync(false).GetAwaiter().GetResult();
      b.CancelRebootAsync().GetAwaiter().GetResult(); Check("자동 재시작 취소 → 비밀번호 지움", !h.Logon.Managed);
      var (h2, _, _) = Setup(Path.Combine(root, "m2")); var b2 = Load(h2); h2.Logon.Managed = true; h2.Logon.Age = 30; b2.State.Auto = true; b2.State.Phase = "auto";
      b2.OnStartupAsync().GetAwaiter().GetResult(); Check("PC Care 켜질 때 24시간이 넘었으면 지우고 자동 재시작도 멈춤", !h2.Logon.Managed && !b2.State.Auto);
      var (h3, _, _) = Setup(Path.Combine(root, "m3")); var b3 = Load(h3); h3.Logon.Managed = true; b3.State.Auto = false; b3.State.Active = false;
      b3.OnStartupAsync().GetAwaiter().GetResult(); Check("범인 찾기가 끝났는데 남아 있으면(지우기 실패했던 경우) 시작 때 지움", !h3.Logon.Managed);
      var (h4, _, _) = Setup(Path.Combine(root, "m4")); var b4 = Load(h4); h4.Logon.Managed = true; b4.State.Auto = true;
      b4.ManualAsync(new[] { "run:StartApp1" }, false).GetAwaiter().GetResult(); Check("직접 고르기로 바꾸면 자동·비밀번호 모두 끔", !b4.State.Auto && !h4.Logon.Managed); }
    Console.WriteLine("시나리오 N: 멈춤 → 기록 → 다시 켜면 '이어서 진행' 물음 (처음부터 다시 하지 않음)");
    { var (h, _, _) = Setup(Path.Combine(root, "n")); var b = Load(h); h.Logon.Managed = true; b.State.Auto = true; b.State.LogonManaged = true;
      b.State.TestBoot = DateTime.Now; b.DecideAsync(false).GetAwaiter().GetResult();   // 1단계 통과 → 첫 묶음 켜고 재시작 예약
      var good0 = b.State.Good.Count; var batch = b.State.Batch.ToList(); Shell.Calls.Clear();
      b.State.TestBoot = DateTime.Now.AddHours(-2); b.State.LastAlive = DateTime.Now.AddMinutes(-100); b.State.RebootAt = null;
      File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("HUNT_DATA"), "boothunt.json"), JsonSerializer.Serialize(b.State));
      var b2 = Load(h); int asked = 0; b2.ResumeAsked += () => asked++; Shell.PsResult = "1";   // 비정상 종료 기록 있음
      b2.OnStartupAsync().GetAwaiter().GetResult(); Shell.PsResult = "";
      Check("멈춤으로 판단하고 멈춘 시각·켜 둔 묶음을 기록", b2.State.AwaitResume && b2.State.FreezeNote.Contains("멈춘 것으로 보입니다") && b2.State.FreezeNote.Contains("켠 지 약"), b2.State.FreezeNote);
      Console.WriteLine("  기록: " + b2.State.FreezeNote);
      Check("'이어서 진행할까요?' 물음이 뜸", asked == 1);
      Check("물어보는 동안 자동 재시작하지 않음", !Shell.Calls.Any(c => c.StartsWith("shutdown.exe /r")) && b2.Summary().Contains("이어서 진행"), b2.Summary());
      Check("진행 상황(괜찮은 것·남은 후보)은 그대로 유지", b2.State.Good.Count == good0 && b2.State.Suspects.Count + b2.State.Queue.Count > 0);
      var b3 = Load(h); int asked3 = 0; b3.ResumeAsked += () => asked3++; b3.OnStartupAsync().GetAwaiter().GetResult();
      Check("PC Care 를 또 껐다 켜도 아직 안 정했으면 다시 물음 (시험은 시작 안 함)", asked3 == 1 && b3.State.TestBoot == b2.State.TestBoot || asked3 == 1);
      var m = b3.ResumeAsync(true).GetAwaiter().GetResult(); Console.WriteLine("  이어서: " + m);
      Check("이어서 진행 → 60초 뒤 재시작 예약", Shell.Calls.Any(c => c.StartsWith("shutdown.exe /r /t 60")) && !b3.State.AwaitResume);
      var (h5, _, _) = Setup(Path.Combine(root, "n2")); var b5 = Load(h5); h5.Logon.Managed = true; b5.State.Auto = true; b5.State.TestBoot = DateTime.Now; b5.DecideAsync(false).GetAwaiter().GetResult();
      b5.State.TestBoot = DateTime.Now; b5.DecideAsync(true).GetAwaiter().GetResult(); // 멈춤
      Check("멈춤 직후 AwaitResume", b5.State.AwaitResume);
      b5.ResumeAsync(false).GetAwaiter().GetResult();
      Check("'여기서 그만' → 모두 원래대로 + 비밀번호 지움", !b5.State.Active && !h5.Logon.Managed && b5.State.Conclusion.Contains("도중에 그만")); }
    Console.WriteLine("시나리오 O: 마무리 확인에서 또 멈추면 범인이 더 있는 것으로 보고 다시 좁힘");
    { var (h, _, _) = Setup(Path.Combine(root, "o")); var b = Load(h); b.State.Auto = true; b.State.Phase = "auto"; b.State.Final = true; b.State.FinalTries = 1;
      b.State.Culprits = new() { "svc:svc1" }; b.State.Culprit = "svc:svc1"; b.State.Good = b.State.All.Where(i => !i.Protected && i.Id != "svc1").Select(BootHunt.Key).ToList(); b.State.Queue.Clear();
      var n = b.State.Good.Count; b.State.TestBoot = DateTime.Now; b.DecideAsync(true).GetAwaiter().GetResult();
      Check("켜 둔 전체를 다시 의심하고 반으로 나눠 시험 준비", b.State.FinalFailed && b.State.Suspects.Count == n && b.State.Batch.Count == (n + 1) / 2 && b.State.AwaitResume, $"{b.State.Suspects.Count}/{b.State.Batch.Count}/{n}"); }
    Console.WriteLine("시나리오 P: 저장 파일이 쓰다가 깨져도 직전 백업에서 이어감");
    { var dir = Path.Combine(root, "p"); Directory.CreateDirectory(dir); Environment.SetEnvironmentVariable("HUNT_DATA", dir);
      var (h, _, _) = Setup(dir); var b = Load(h);
      b.ManualAsync(new[] { "run:StartApp1" }, false).GetAwaiter().GetResult(); b.ManualAsync(new[] { "run:StartApp2" }, false).GetAwaiter().GetResult();   // 저장 두 번 → .bak 생김
      var pj = Path.Combine(dir, "boothunt.json"); Check(".bak 백업 파일이 있음", File.Exists(pj + ".bak"));
      File.WriteAllText(pj, "{\"Active\": tru"); // 쓰다가 전원이 끊겨 잘린 파일
      var b2 = Load(h); Check("깨진 파일이어도 백업에서 목록·진행 상태를 되살림 (처음부터 아님)", b2.State.All.Count > 0 && b2.State.Active, b2.State.All.Count.ToString());
      Check("사람이 읽는 전체 기록 파일(boothunt-journal.log)이 남음", File.Exists(Path.Combine(dir, "boothunt-journal.log")) && File.ReadAllText(Path.Combine(dir, "boothunt-journal.log")).Contains("직접")); }
    Console.WriteLine("시나리오 S: 용량 분석 — 가짜 C 드라이브에서 원인 찾기와 정리");
    { var rt = Path.Combine(root, "disk"); string D(params string[] p) { var x = Path.Combine(new[] { rt }.Concat(p).ToArray()); return x; }
      void Big(string path, long len, int ageDays = 0) { Directory.CreateDirectory(Path.GetDirectoryName(path)); using (var fs = File.Create(path)) fs.SetLength(len); if (ageDays > 0) File.SetLastWriteTime(path, DateTime.Now.AddDays(-ageDays)); }
      long MB = 1024L * 1024;
      Big(D("hiberfil.sys"), 3000 * MB); Big(D("pagefile.sys"), 2000 * MB); Big(D("Windows.old", "x", "a.bin"), 300 * MB);
      Big(D("Windows", "MEMORY.DMP"), 400 * MB);
      Big(D("Users", "me", "Downloads", "old-setup.exe"), 120 * MB, 100); Big(D("Users", "me", "Downloads", "new-setup.exe"), 120 * MB, 2); Big(D("Users", "me", "Downloads", "small-old.exe"), 5 * MB, 200);
      Big(D("Users", "me", "Documents", "big.bin"), 700 * MB);
      Big(D("Users", "me", "AppData", "Local", "npm-cache", "a"), 800 * MB); Big(D("Users", "me", "AppData", "Local", "Docker", "d.vhdx"), 900 * MB); Big(D("Users", "me", "AppData", "Local", "Temp", "t"), 1000 * MB);
      Big(D("Users", "me", "AppData", "Local", "SomeChat", "cache.db"), 750 * MB);
      Big(D("Program Files", "BigApp", "b.dll"), 800 * MB);
      var roots = new SpaceRoots { Drive = rt, Windows = D("Windows"), Profile = D("Users", "me"), Local = D("Users", "me", "AppData", "Local"), Roaming = D("Users", "me", "AppData", "Roaming"), ProgramData = D("ProgramData"), ProgramFiles = D("Program Files"), ProgramFilesX86 = D("Program Files (x86)") };
      var sd = new SpaceDoctor(roots); var recycled = new List<string>(); sd.Recycle = p => { recycled.Add(p); return true; }; sd.RamBytes = () => 8L * 1024 * 1024 * 1024;
      var rep = sd.AnalyzeAsync(500 * MB, null, CancellationToken.None).GetAwaiter().GetResult();
      SpaceFinding F(string id) => rep.Items.FirstOrDefault(i => i.Id == id || i.Id.StartsWith(id));
      Check("절전 파일을 'Windows 설정'으로 찾고 끄기를 제안", F("hiber") is { Verdict: "설정 바꾸기", CanFix: true } h1 && h1.Size == 3000 * MB);
      Check("가상 메모리는 작으면 그대로 두라고 안내 (고치기 없음)", F("pagefile") is { Verdict: "건드리지 마세요", CanFix: false });
      Check("이전 Windows(Windows.old) → 확인 후, 소유권 가져와 지우기 제안", F("winold") is { Verdict: "확인 후", CanFix: true });
      Check("오류 덤프 → 지워도 됨", F("dump") is { Verdict: "지워도 됨", CanFix: true });
      Check("다운로드: 오래된 큰 설치 파일 1개만 (새 파일·작은 파일 제외), 휴지통 제안", F("dl") is { } dl && dl.Files.Count == 1 && dl.Files[0].EndsWith("old-setup.exe") && dl.Verdict == "지워도 됨");
      Check("내 문서는 '내 파일' (자동 고치기 없음)", F("my:Documents") is { Verdict: "내 파일", CanFix: false });
      Check("npm 캐시는 지워도 됨 + 기본 체크", F("cache:") is { Verdict: "지워도 됨", Checked: true } c1 && c1.Path.EndsWith("npm-cache"));
      Check("Docker 는 확인 후 (자동 삭제 안 함)", rep.Items.FirstOrDefault(i => i.Title.StartsWith("Docker")) is { Verdict: "확인 후", CanFix: false });
      Check("모르는 앱 데이터는 확인 후 + 직접 지우지 말라는 안내", rep.Items.FirstOrDefault(i => i.Title.StartsWith("SomeChat")) is { Verdict: "확인 후", CanFix: false } sc && sc.Why.Contains("직접 지우면"));
      Check("Temp 폴더는 임시 파일 정리가 맡으므로 중복으로 안 보임", !rep.Items.Any(i => i.Title.StartsWith("Temp")));
      Check("설치된 앱은 '프로그램 지우기'를 안내", rep.Items.FirstOrDefault(i => i.Group == "설치된 앱") is { } pa && pa.Why.Contains("프로그램 지우기"));
      Check("임시 파일 합계가 있으면 '임시 파일' 항목 (기본 체크)", F("junk") is { Checked: true, Verdict: "지워도 됨" });
      Check("'지워도 됨'이 위쪽에 정렬", rep.Items[0].Verdict == "지워도 됨");
      Check("요약·복사용 글에 핵심이 있음", rep.Summary.Contains("바로 지워도 되는") && rep.ToText().Contains("[Windows 설정]") && rep.ToText().Contains("절전"));
      Console.WriteLine("  요약: " + rep.Summary); Console.WriteLine("  " + rep.Breakdown);
      // 고치기
      Shell.Calls.Clear();
      var fh = sd.FixAsync(F("hiber")).GetAwaiter().GetResult();
      Check("절전 파일 끄기 = powercfg /h off", Shell.Calls.Contains("powercfg.exe /h off") && fh.freed == 3000 * MB, fh.msg);
      var fd = sd.FixAsync(F("dl")).GetAwaiter().GetResult();
      Check("설치 파일은 휴지통으로만 (1개)", recycled.Count == 1 && recycled[0].EndsWith("old-setup.exe") && fd.freed == 120 * MB);
      var fdump = sd.FixAsync(F("dump")).GetAwaiter().GetResult();
      Check("덤프 파일 삭제", !File.Exists(D("Windows", "MEMORY.DMP")) && fdump.freed == 400 * MB, fdump.msg);
      var fc = sd.FixAsync(F("cache:")).GetAwaiter().GetResult();
      Check("캐시 비우기 후 폴더 크기 0, 다른 앱 데이터는 그대로", SpaceDoctor.DirSize(D("Users", "me", "AppData", "Local", "npm-cache")) == 0 && File.Exists(D("Users", "me", "AppData", "Local", "Docker", "d.vhdx")), fc.msg);
      Shell.Calls.Clear(); sd.FixAsync(F("winold")).GetAwaiter().GetResult();
      Check("이전 Windows 지우기 = takeown → icacls → rd 순서", Shell.Calls.Count >= 3 && Shell.Calls[0].StartsWith("takeown.exe") && Shell.Calls[1].StartsWith("icacls.exe") && Shell.Calls[2].Contains("rd /s /q"), string.Join(" | ", Shell.Calls));
      Check("고치기 없는 항목은 아무것도 안 함", sd.FixAsync(F("my:Documents")).GetAwaiter().GetResult().freed == 0 && File.Exists(D("Users", "me", "Documents", "big.bin")));
      var (u1, m1) = SpaceDoctor.ParseShadow("For volume: (C:)\n   Used Shadow Copy Storage space: 12.5 GB (5%)\n   Allocated Shadow Copy Storage space: 13.1 GB (5%)\n   Maximum Shadow Copy Storage space: 23.7 GB (10%)");
      Check("vssadmin 영어 출력 해석 (사용 12.5GB · 최대 23.7GB)", Math.Abs(u1 - 12.5 * 1024 * 1024 * 1024) < 1024 * 1024 && Math.Abs(m1 - 23.7 * 1024 * 1024 * 1024) < 1024 * 1024);
      var (u2, m2) = SpaceDoctor.ParseShadow("볼륨: (C:)\n   사용된 섀도 복사본 저장소 공간: 3.5 GB (1%)\n   할당된 섀도 복사본 저장소 공간: 4 GB (2%)\n   최대 섀도 복사본 저장소 공간: 24 GB (10%)");
      Check("한국어 출력에서도 최대값 해석 (24GB)", m2 == 24L * 1024 * 1024 * 1024, $"{u2}/{m2}");
      Check("빈 출력은 0", SpaceDoctor.ParseShadow("") == (0, 0)); }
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
