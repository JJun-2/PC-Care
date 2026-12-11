using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using PcCare.Core;

namespace PcCare.Services;

/// <summary>
/// 범인 찾기가 재시작을 반복하는 동안만 쓰는 임시 자동 로그인.
/// 비밀번호는 레지스트리 평문이 아니라 Windows 보안 저장소(LSA 비밀 'DefaultPassword')에만 두고,
/// PC Care 의 설정·기록·로그 파일에는 어떤 형태로도 쓰지 않는다. 끝나면 보안 저장소 값과 레지스트리를 원래대로 되돌린다.
/// 이미 자동 로그인이 켜져 있던 PC 는 건드리지 않고 그대로 쓴다 (끝나도 지우지 않음).
/// </summary>
public sealed class AutoLogonService
{
    const string Winlogon = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
    static readonly string[] Keys = { "AutoAdminLogon", "DefaultUserName", "DefaultDomainName", "AutoLogonCount" };
    static string StatePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.InternalName, "local", "autologon.json");

    /// <summary>비밀번호가 아닌 것만 저장 (원래 값 되돌리기용). 이 PC 안에만 둠</summary>
    sealed class Saved { public int? Hello { get; set; } public bool Managed { get; set; } public DateTime SetAt { get; set; } public Dictionary<string, string> Prev { get; set; } = new(); }

    Saved Load() { try { if (File.Exists(StatePath)) return JsonSerializer.Deserialize<Saved>(File.ReadAllText(StatePath)) ?? new(); } catch { } return new(); }
    void Store(Saved s) { try { Directory.CreateDirectory(Path.GetDirectoryName(StatePath)); File.WriteAllText(StatePath, JsonSerializer.Serialize(s)); } catch { } }

    /// <summary>PC Care 가 켜 둔 임시 자동 로그인이 남아 있는지</summary>
    public bool Managed => Load().Managed;
    public double AgeHours => Load() is { Managed: true } s ? (DateTime.Now - s.SetAt).TotalHours : 0;

    /// <summary>사용자가 이미 자동 로그인을 켜 둔 PC (비밀번호를 새로 받을 필요 없음)</summary>
    public bool AlreadyOn
    {
        get { try { using var k = Registry.LocalMachine.OpenSubKey(Winlogon); return !Managed && Convert.ToString(k?.GetValue("AutoAdminLogon")) == "1"; } catch { return false; } }
    }

    const string HelloKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device";
    const string HelloValue = "DevicePasswordLessBuildVersion";

    /// <summary>
    /// 시작 전에 막히는 이유가 있으면 알림, 없으면 null.
    /// 'Microsoft 계정에 Windows Hello 로그인만 허용'(설정 화면에서 스위치가 숨겨진 PC 가 많음)은 Enable 이 잠시 0 으로 바꿨다가 Clear 가 원래 값으로 되돌림
    /// </summary>
    public string Blocker() => null;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LogonUser(string user, string domain, string pwd, int type, int provider, out IntPtr token);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("user32.dll")] static extern bool LockWorkStation();

    /// <summary>비밀번호가 맞는지 확인 (틀린 채로 재시작을 반복하면 로그인 실패만 쌓이므로)</summary>
    public (bool ok, string msg) Verify(string password)
    {
        if (string.IsNullOrEmpty(password)) return (false, "로그인 비밀번호를 입력해야 합니다. 비밀번호가 없는 계정은 자동 로그인을 쓸 수 없습니다.");
        if (LogonUser(Environment.UserName, Environment.UserDomainName, password, 2, 0, out var t)) { CloseHandle(t); return (true, ""); }
        int e = Marshal.GetLastWin32Error();
        return e switch
        {
            1326 => (false, "비밀번호가 맞지 않습니다. 다시 입력해 주세요."),
            1327 => (false, "이 계정은 비밀번호 없이는 로그인할 수 없도록 되어 있습니다. 비밀번호를 만든 계정이어야 합니다."),
            1330 or 1331 or 1907 => (false, "계정이 잠겼거나 비밀번호를 바꿔야 합니다. 먼저 Windows 에 직접 로그인해서 해결해 주세요."),
            _ => (false, $"비밀번호를 확인하지 못했습니다 (오류 {e}). 회사·학교 계정이면 자동 로그인이 막혀 있을 수 있습니다.")
        };
    }

    /// <summary>임시 자동 로그인 켜기. count = 로그인 횟수 한도 (지우기가 실패해도 이 횟수가 지나면 Windows 가 스스로 끔)</summary>
    public (bool ok, string msg) Enable(string password, int count)
    {
        var v = Verify(password); if (!v.ok) return v;
        try
        {
            var saved = new Saved { Managed = true, SetAt = DateTime.Now };
            using var k = Registry.LocalMachine.OpenSubKey(Winlogon, true) ?? throw new InvalidOperationException("Winlogon 키를 열 수 없음");
            foreach (var n in Keys) saved.Prev[n] = k.GetValue(n) is { } o ? Convert.ToString(o) : null;
            using (var hk = Registry.LocalMachine.OpenSubKey(HelloKey, true)) if (hk?.GetValue(HelloValue) is int hv && hv != 0) saved.Hello = hv;
            Store(saved);
            if (saved.Hello != null) { using var hk = Registry.LocalMachine.OpenSubKey(HelloKey, true); hk.SetValue(HelloValue, 0, RegistryValueKind.DWord); } // Hello 전용 로그인 잠시 끔 // 값을 바꾸기 전에 원래 값부터 저장 (도중에 끊겨도 되돌릴 수 있게)
            if (!StoreSecret(password)) { Clear(); return (false, "Windows 보안 저장소에 쓰지 못했습니다. 관리자 권한으로 실행했는지 확인하세요."); }
            k.SetValue("AutoAdminLogon", "1", RegistryValueKind.String);
            k.SetValue("DefaultUserName", Environment.UserName, RegistryValueKind.String);
            k.SetValue("DefaultDomainName", Environment.UserDomainName, RegistryValueKind.String);
            k.SetValue("AutoLogonCount", count, RegistryValueKind.DWord);
            return (true, "");
        }
        catch (Exception ex) { Log.Warn("임시 자동 로그인: " + ex.GetType().Name); Clear(); return (false, "자동 로그인을 켜지 못했습니다. 관리자 권한이 필요합니다."); }
    }

    /// <summary>임시 자동 로그인 끄기 (여러 번 불러도 안전). 다 지웠으면 true</summary>
    public bool Clear()
    {
        var s = Load(); if (!s.Managed) return true;
        bool ok = DeleteSecret();
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(Winlogon, true);
            if (k != null)
                foreach (var n in Keys)
                {
                    s.Prev.TryGetValue(n, out var old);
                    if (old == null) k.DeleteValue(n, false);
                    else if (n == "AutoLogonCount") k.SetValue(n, int.TryParse(old, out var c) ? c : 0, RegistryValueKind.DWord);
                    else k.SetValue(n, old, RegistryValueKind.String);
                }
            else ok = false;
        }
        catch { ok = false; }
        if (s.Hello is int hello)
        {
            try { using var hk = Registry.LocalMachine.OpenSubKey(HelloKey, true); if (hk != null) hk.SetValue(HelloValue, hello, RegistryValueKind.DWord); else ok = false; }
            catch { ok = false; }
        }
        if (ok) { try { File.Delete(StatePath); } catch { } }
        return ok;
    }

    /// <summary>로그인 직후 화면 잠그기 (세션과 시험은 그대로 돌아감, 자리를 비운 동안 남이 못 쓰게)</summary>
    public void LockAfter(int seconds)
    {
        _ = Task.Run(async () => { await Task.Delay(seconds * 1000); try { LockWorkStation(); } catch { } });
    }

    // ---------------------------------------------------------------- LSA 비밀 (레지스트리 평문 대신)
    [StructLayout(LayoutKind.Sequential)] struct LsaString { public ushort Length, MaximumLength; public IntPtr Buffer; }
    [StructLayout(LayoutKind.Sequential)] struct LsaAttrs { public int Length; public IntPtr Root; public IntPtr Name; public uint Attributes; public IntPtr Sd, Sqos; }
    [DllImport("advapi32.dll")] static extern uint LsaOpenPolicy(IntPtr system, ref LsaAttrs attrs, uint access, out IntPtr policy);
    [DllImport("advapi32.dll")] static extern uint LsaStorePrivateData(IntPtr policy, ref LsaString key, IntPtr data);
    [DllImport("advapi32.dll")] static extern uint LsaClose(IntPtr policy);

    static LsaString Make(string s, out IntPtr mem)
    {
        mem = Marshal.StringToHGlobalUni(s);
        return new LsaString { Buffer = mem, Length = (ushort)(s.Length * 2), MaximumLength = (ushort)(s.Length * 2 + 2) };
    }

    static bool Lsa(string password) // password == null 이면 지움
    {
        var attrs = new LsaAttrs { Length = Marshal.SizeOf<LsaAttrs>() };
        if (LsaOpenPolicy(IntPtr.Zero, ref attrs, 0x20 /* POLICY_CREATE_SECRET */, out var pol) != 0) return false;
        IntPtr km = IntPtr.Zero, vm = IntPtr.Zero, vs = IntPtr.Zero;
        try
        {
            var key = Make("DefaultPassword", out km);
            if (password == null) return LsaStorePrivateData(pol, ref key, IntPtr.Zero) == 0;
            var val = Make(password, out vm);
            vs = Marshal.AllocHGlobal(Marshal.SizeOf<LsaString>()); Marshal.StructureToPtr(val, vs, false);
            return LsaStorePrivateData(pol, ref key, vs) == 0;
        }
        finally
        {
            if (vm != IntPtr.Zero) { Marshal.ZeroFreeGlobalAllocUnicode(vm); } // 메모리의 비밀번호를 0 으로 덮고 해제
            if (km != IntPtr.Zero) Marshal.FreeHGlobal(km);
            if (vs != IntPtr.Zero) Marshal.FreeHGlobal(vs);
            LsaClose(pol);
        }
    }
    static bool StoreSecret(string pw) => Lsa(pw);
    static bool DeleteSecret() => Lsa(null);
}
