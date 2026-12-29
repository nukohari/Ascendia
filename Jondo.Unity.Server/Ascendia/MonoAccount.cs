using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// One account at a time per address (<see cref="ServerSettings.AccountsPerAddress"/>).
    /// </summary>
    /// <remarks>
    /// There is no list of locks to go stale. A place is held by the account's game session while it is in
    /// SessionRegistry, and SessionTeardown takes it out however the connection ended, once the character is
    /// saved. Binding the account and looking for another one happen under the registry's own gate
    /// (SessionRegistry.TryBindAccount), so two logins at the same moment cannot both pass.
    ///
    /// Asked in three places: at the launch, where the launcher can explain the refusal in words; when the
    /// client picks the server; and when it presents its ticket, which is the one that decides.
    /// </remarks>
    public static class MonoAccount
    {
        /// <summary>How long a launched client counts before it has connected: the game takes a while to open.</summary>
        internal static readonly TimeSpan OpeningTime = TimeSpan.FromMinutes(2);

        public static int Limit => ServerSettings.Current.AccountsPerAddress;

        /// <summary>One address under one name: IPv4 inside IPv6 as IPv4, and an IPv6 home by its /64 network.</summary>
        public static string Normalize(string? address)
        {
            if (!IPAddress.TryParse(address, out var ip)) return address?.Trim() ?? "";
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (ip.Equals(IPAddress.IPv6Loopback)) return IPAddress.Loopback.ToString();
            if (ip.AddressFamily != AddressFamily.InterNetworkV6) return ip.ToString();
            var bytes = ip.GetAddressBytes();
            Array.Clear(bytes, 8, 8);
            return new IPAddress(bytes) + "/64";
        }

        /// <summary>Whether the address already has as many other accounts connected as it may.</summary>
        public static bool IsTaken(string? address, long account)
        {
            string from = Normalize(address);
            if (Limit <= 0 || from.Length == 0) return false;
            // The server's own simulated players are nobody's second account.
            return SessionRegistry.All()
                .Where(s => s.IsAuthenticated && s.AccountId != account && !s.Quiet && Normalize(s.State.ClientIp) == from)
                .Select(s => s.AccountId).Distinct().Count() >= Limit;
        }

        /// <summary>
        /// Notices a client that vanished -- its computer went off, its network went away -- within a minute,
        /// so that its place is given back. A closed or crashed client is noticed at once.
        /// </summary>
        public static void WatchForSilence(Socket socket)
        {
            try
            {
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                Program.LogDebug($"[MonoAccount] No keep-alive on this socket: {ex.Message}");
            }
        }
    }
}
