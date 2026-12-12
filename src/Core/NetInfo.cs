using System.Diagnostics;
using System.Runtime.InteropServices;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>
/// 查 443 到底被谁占着。不用 netstat：
///   1) netstat 在中文系统上要解析本地化表头，还慢；
///   2) 解析文本遇到进程名里有空格就断。
/// 直接问 iphlpapi 要「监听中 + 所属 PID」的 TCP 表，IPv4 / IPv6 各查一遍。
/// </summary>
public static class NetInfo
{
    const int AF_INET = 2;
    const int AF_INET6 = 23;
    const int TCP_TABLE_OWNER_PID_LISTENER = 3;
    const uint ERROR_INSUFFICIENT_BUFFER = 122;

    [StructLayout(LayoutKind.Sequential)]
    struct MIB_TCPROW_OWNER_PID
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public uint OwningPid;
    }

    /// <summary>
    /// IPv6 行和 IPv4 行长度不同（56 对 24 字节），不能拿同一个结构硬套。
    /// 不实现这个的话，只有 IPv6 监听时会误报「空闲」。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    struct MIB_TCP6ROW_OWNER_PID
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddr;
        public uint LocalScopeId;
        public uint LocalPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] RemoteAddr;
        public uint RemoteScopeId;
        public uint RemotePort;
        public uint State;
        public uint OwningPid;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable, ref int pdwSize, bool bOrder,
        int ulAf, int tableClass, uint reserved);

    /// <summary>端口被谁监听。没有监听返回 null。</summary>
    public static (int Pid, string Name)? ListenerOwner(int port)
    {
        var pid = FindPid(AF_INET, port);
        if (pid == 0) pid = FindPid(AF_INET6, port);
        if (pid == 0) return null;

        var name = "PID " + pid;
        try
        {
            using var p = Process.GetProcessById(pid);
            if (!string.IsNullOrEmpty(p.ProcessName)) name = p.ProcessName;
        }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }

        return (pid, name);
    }

    /// <summary>这个端口现在有没有人监听（不区分协议族）。</summary>
    public static bool IsListening(int port) => ListenerOwner(port) is not null;

    static int FindPid(int family, int port)
    {
        var size = 0;
        var first = GetExtendedTcpTable(IntPtr.Zero, ref size, false, family,
            TCP_TABLE_OWNER_PID_LISTENER, 0);

        if (first != 0 && first != ERROR_INSUFFICIENT_BUFFER) return 0;
        if (size <= 0) return 0;

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var rc = GetExtendedTcpTable(buffer, ref size, false, family,
                TCP_TABLE_OWNER_PID_LISTENER, 0);
            if (rc != 0) return 0;

            var rows = Marshal.ReadInt32(buffer);
            var ptr = IntPtr.Add(buffer, 4);

            if (family == AF_INET6)
            {
                var rowSize = Marshal.SizeOf<MIB_TCP6ROW_OWNER_PID>();
                for (var i = 0; i < rows; i++, ptr = IntPtr.Add(ptr, rowSize))
                {
                    var row = Marshal.PtrToStructure<MIB_TCP6ROW_OWNER_PID>(ptr);
                    if (ParsePort(row.LocalPort) == port && row.OwningPid != 0)
                        return (int)row.OwningPid;
                }
            }
            else
            {
                var rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();
                for (var i = 0; i < rows; i++, ptr = IntPtr.Add(ptr, rowSize))
                {
                    var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(ptr);
                    if (ParsePort(row.LocalPort) == port && row.OwningPid != 0)
                        return (int)row.OwningPid;
                }
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }

        return 0;
    }

    /// <summary>表里的端口是网络字节序，低 16 位才是端口号。</summary>
    static int ParsePort(uint value)
    {
        var raw = value & 0xFFFF;
        return (int)(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF));
    }
}