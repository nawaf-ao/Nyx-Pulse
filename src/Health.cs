using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// Synchronous snapshot for a background worker. No shared state or resident poller.
public static partial class Health
{
    const string Missing = "\u2014", Celsius = " \u00b0C";
    const string Storage = @"root\Microsoft\Windows\Storage";

    static void Query(string scope, string query, Action<ManagementObject> read)
    {
        try
        {
            using (var search = new ManagementObjectSearcher(scope, query))
            {
                search.Options.Timeout = TimeSpan.FromSeconds(2);
                search.Options.Rewindable = false;
                using (var results = search.Get()) foreach (ManagementObject row in results) using (row)
                {
                    try
                    {
                        read(row);
                    }
                    catch (Exception)
                    { /* partial row */
                    }
                }
            }
        }
        catch (Exception)
        { /* Optional namespace, driver or permission missing. */
        }
    }

    sealed class CpuReading
    {
        int rank;
        double degrees;
        public void Add(string label, string id, double value)
        {
            if (!(value > 0 && value < 150))
                return;
            string name = label.ToLowerInvariant();
            if (name.Contains("gpu") || name.Contains("distance") || name.Contains("tjmax") ||
                (!name.Contains("cpu") && !id.ToLowerInvariant().Contains("cpu")))
                return;
            int score = name.Contains("package") || name.Contains("tdie") ? 3
                        : name.Contains("core") || name.Contains("tctl")  ? 2
                        : name == "cpu"                                   ? 1
                                                                          : 0;
            if (score > rank || (rank == score && value > degrees))
            {
                rank = score;
                degrees = value;
            }
        }
        public string Text
        {
            get {
                return rank == 0 ? Missing : degrees.ToString("0", CultureInfo.InvariantCulture) + Celsius;
            }
        }
    }

    public static string CpuTemp()
    {
        var reading = new CpuReading();
        foreach (string ns in new[] { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" })
        {
            Query(ns, "SELECT Name, Identifier, Value FROM Sensor WHERE SensorType='Temperature'",
                  delegate(ManagementObject s) {
                      reading.Add(Convert.ToString(s["Name"]), Convert.ToString(s["Identifier"]),
                                  Convert.ToDouble(s["Value"]));
                  });
            if (reading.Text != Missing)
                return reading.Text;
        }
        foreach (string key in new[] { @"Software\HWiNFO64\Sensors", @"Software\HWiNFO32\Sensors" })
            try
            {
                using (RegistryKey sensors = Registry.CurrentUser.OpenSubKey(key))
                {
                    if (sensors == null)
                        continue;
                    foreach (string field in sensors.GetValueNames())
                    {
                        if (!Regex.IsMatch(field, @"^Label\d+$"))
                            continue;
                        string raw = Convert.ToString(sensors.GetValue("Value" + field.Substring(5)));
                        Match m = Regex.Match(raw, @"^\s*(\d+(?:[.,]\d+)?)\s*\u00b0?\s*([CF])\s*$");
                        if (!m.Success)
                            continue;
                        double t = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                        reading.Add(Convert.ToString(sensors.GetValue(field)), "",
                                    m.Groups[2].Value == "F" ? (t - 32) / 1.8 : t);
                    }
                }
            }
            catch (Exception)
            {
            }
        return reading.Text;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint mode,
                                            uint flags, IntPtr template);
    [DllImport("kernel32.dll")]
    static extern bool DeviceIoControl(SafeFileHandle handle, uint code, int[] query, int size, [Out] byte[] reply,
                                       int capacity, out int length, IntPtr overlapped);

    sealed class Disk
    {
        public string Status = Missing, Smart, Wear, Temp;
        public bool Nvme, Hdd;
        public void Temperature(int c)
        {
            if (c > 0 && c < 150)
                Temp = c + Celsius;
        }

        public void Probe(int number)
        {
            // Zero desired access: only IOCTL_STORAGE_QUERY_PROPERTY, never raw disk I/O.
            using (var h = CreateFile(@"\\.\PhysicalDrive" + number, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid)
                    return;
                byte[] reply = new byte[560];
                int size;
                // StorageDeviceProtocolSpecificProperty, NVMe log page 02 (SMART).
                int[] q = { 50, 0, 3, 2, 2, 0, 40, 512, 0, 0, 0, 0 };
                if (Nvme && DeviceIoControl(h, 0x2d1400, q, q.Length * 4, reply, reply.Length, out size, IntPtr.Zero) &&
                    size >= 560 && BitConverter.ToInt32(reply, 0) == 48 && BitConverter.ToInt32(reply, 24) == 40 &&
                    BitConverter.ToInt32(reply, 28) >= 512 && reply[51] <= 100 && (reply[51] > 0 || reply[48] != 0))
                {
                    Smart = reply[48] == 0 ? "OK" : "warning 0x" + reply[48].ToString("X2");
                    Temperature(BitConverter.ToUInt16(reply, 49) - 273);
                    Wear = reply[53] + "%";
                }
                // StorageDeviceTemperatureProperty: first temperature descriptor.
                if (Temp == null &&
                    DeviceIoControl(h, 0x2d1400, new int[] { 52, 0, 0 }, 12, reply, reply.Length, out size,
                                    IntPtr.Zero) &&
                    size >= 28 && BitConverter.ToUInt16(reply, 12) > 0)
                    Temperature(BitConverter.ToInt16(reply, 26));
            }
        }
    }

    static SortedDictionary<int, Disk> ReadPhysical()
    {
        var disks = new SortedDictionary<int, Disk>();
        Query(Storage, "SELECT DeviceId, HealthStatus, MediaType, BusType FROM MSFT_PhysicalDisk",
              delegate(ManagementObject row) {
                  int id = int.Parse(row["DeviceId"].ToString());
                  string state = Convert.ToString(row["HealthStatus"]);
                  disks[id] = new Disk { Status = state == "0"   ? "healthy"
                                                  : state == "1" ? "warning"
                                                  : state == "2" ? "unhealthy"
                                                                 : Missing,
                                         Nvme = Convert.ToString(row["BusType"]) == "17",
                                         Hdd = Convert.ToString(row["MediaType"]) == "3" };
              });
        var instances = new Dictionary<string, Disk>(StringComparer.OrdinalIgnoreCase);
        Query(@"root\cimv2", "SELECT Index,PNPDeviceID,Status FROM Win32_DiskDrive", delegate(ManagementObject row) {
            int id = Convert.ToInt32(row["Index"]);
            if (!disks.ContainsKey(id))
                disks[id] = new Disk { Status = Convert.ToString(row["Status"]) };
            instances[row["PNPDeviceID"].ToString()] = disks[id];
            disks[id].Probe(id);
        });
        Query(Storage, "SELECT DeviceId,Temperature,Wear FROM MSFT_StorageReliabilityCounter",
              delegate(ManagementObject row) {
                  Disk disk;
                  if (!disks.TryGetValue(int.Parse(row["DeviceId"].ToString()), out disk))
                      return;
                  if (disk.Temp == null)
                      disk.Temperature(Convert.ToInt32(row["Temperature"]));
                  if (!disk.Hdd && disk.Wear == null && row["Wear"] != null && Convert.ToInt32(row["Wear"]) <= 100)
                      disk.Wear = row["Wear"] + "%";
              });
        Query(@"root\wmi",
              "SELECT InstanceName,PredictFailure FROM MSStorageDriver_FailurePredictStatus WHERE Active=TRUE",
              delegate(ManagementObject row) {
                  Disk d;
                  if (instances.TryGetValue(Regex.Replace(row["InstanceName"].ToString(), @"_\d+$", ""), out d) &&
                      row["PredictFailure"] is bool && (d.Smart == null || (bool)row["PredictFailure"]))
                      d.Smart = (bool)row["PredictFailure"] ? "failure predicted" : "no failure predicted";
              });
        return disks;
    }

    static string Disks()
    {
        return Pulse.ProbeDisks().detail;
    }

    static string Nvidia()
    {
        string exe = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        if (!File.Exists(exe))
            exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                               @"NVIDIA Corporation\NVSMI\nvidia-smi.exe");
        if (!File.Exists(exe))
            return Missing;
        var xml = new StringBuilder();
        using (var p = new Process())
        {
            p.StartInfo = new ProcessStartInfo(exe, "-q -x") { CreateNoWindow = true, UseShellExecute = false,
                                                               RedirectStandardOutput = true };
            p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null)
                    xml.AppendLine(e.Data);
            };
            p.Start();
            p.BeginOutputReadLine();
            if (!p.WaitForExit(3000))
            {
                p.Kill();
                return Missing;
            }
            p.WaitForExit(); // drain asynchronous output
            if (p.ExitCode != 0)
                return Missing;
        }
        var doc = new XmlDocument { XmlResolver = null };
        using (var reader =
                   XmlReader.Create(new StringReader(xml.ToString()),
                                    new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }))
            doc.Load(reader);
        if (doc.SelectSingleNode("/nvidia_smi_log/gpu/processes") == null)
            return Missing;
        var apps = new List<string>();
        int mixed = 0;
        foreach (XmlNode item in doc.SelectNodes("//processes/process_info"))
        {
            string type = item["type"].InnerText.Trim();
            if (!type.Contains("C") && !type.Contains("M"))
                continue;
            string name = Path.GetFileName(item["process_name"].InnerText.Trim());
            // WDDM lists ordinary desktop apps as C+G. Don't label them AI.
            if (type.Contains("G") &&
                !Regex.IsMatch(name, "ollama|llama|python|torch|vllm|lm studio|comfyui|kobold|whisper|tensorrt|onnx",
                               RegexOptions.IgnoreCase))
            {
                mixed++;
                continue;
            }
            string mem = item["used_memory"] == null ? "" : item["used_memory"].InnerText.Trim();
            apps.Add(name + (Regex.IsMatch(mem, @"^\d+ MiB$") ? " (" + mem + ")" : ""));
        }
        return (apps.Count == 0 ? "none identified" : string.Join(", ", apps)) +
               (mixed == 0 ? "" : " | other mixed graphics/compute: " + mixed);
    }

    static string Optional(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return Missing;
        }
    }

    public static string Report()
    {
        return string.Join(Environment.NewLine, "CPU temperature: " + CpuTemp(), Optional(Disks),
                           "NVIDIA compute: " + Optional(Nvidia));
    }
}