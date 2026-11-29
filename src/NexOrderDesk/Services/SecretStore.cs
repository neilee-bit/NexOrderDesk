using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using NexOrderDesk.Core;
namespace NexOrderDesk.Services;

/// <summary>
/// Small secrets of this PC (the remembered sign-in), encrypted with Windows DPAPI for the signed-in Windows user: only
/// this Windows account on this PC can read them. No password or access code is ever stored.
/// </summary>
public static class SecretStore
{
    private static string FilePath(string name) => Path.Combine(AppInfo.DataDir, name + ".bin");

    public static Dictionary<string, string> Load(string name)
    {
        try
        {
            if (!File.Exists(FilePath(name))) return new();
            var plain = Unprotect(File.ReadAllBytes(FilePath(name)));
            return JsonSerializer.Deserialize<Dictionary<string, string>>(Encoding.UTF8.GetString(plain)) ?? new();
        }
        catch { return new(); }
    }

    public static void Save(string name, Dictionary<string, string> values)
    {
        Directory.CreateDirectory(AppInfo.DataDir);
        var data = Protect(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values)));
        FileStore.WriteAtomicAlways(FilePath(name), data);
    }

    public static void Delete(string name) { try { File.Delete(FilePath(name)); } catch { } }

    // ---------------------------------------------------------------- DPAPI (crypt32) without extra packages
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DataBlob { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob pDataIn, string? szDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved,
        IntPtr pPromptStruct, int dwFlags, ref DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved,
        IntPtr pPromptStruct, int dwFlags, ref DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private const int UiForbidden = 0x1;

    private static byte[] Protect(byte[] data) => Run(data, protect: true);
    private static byte[] Unprotect(byte[] data) => Run(data, protect: false);

    private static byte[] Run(byte[] data, bool protect)
    {
        var input = new DataBlob { cbData = data.Length, pbData = Marshal.AllocHGlobal(data.Length) };
        var output = new DataBlob();
        try
        {
            Marshal.Copy(data, 0, input.pbData, data.Length);
            bool ok = protect
                ? CryptProtectData(ref input, "PromoSys", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output);
            if (!ok) throw new IOException("Windows could not " + (protect ? "encrypt" : "decrypt") + " the keys (error " + Marshal.GetLastWin32Error() + ").");
            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, output.cbData);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(input.pbData);
            if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
        }
    }
}
