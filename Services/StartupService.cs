using System.Security;
using System.Security.Principal;
using PcCare.Core;

namespace PcCare.Services;

public sealed class StartupEntry
{
    public string Name, Command, Location;
    public bool Enabled, Admin;
    public RegistryHive ApprovedHive;
    public string ApprovedKey;
}

/// <summary>
/// 시작 프로그램 관리. 작업 관리자와 같은 방식(StartupApproved)으로 켜고 끄므로
/// 언제든 되살릴 수 있고 작업 관리자 화면과도 똑같이 보입니다.
/// </summary>
public sealed class StartupService
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Run32Key = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    static RegistryKey Base(RegistryHive h) => RegistryKey.OpenBaseKey(h, RegistryView.Registry64);

    public List<StartupEntry> List()
    {
        var list = new List<StartupEntry>();
        AddReg(list, RegistryHive.CurrentUser, RunKey, "Run", "사용자 레지스트리", false);
        AddReg(list, RegistryHive.LocalMachine, RunKey, "Run", "모든 사용자 레지스트리", true);
        AddReg(list, RegistryHive.LocalMachine, Run32Key, "Run32", "모든 사용자 (32비트)", true);
        AddFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser, "시작 프로그램 폴더", false);
        AddFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine, "공용 시작 폴더", true);
        return list.Where(e => !e.Name.Equals(AppInfo.InternalName, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    static void AddReg(List<StartupEntry> list, RegistryHive hive, string key, string approvedSub, string loc, bool admin)
    {
        try
        {
            using var k = Base(hive).OpenSubKey(key);
            if (k == null) return;
            foreach (var name in k.GetValueNames())
            {
                if (string.IsNullOrEmpty(name)) continue;
                list.Add(new StartupEntry
                {
                    Name = name, Command = k.GetValue(name)?.ToString() ?? "", Location = loc, Admin = admin,
                    ApprovedHive = hive, ApprovedKey = Approved + approvedSub,
                    Enabled = IsEnabled(hive, Approved + approvedSub, name)
                });
            }
        }
        catch { }
    }

    static void AddFolder(List<StartupEntry> list, string dir, RegistryHive hive, string loc, bool admin)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir))
            {
                var fn = Path.GetFileName(f);
                if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new StartupEntry
                {
                    Name = fn, Command = f, Location = loc, Admin = admin, ApprovedHive = hive,
                    ApprovedKey = Approved + "StartupFolder", Enabled = IsEnabled(hive, Approved + "StartupFolder", fn)
                });
            }
        }
        catch { }
    }

    static bool IsEnabled(RegistryHive hive, string key, string name)
    {
        try
        {
            using var k = Base(hive).OpenSubKey(key);
            if (k?.GetValue(name) is byte[] b && b.Length > 0) return (b[0] & 1) == 0;
        }
        catch { }
        return true;
    }

    public bool SetEnabled(StartupEntry e, bool enabled)
    {
        if (e.Admin && !SysInfo.IsAdmin) return false;
        try
        {
            using var k = Base(e.ApprovedHive).CreateSubKey(e.ApprovedKey, true);
            var data = new byte[12];
            data[0] = (byte)(enabled ? 2 : 3);
            if (!enabled) BitConverter.GetBytes(DateTime.Now.ToFileTimeUtc()).CopyTo(data, 4);
            k.SetValue(e.Name, data, RegistryValueKind.Binary);
            e.Enabled = enabled;
            Log.Act($"시작 프로그램 {(enabled ? "사용" : "사용 안 함")}: {e.Name}");
            return true;
        }
        catch (Exception ex) { Log.Error("시작 프로그램 변경", ex); return false; }
    }
}

/// <summary>PC Care 자신의 Windows 시작 시 자동 실행</summary>
public sealed class AutoStartService
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string TaskName = "PcCare_MadeByJ";

    public bool RunKeyExists()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(AppInfo.InternalName) != null; }
        catch { return false; }
    }

    public async Task<bool> TaskExistsAsync() =>
        await Shell.Run("schtasks.exe", $"/Query /TN \"{TaskName}\"") == 0;

    /// <summary>자동 실행 등록. 관리자면 작업 스케줄러(관리자 권한 유지, UAC 창 없이), 아니면 Run 키</summary>
    public async Task<string> EnableAsync(bool elevated)
    {
        if (elevated && SysInfo.IsAdmin)
        {
            var xml = TaskXml();
            var tmp = Path.Combine(Path.GetTempPath(), "pccare_task.xml");
            File.WriteAllText(tmp, xml, Encoding.Unicode);
            int code = await Shell.Run("schtasks.exe", $"/Create /TN \"{TaskName}\" /XML \"{tmp}\" /F");
            try { File.Delete(tmp); } catch { }
            if (code == 0)
            {
                RemoveRunKey();
                Log.Act("자동 실행 등록 (관리자 권한 작업)");
                return "Windows 시작 시 관리자 권한으로 자동 실행됩니다";
            }
        }
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey, true);
            k.SetValue(AppInfo.InternalName, $"\"{AppInfo.ExePath}\" --tray");
            using var a = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", true);
            a.SetValue(AppInfo.InternalName, new byte[12] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
            Log.Act("자동 실행 등록");
            return "Windows 시작 시 자동 실행됩니다";
        }
        catch (Exception ex) { Log.Error("자동 실행 등록", ex); return "자동 실행 등록 실패: " + ex.Message; }
    }

    public async Task<string> DisableAsync()
    {
        RemoveRunKey();
        if (await TaskExistsAsync())
        {
            if (!SysInfo.IsAdmin) return "관리자 권한 작업이 남아 있습니다. 관리자 모드에서 다시 끄세요.";
            await Shell.Run("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F");
        }
        Log.Act("자동 실행 해제");
        return "자동 실행을 껐습니다";
    }

    static void RemoveRunKey()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(RunKey, true); k?.DeleteValue(AppInfo.InternalName, false); } catch { }
    }

    /// <summary>exe 위치가 바뀌었으면 경로 갱신</summary>
    public async Task RefreshAsync(AppSettings s)
    {
        if (!s.AutoStart) return;
        bool task = await TaskExistsAsync();
        if (task && !SysInfo.IsAdmin)
        {
            // 관리자 작업이 이전 위치의 exe 를 가리키면, 일반 자동 실행도 등록해서 새 exe 가 켜지게 함 (중복 실행은 자동으로 막힘)
            var xml = await Shell.Capture("schtasks.exe", $"/Query /TN \"{TaskName}\" /XML", 8000);
            if (!xml.Contains(AppInfo.ExePath, StringComparison.OrdinalIgnoreCase)) await EnableAsync(false);
            return;
        }
        await EnableAsync(s.AutoStartElevated);
    }

    static string TaskXml()
    {
        string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
        string exe = SecurityElement.Escape(AppInfo.ExePath);
        return $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Author>J</Author><Description>PC Care 자동 시작 (Made By J)</Description></RegistrationInfo>
          <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId><Delay>PT8S</Delay></LogonTrigger></Triggers>
          <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <AllowHardTerminate>true</AllowHardTerminate>
            <StartWhenAvailable>true</StartWhenAvailable>
            <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
            <AllowStartOnDemand>true</AllowStartOnDemand>
            <Enabled>true</Enabled>
            <Hidden>false</Hidden>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>7</Priority>
          </Settings>
          <Actions Context="Author"><Exec><Command>{exe}</Command><Arguments>--tray</Arguments></Exec></Actions>
        </Task>
        """;
    }
}
