using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class Links
{
    // MIB_TCPROW_OWNER_PID begins with MIB_TCPROW. All address/port
    // fields stay in native table representation; no endpoints are logged.
    [StructLayout(LayoutKind.Sequential)]
    private struct Flow
    {
        public uint State, Local, LocalPort, Remote, RemotePort, Pid;
    }

    // TCP_ESTATS_DATA_ROD_v0, x64. Only the first three fields are used.
    [StructLayout(LayoutKind.Sequential, Size = 96)]
    private struct Data
    {
        public ulong Sent, Segments, Received;
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int bytes, int sorted, int family, int tableClass,
                                                   int reserved);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetPerTcpConnectionEStats(ref Flow row, int type, out byte enabled, int rwVersion,
                                                         int rwSize, IntPtr ros, int rosVersion, int rosSize,
                                                         out Data data, int rodVersion, int rodSize);

    private static List<Flow> Connections()
    {
        int bytes = 0, stride = Marshal.SizeOf(typeof(Flow));
        for (int attempt = 0; attempt < 4; attempt++)
        {
            int capacity = bytes;
            IntPtr table = capacity == 0 ? IntPtr.Zero : Marshal.AllocHGlobal(capacity);
            try
            {
                // AF_INET, TCP_TABLE_OWNER_PID_CONNECTIONS
                uint status = GetExtendedTcpTable(table, ref bytes, 0, 2, 4, 0);
                if (status == 122)
                    continue; // table may grow between calls
                if (status != 0 || capacity < 4)
                    return null;
                int count = Marshal.ReadInt32(table);
                if (count < 0 || count > (capacity - 4) / stride)
                    return null;
                var rows = new List<Flow>();
                for (int i = 0; i < count; i++)
                {
                    Flow f = (Flow)Marshal.PtrToStructure(IntPtr.Add(table, 4 + i * stride), typeof(Flow));
                    if (f.State == 5 && f.Pid != 0 && (f.Remote & 255) != 127)
                        rows.Add(f);
                }
                return rows;
            }
            finally
            {
                if (table != IntPtr.Zero)
                    Marshal.FreeHGlobal(table);
            }
        }
        return null;
    }

    private struct Sample
    {
        public Data Bytes;
        public long Tick;
    }

    private static bool Read(Flow flow, out Sample sample)
    {
        sample = new Sample();
        byte enabled;
        // TcpConnectionEstatsData. Never enable counters or trust disabled data.
        uint status = GetPerTcpConnectionEStats(ref flow, 1, out enabled, 0, 1, IntPtr.Zero, 0, 0, out sample.Bytes, 0,
                                                Marshal.SizeOf(typeof(Data)));
        sample.Tick = Stopwatch.GetTimestamp();
        return status == 0 && enabled != 0;
    }

    private sealed class Rate
    {
        public double Down, Up;
    }
    private const string Fallback = "Open Resource Monitor > Network for per-app traffic.";

    public static string Report()
    {
        try
        {
            var rows = Connections();
            if (rows == null)
                return "TCP table unavailable. " + Fallback;
            if (rows.Count == 0)
                return "No established non-loopback IPv4 TCP connections. " + Fallback;
            var start = new Dictionary<Flow, Sample>();
            Sample a, b;
            foreach (Flow flow in rows)
                if (Read(flow, out a))
                    start[flow] = a;
            if (start.Count == 0)
                return "Per-app TCP counters disabled or unavailable. " + Fallback;

            Thread.Sleep(1000);
            var end = Connections();
            if (end == null)
                return "TCP table unavailable. " + Fallback;
            var rates = new Dictionary<uint, Rate>();
            int matched = 0;
            foreach (Flow flow in end)
            {
                if (!start.TryGetValue(flow, out a) || !Read(flow, out b))
                    continue;
                double seconds = (b.Tick - a.Tick) / (double)Stopwatch.Frequency;
                if (seconds <= 0 || b.Bytes.Sent < a.Bytes.Sent || b.Bytes.Received < a.Bytes.Received)
                    continue;
                matched++;
                Rate rate;
                if (!rates.TryGetValue(flow.Pid, out rate))
                    rates[flow.Pid] = rate = new Rate();
                rate.Down += (b.Bytes.Received - a.Bytes.Received) / seconds;
                rate.Up += (b.Bytes.Sent - a.Bytes.Sent) / seconds;
            }
            if (matched == 0)
                return "No comparable TCP samples. " + Fallback;
            var text = new StringBuilder();
            text.AppendFormat("IPv4 TCP payload only | {0}/{1} initial connections sampled\r\n", matched, rows.Count);
            text.AppendLine("Excludes UDP, loopback and short-lived flows. Includes retransmits.");
            bool active = false;
            foreach (var item in rates.OrderByDescending(x => x.Value.Down + x.Value.Up))
            {
                Rate rate = item.Value;
                if (rate.Down + rate.Up == 0)
                    continue;
                active = true;
                string name = "Process";
                try
                {
                    using (var p = Process.GetProcessById((int)item.Key)) name = p.ProcessName;
                }
                catch (ArgumentException)
                {
                }
                catch (InvalidOperationException)
                {
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
                text.AppendFormat("{0} ({1})  down {2:N0} B/s  up {3:N0} B/s\r\n", name, item.Key, rate.Down, rate.Up);
            }
            if (!active)
                text.AppendLine("No payload change on sampled connections.");
            return text.Append(Fallback).ToString();
        }
        catch (Exception)
        {
            return "Per-app network rates unavailable. " + Fallback;
        }
    }

    [StructLayout(LayoutKind.Sequential, Size = 56)]
    private struct Route
    {
        public uint Destination, Mask, Policy, NextHop;
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetBestRoute(uint destination, uint source, out Route route);

    private static string Probe(IPAddress address)
    {
        const int attempts = 4;
        int replies = 0, errors = 0;
        long total = 0;
        long previous = -1, jitter = 0;
        try
        {
            using (var ping = new Ping())
            {
                for (int i = 0; i < attempts; i++)
                {
                    if (i > 0)
                        Thread.Sleep(150);
                    try
                    {
                        PingReply reply = ping.Send(address, 900);
                        if (reply.Status == IPStatus.Success)
                        {
                            if (previous >= 0)
                                jitter += Math.Abs(reply.RoundtripTime - previous);
                            previous = reply.RoundtripTime;
                            replies++;
                            total += reply.RoundtripTime;
                        }
                    }
                    catch (PingException)
                    {
                        errors++;
                    }
                }
            }
        }
        catch (Exception)
        {
            return address + "  ICMP unavailable";
        }
        int sent = attempts - errors;
        if (sent == 0)
            return address + "  ICMP unavailable";
        string latency = replies == 0 ? "no replies" : (total / (double)replies).ToString("0.#") + " ms avg";
        if (replies > 1)
            latency += " · " + (jitter / (double)(replies - 1)).ToString("0.#") + " ms jitter";
        return String.Format("{0}  {1}  |  {2}/{3} replies, {4:0.#}% loss", address, latency, replies, sent,
                             100.0 * (sent - replies) / sent) +
               (errors == 0 ? "" : ", probe errors: " + errors);
    }

    public static string Quality()
    {
        IPAddress internet = IPAddress.Parse("1.1.1.1");
        string gateway = "no IPv4 gateway on selected route";
        try
        {
            Route route;
            if (GetBestRoute(BitConverter.ToUInt32(internet.GetAddressBytes(), 0), 0, out route) == 0 &&
                route.NextHop != 0)
                gateway = Probe(new IPAddress(route.NextHop));
        }
        catch (Exception)
        {
            gateway = "gateway unavailable";
        }
        return "Gateway  " + gateway + "\r\nInternet  " + Probe(internet) + "\r\nICMP replies may be filtered.";
    }
}