using System.Diagnostics;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Laplacehub.Core;

/// <summary>
/// 私服客户端去 ACE：不改磁盘上的 ACE-Base64.dll（游戏会校验文件哈希和签名），
/// 而是在 nikke.exe 刚启动、尚未加载 ACE 之前注入进程内的 acehook2.dll。
/// 注入器只对本机私服客户端生效，盘上文件保持官方原件，所以随时可以关掉开关回到原状。
/// 设计/证据见 02_工位\50_客户端运维\单机版处理\正式产物\ACE移除方案_20261218。
/// </summary>
public static class AceBypass
{
    const string HookFileName = "acehook2.dll";
    const string HookResourceSuffix = ".acehook2.dll";
    const uint ProcessAllAccess = 0x1F0FFF;
    const uint MemCommit = 0x1000;
    const uint MemReserve = 0x2000;
    const uint PageReadWrite = 0x04;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint allocationType, uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, UIntPtr size, out UIntPtr written);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr CreateRemoteThread(IntPtr process, IntPtr threadAttributes, UIntPtr stackSize,
        IntPtr startAddress, IntPtr parameter, uint creationFlags, out uint threadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetExitCodeThread(IntPtr thread, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint freeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandleW(string? moduleName);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    static extern IntPtr GetProcAddress(IntPtr module, string procName);

    /// <summary>读出嵌入程序集里的 hook DLL 字节；单元测试也直接调它。</summary>
    internal static byte[]? ReadHookBytes()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(HookResourceSuffix, StringComparison.OrdinalIgnoreCase));
        if (name is null) return null;
        using var stream = asm.GetManifestResourceStream(name);
        if (stream is null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>把 hook DLL 释放到可写目录；没有嵌入资源或写入失败时返回 null。</summary>
    public static string? ExtractHook(string targetDir, Action<string>? log = null)
    {
        try
        {
            var bytes = ReadHookBytes();
            if (bytes is null || bytes.Length == 0)
            {
                log?.Invoke("  [ACE] 程序未内置 acehook2.dll，已跳过");
                return null;
            }
            Directory.CreateDirectory(targetDir);
            var path = Path.Combine(targetDir, HookFileName);
            var same = false;
            try
            {
                same = File.Exists(path) && new FileInfo(path).Length == bytes.Length
                       && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
            }
            catch { /* 文件被占用/读失败时按需重写 */ }
            if (!same)
            {
                var tmp = path + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, path, overwrite: true);
            }
            return path;
        }
        catch (Exception ex)
        {
            log?.Invoke($"  [ACE] 释放 acehook2.dll 失败：{ex.Message}");
            return null;
        }
    }

    static int _watching;

    /// <summary>挂一个后台监视：等私服 nikke.exe 起来就注入，超时/失败都不影响正常游戏启动。</summary>
    public static bool Arm(AppConfig cfg, Action<string>? log = null)
    {
        if (!cfg.AceHookEnabled) return false;
        var root = cfg.ClientRoot;
        if (string.IsNullOrWhiteSpace(root))
        {
            log?.Invoke("  [ACE] 未配置私服客户端根目录，跳过去 ACE");
            return false;
        }
        if (Interlocked.Exchange(ref _watching, 1) == 1)
        {
            log?.Invoke("  [ACE] 已有等待中的注入监视，复用这一次");
            return true;
        }
        var dll = ExtractHook(Path.Combine(ConfigStore.DataDir, "ace"), log);
        if (dll is null)
        {
            Interlocked.Exchange(ref _watching, 0);
            return false;
        }
        var started = DateTime.Now.AddSeconds(-2);
        log?.Invoke("  [ACE] 已就绪：客户端启动后自动注入（不修改磁盘文件）");
        _ = Task.Run(() => WatchAsync(root, dll, started, log));
        return true;
    }

    static async Task WatchAsync(string root, string dll, DateTime notBefore, Action<string>? log)
    {
        try
        {
            var deadline = DateTime.UtcNow.AddMinutes(15);
            var failed = new Dictionary<int, int>();
            while (DateTime.UtcNow < deadline)
            {
                Process[] procs;
                try { procs = Process.GetProcessesByName("nikke"); }
                catch { procs = Array.Empty<Process>(); }
                foreach (var p in procs)
                {
                    try
                    {
                        var pid = p.Id;
                        if (failed.TryGetValue(pid, out var n) && n >= 200) continue;
                        DateTime start;
                        try { start = p.StartTime; }
                        catch { start = DateTime.Now; }
                        if (start < notBefore) continue;
                        var path = p.MainModule?.FileName;
                        if (string.IsNullOrEmpty(path) || !ProcessScanner.InRoot(path, root)) continue;
                        if (Inject(pid, dll))
                        {
                            log?.Invoke($"  [ACE] 已注入 acehook2.dll（PID {pid}）");
                            return;
                        }
                        failed[pid] = n + 1;
                    }
                    catch { /* ignore: 进程在枚举间隙退出，等下一次扫描 */ }
                    finally { p.Dispose(); }
                }
                try { await Task.Delay(20).ConfigureAwait(false); }
                catch { return; }
            }
            log?.Invoke("  [ACE] 等待客户端超时，本次未注入（不影响正常启动）");
        }
        finally
        {
            Interlocked.Exchange(ref _watching, 0);
        }
    }

    /// <summary>ACE 处理页的状态快照。</summary>
    public sealed record AceStatus(
        bool HookEmbedded, bool AceDllExists, string AceDllPath,
        int PrivateClientCount, int HookedClientCount,
        bool DriverRunning, bool ServiceRunning, string Detail);

    /// <summary>读取当前 ACE 处理状态：内嵌 hook、磁盘 ACE 文件、私服客户端进程、ACE 驱动/服务。</summary>
    public static AceStatus Probe(AppConfig cfg)
    {
        var hook = ReadHookBytes() is { Length: > 0 };
        var root = cfg.ClientRoot ?? "";
        var aceDll = string.IsNullOrWhiteSpace(root)
            ? ""
            : Path.Combine(root, @"NIKKE\game\AntiCheatExpert\ACE-Base64.dll");
        var dllExists = aceDll.Length > 0 && File.Exists(aceDll);

        var clients = 0;
        var hooked = 0;
        try
        {
            foreach (var p in Process.GetProcessesByName("nikke"))
            {
                try
                {
                    var path = p.MainModule?.FileName;
                    if (string.IsNullOrEmpty(path) || !ProcessScanner.InRoot(path, root)) continue;
                    clients++;
                    try
                    {
                        if (p.Modules.Cast<ProcessModule>().Any(m =>
                                m.ModuleName.Equals(HookFileName, StringComparison.OrdinalIgnoreCase)))
                            hooked++;
                    }
                    catch { /* 受保护进程拿不到模块表，按未注入计 */ }
                }
                catch { /* ignore: 进程在枚举间隙退出 */ }
                finally { p.Dispose(); }
            }
        }
        catch { /* ignore: 枚举失败时状态回落为 0 */ }

        var driver = false;
        var svc = false;
        try
        {
            using var ds = new ManagementObjectSearcher(
                "SELECT State FROM Win32_SystemDriver WHERE Name LIKE 'ACE-%'");
            foreach (ManagementObject o in ds.Get())
            {
                if (string.Equals(o["State"]?.ToString(), "Running", StringComparison.OrdinalIgnoreCase))
                {
                    driver = true;
                    break;
                }
            }
        }
        catch { /* WMI 不可用时按未运行展示 */ }
        try
        {
            using var ss = new ManagementObjectSearcher(
                "SELECT State FROM Win32_Service WHERE Name = 'AntiCheatExpert Protection'");
            foreach (ManagementObject o in ss.Get())
            {
                if (string.Equals(o["State"]?.ToString(), "Running", StringComparison.OrdinalIgnoreCase))
                {
                    svc = true;
                    break;
                }
            }
        }
        catch { /* WMI 不可用时按未运行展示 */ }
        if (!svc && Process.GetProcessesByName("ACE-Service64").Length > 0) svc = true;

        var detail = $"hook={(hook ? "内置" : "缺失")}，ACE文件={(dllExists ? "原件在位" : "缺失")}，" +
                     $"私服客户端={clients}（已注入 {hooked}），ACE驱动={(driver ? "运行中" : "未运行")}，" +
                     $"ACE服务={(svc ? "运行中" : "未运行")}";
        return new AceStatus(hook, dllExists, aceDll, clients, hooked, driver, svc, detail);
    }

    /// <summary>立即向当前运行的私服客户端注入 hook（不启动新游戏）。</summary>
    public static (bool Ok, string Message) InjectRunning(AppConfig cfg, Action<string>? log = null)
    {
        var root = cfg.ClientRoot;
        if (string.IsNullOrWhiteSpace(root)) return (false, "未配置私服客户端根目录");
        var dll = ExtractHook(Path.Combine(ConfigStore.DataDir, "ace"), log);
        if (dll is null) return (false, "程序未内置 acehook2.dll，无法注入");
        var clients = ProcessScanner.FindClients(cfg)
            .Where(p => p.Name.Equals("nikke", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (clients.Count == 0) return (false, "当前没有运行中的私服客户端");
        foreach (var p in clients)
        {
            if (Inject(p.Id, dll))
            {
                var msg = $"已向运行中的客户端注入 acehook2.dll（PID {p.Id}）";
                log?.Invoke("  [ACE] " + msg);
                return (true, msg);
            }
        }
        return (false, "注入失败：客户端可能以更高权限运行，或 ACE 已加载完成");
    }

    /// <summary>向指定进程注入 LoadLibraryW(acehook2.dll)。返回是否成功加载。</summary>
    public static bool Inject(int pid, string dllPath)
    {
        if (!File.Exists(dllPath)) return false;
        var h = OpenProcess(ProcessAllAccess, false, pid);
        if (h == IntPtr.Zero) return false;
        IntPtr mem = IntPtr.Zero;
        IntPtr thread = IntPtr.Zero;
        try
        {
            var data = Encoding.Unicode.GetBytes(dllPath + "\0");
            mem = VirtualAllocEx(h, IntPtr.Zero, (UIntPtr)data.Length, MemCommit | MemReserve, PageReadWrite);
            if (mem == IntPtr.Zero) return false;
            if (!WriteProcessMemory(h, mem, data, (UIntPtr)data.Length, out _)) return false;
            var kernel32 = GetModuleHandleW("kernel32.dll");
            var loadLibrary = GetProcAddress(kernel32, "LoadLibraryW");
            if (loadLibrary == IntPtr.Zero) return false;
            thread = CreateRemoteThread(h, IntPtr.Zero, UIntPtr.Zero, loadLibrary, mem, 0, out _);
            if (thread == IntPtr.Zero) return false;
            WaitForSingleObject(thread, 5000);
            return GetExitCodeThread(thread, out var code) && code != 0 && code != 0xFFFFFFFF;
        }
        finally
        {
            if (thread != IntPtr.Zero) CloseHandle(thread);
            if (mem != IntPtr.Zero) VirtualFreeEx(h, mem, UIntPtr.Zero, 0x8000);
            CloseHandle(h);
        }
    }
}
