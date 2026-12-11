using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;

namespace NetFix.Services;

internal sealed class TrafficMonitor
{
    internal readonly record struct Counters(long Received, long Sent, long Timestamp);
    private Dictionary<string, Counters> _last = new();

    public void Reset() => _last.Clear();

    public static Dictionary<string, Counters> Read()
    {
        var routed = new Dictionary<string, Counters>();
        var local = new Dictionary<string, Counters>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up ||
                adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;
            try
            {
                // NDIS filter interfaces mirror the phone's counters but have no IP of their own.
                var ip = adapter.GetIPProperties();
                if (ip.UnicastAddresses.Count == 0) continue;
                var stats = adapter.GetIPStatistics();
                var sample = new Counters(stats.BytesReceived, stats.BytesSent, Stopwatch.GetTimestamp());
                bool gateway = ip.GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any));
                (gateway ? routed : local)[adapter.Id] = sample;
            }
            catch (Exception ex) when (ex is NetworkInformationException or InvalidOperationException or NotSupportedException)
            {
                // The device may have disconnected during enumeration.
            }
        }
        return routed.Count != 0 ? routed : local;
    }

    public (double Down, double Up)? Accept(Dictionary<string, Counters> current)
    {
        double down = 0, up = 0;
        bool measured = false;
        foreach (var (id, value) in current)
        {
            if (!_last.TryGetValue(id, out var previous)) continue;
            var seconds = Stopwatch.GetElapsedTime(previous.Timestamp, value.Timestamp).TotalSeconds;
            if (seconds <= 0 || seconds > 12 || value.Received < previous.Received || value.Sent < previous.Sent) continue;
            down += (value.Received - previous.Received) * 8.0 / seconds;
            up += (value.Sent - previous.Sent) * 8.0 / seconds;
            measured = true;
        }
        _last = current;
        return measured ? (down, up) : null;
    }

    public static (string Number, string Unit) Format(double? bits)
    {
        if (bits is not double rate) return ("–", "Мбит/с");
        if (rate == 0) return ("0", "Кбит/с");
        if (rate < 999.5) return (Math.Max(1, Math.Round(rate)).ToString("0"), "бит/с");
        var (scale, unit) = rate switch
        {
            < 999_500 => (1e3, "Кбит/с"),
            < 999_500_000 => (1e6, "Мбит/с"),
            _ => (1e9, "Гбит/с")
        };
        var number = rate / scale;
        return (number.ToString(number >= 100 ? "0" : "0.0"), unit);
    }
}
