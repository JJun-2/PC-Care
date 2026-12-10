namespace PcCare.Core;

/// <summary>비밀 값 암호화 저장 (Windows DPAPI: 이 PC 의 이 Windows 사용자만 풀 수 있음)</summary>
public static class Secret
{
    [StructLayout(LayoutKind.Sequential)]
    struct BLOB { public int cb; public IntPtr pb; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref BLOB data, string desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref BLOB output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(ref BLOB data, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref BLOB output);

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr p);

    static byte[] Run(byte[] input, bool protect)
    {
        var inp = new BLOB { cb = input.Length, pb = Marshal.AllocHGlobal(Math.Max(1, input.Length)) };
        var outp = new BLOB();
        try
        {
            Marshal.Copy(input, 0, inp.pb, input.Length);
            bool ok = protect
                ? CryptProtectData(ref inp, "PcCare", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref outp)
                : CryptUnprotectData(ref inp, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref outp);
            if (!ok) throw new Exception("암호화 처리 실패");
            var r = new byte[outp.cb];
            Marshal.Copy(outp.pb, r, 0, outp.cb);
            return r;
        }
        finally
        {
            Marshal.FreeHGlobal(inp.pb);
            if (outp.pb != IntPtr.Zero) LocalFree(outp.pb);
        }
    }

    public static string Protect(string plain) =>
        string.IsNullOrEmpty(plain) ? "" : Convert.ToBase64String(Run(Encoding.UTF8.GetBytes(plain), true));

    public static string Unprotect(string stored)
    {
        try { return string.IsNullOrEmpty(stored) ? "" : Encoding.UTF8.GetString(Run(Convert.FromBase64String(stored), false)); }
        catch { return ""; }
    }
}
