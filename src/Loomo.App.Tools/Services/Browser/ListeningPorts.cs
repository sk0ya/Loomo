using System.Net;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// TCP のポートで待ち受けているプロセスの PID（ブラウザサポート §41：localhost のページ → それを動かしているターミナルのタブ）。
/// <c>netstat -ano</c> を起こして読む代わりに、同じ表を <c>GetExtendedTcpTable</c> で直接引く（子プロセスを起こさない・速い）。
/// IPv4 と IPv6 の両方を見る（Vite は既定で <c>::1</c> だけで待ち受ける）。
/// </summary>
internal static class ListeningPorts
{
    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidListener = 3;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);

    /// <summary>そのポートで待ち受けているプロセス（無ければ空）。</summary>
    public static IReadOnlyList<int> OwnersOf(int port)
    {
        return Rows().Where(row => row.Port == port).Select(row => row.Pid).Distinct().ToList();
    }

    /// <summary><c>localhost</c> で繋がる待ち受けの全部（ループバックか、全部のアドレスで待っているもの）。</summary>
    public static IReadOnlyList<(int Port, int Pid)> ReachableFromLocalhost()
        => Rows().Where(row => row.Address.Equals(IPAddress.Any) || row.Address.Equals(IPAddress.IPv6Any) || IPAddress.IsLoopback(row.Address))
            .Select(row => (row.Port, row.Pid)).Distinct().ToList();

    private static List<(IPAddress Address, int Port, int Pid)> Rows()
    {
        var rows = new List<(IPAddress, int, int)>();
        Collect(AfInet, rowSize: 24, addressOffset: 4, addressSize: 4, portOffset: 8, pidOffset: 20, rows);
        Collect(AfInet6, rowSize: 56, addressOffset: 0, addressSize: 16, portOffset: 20, pidOffset: 52, rows);
        return rows;
    }

    private static void Collect(int family, int rowSize, int addressOffset, int addressSize, int portOffset, int pidOffset,
        List<(IPAddress, int, int)> rows)
    {
        var size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, TcpTableOwnerPidListener, 0);
        if (size <= 0)
            return;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, false, family, TcpTableOwnerPidListener, 0) != 0)
                return;
            var count = Marshal.ReadInt32(buffer);
            for (var i = 0; i < count; i++)
            {
                var row = buffer + 4 + i * rowSize;
                var address = new byte[addressSize];
                Marshal.Copy(row + addressOffset, address, 0, addressSize);
                rows.Add((new IPAddress(address), NetworkPort(Marshal.ReadInt32(row + portOffset)), Marshal.ReadInt32(row + pidOffset)));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>表のポートはネットワークバイト順で下位 16 ビットに入っている。</summary>
    internal static int NetworkPort(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);
}
