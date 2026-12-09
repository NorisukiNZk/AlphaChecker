using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AlphaCheck.Core;

public sealed record UsbCameraDevice(string FriendlyName, string Pid, string UsbMode, string Status);

public sealed record CardPhotoItem(string Name, string Folder, string FullPath, long SizeBytes, DateTime ModifiedAt)
{
    public string MetaText => $"{Folder} | {FormatSize(SizeBytes)}";

    private static string FormatSize(long b) =>
        b >= 1024 * 1024 ? $"{b / (1024.0 * 1024.0):F1} MB" : b >= 1024 ? $"{b / 1024.0:F0} KB" : $"{b} B";
}

public sealed record MediaCardInfo(string Drive, string VolumeName, IReadOnlyList<CardPhotoItem> RecentPhotos)
{
    public string HeaderText => $"{Drive} ({VolumeName}) | {RecentPhotos.Count} foto terbaru";
}

public sealed record UsbScanResult(DateTime ScannedAt, IReadOnlyList<UsbCameraDevice> Cameras, IReadOnlyList<MediaCardInfo> Cards);

public static class UsbBridge
{
    private static readonly Dictionary<string, string> SonyPids = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0954"] = "Sony Alpha (Mass Storage / MTP)",
        ["0C7E"] = "Sony Alpha (PC Remote)",
        ["0CA7"] = "Sony ILCE-7M3 / A7R III",
        ["0CE4"] = "Sony ILCE-7RM4",
        ["0D54"] = "Sony ILCE-7SM3 / FX3",
        ["0DC6"] = "Sony ILCE-1",
        ["0DF1"] = "Sony ILCE-7M4",
        ["0E3F"] = "Sony ILCE-7RM5",
        ["0E85"] = "Sony ILCE-6700 / A7C II / A7CR",
        ["0E93"] = "Sony ZV-E1 / ZV-E10 II",
    };

    public static async Task<UsbScanResult> ScanAsync()
    {
        var cards = ScanMediaCards();
        var cameras = await ScanSonyUsbCamerasAsync();
        return new UsbScanResult(DateTime.Now, cameras, cards);
    }

    public static List<MediaCardInfo> ScanMediaCards()
    {
        var results = new List<MediaCardInfo>();
        foreach (var drv in DriveInfo.GetDrives())
        {
            try
            {
                if (!drv.IsReady) continue;
                if (drv.DriveType is not (DriveType.Removable or DriveType.Fixed)) continue;
                string root = drv.RootDirectory.FullName;
                bool isSonyCard =
                    Directory.Exists(Path.Combine(root, "PRIVATE", "SONY")) ||
                    Directory.Exists(Path.Combine(root, "AVF_INFO")) ||
                    (drv.DriveType == DriveType.Removable && Directory.Exists(Path.Combine(root, "DCIM")));
                if (!isSonyCard) continue;

                var photos = ListRecentPhotos(root);
                string vol = string.IsNullOrWhiteSpace(drv.VolumeLabel) ? "Kartu Memori Kamera" : drv.VolumeLabel;
                results.Add(new MediaCardInfo(drv.Name.TrimEnd('\\'), vol, photos));
            }
            catch
            {
                // Ignore transient or permission-protected volumes
            }
        }
        return results;
    }

    private static List<CardPhotoItem> ListRecentPhotos(string driveRoot)
    {
        string dcim = Path.Combine(driveRoot, "DCIM");
        if (!Directory.Exists(dcim)) return [];

        var list = new List<CardPhotoItem>();
        foreach (var dir in Directory.EnumerateDirectories(dcim))
        {
            string folderName = Path.GetFileName(dir);
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    string ext = Path.GetExtension(file);
                    if (!ext.Equals(".arw", StringComparison.OrdinalIgnoreCase) &&
                        !ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
                        !ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) &&
                        !ext.Equals(".hif", StringComparison.OrdinalIgnoreCase)) continue;

                    var fi = new FileInfo(file);
                    list.Add(new CardPhotoItem(fi.Name, folderName, fi.FullName, fi.Length, fi.LastWriteTime));
                }
            }
            catch { }
        }

        return list.OrderByDescending(p => p.ModifiedAt).Take(10).ToList();
    }

    private static async Task<List<UsbCameraDevice>> ScanSonyUsbCamerasAsync()
    {
        var list = new List<UsbCameraDevice>();
        const string cmd = "$d = Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -match 'VID_054C' } | Select-Object Class, FriendlyName, Status, InstanceId; if ($d) { $d | ConvertTo-Json -Compress } else { '[]' }";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{cmd}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return list;
            string output = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();

            output = output.Trim();
            if (string.IsNullOrEmpty(output) || output == "[]") return list;

            using var doc = JsonDocument.Parse(output);
            IEnumerable<JsonElement> elements = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray()
                : [doc.RootElement];

            foreach (var el in elements)
            {
                string cls = el.TryGetProperty("Class", out var cProp) ? cProp.GetString() ?? "" : "";
                string name = el.TryGetProperty("FriendlyName", out var nProp) ? nProp.GetString() ?? "" : "";
                string status = el.TryGetProperty("Status", out var sProp) ? sProp.GetString() ?? "Unknown" : "Unknown";
                string inst = el.TryGetProperty("InstanceId", out var iProp) ? iProp.GetString() ?? "" : "";

                var pidMatch = Regex.Match(inst, @"PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
                string pid = pidMatch.Success ? pidMatch.Groups[1].Value.ToUpperInvariant() : "-";
                string display = !string.IsNullOrWhiteSpace(name)
                    ? name
                    : SonyPids.GetValueOrDefault(pid, "Perangkat USB Sony");

                string mode = cls.Contains("WPD", StringComparison.OrdinalIgnoreCase)
                    ? "MTP / Portable Device"
                    : cls.Contains("Image", StringComparison.OrdinalIgnoreCase) || cls.Contains("Camera", StringComparison.OrdinalIgnoreCase)
                        ? "PC Remote / Imaging"
                        : "Mass Storage / USB";

                list.Add(new UsbCameraDevice(display, pid, mode, status));
            }
        }
        catch { }

        return list;
    }
}

public sealed record ServiceLogEntry(
    string Id,
    string CreatedAt,
    string Model,
    string UnitLabel,
    string EventType,
    int? ShutterCount,
    int? ReplacedAtCount,
    string SensorStatus,
    string Notes
)
{
    public string DateDisplay =>
        DateTime.TryParse(CreatedAt, out var dt) ? dt.ToString("dd MMM yyyy") : CreatedAt;

    public string EventDisplay =>
        EventType == "shutter_replacement" ? "Ganti Unit Shutter" : "Inspeksi QC";

    public string ShutterSummary
    {
        get
        {
            string baseStr = ShutterCount.HasValue ? ShutterCount.Value.ToString("N0") : "-";
            if (ShutterCount.HasValue && ReplacedAtCount.HasValue)
            {
                int post = Math.Max(0, ShutterCount.Value - ReplacedAtCount.Value);
                return $"{baseStr}\nPasca-ganti: {post:N0} (ganti di {ReplacedAtCount.Value:N0})";
            }
            if (ReplacedAtCount.HasValue) return $"{baseStr}\nGanti unit di {ReplacedAtCount.Value:N0}";
            return baseStr;
        }
    }
}

public sealed class ServiceLogStore
{
    private readonly string _filePath;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public ServiceLogStore(string filePath)
    {
        _filePath = filePath;
    }

    public List<ServiceLogEntry> LoadAll()
    {
        if (!File.Exists(_filePath)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<ServiceLogEntry>>(File.ReadAllText(_filePath), JsonOpts) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public ServiceLogEntry Add(
        string model,
        string unitLabel,
        string eventType,
        int? shutterCount,
        int? replacedAtCount,
        string sensorStatus,
        string notes)
    {
        var list = LoadAll();
        var item = new ServiceLogEntry(
            Id: $"qc_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Guid.NewGuid().ToString("N")[..5]}",
            CreatedAt: DateTime.Now.ToString("O"),
            Model: model.Trim(),
            UnitLabel: string.IsNullOrWhiteSpace(unitLabel) ? "Tanpa kode unit" : unitLabel.Trim(),
            EventType: eventType == "shutter_replacement" ? "shutter_replacement" : "inspection",
            ShutterCount: shutterCount,
            ReplacedAtCount: replacedAtCount,
            SensorStatus: string.IsNullOrWhiteSpace(sensorStatus) ? "Belum diuji" : sensorStatus.Trim(),
            Notes: notes.Trim()
        );
        list.Insert(0, item);
        SaveAll(list);
        return item;
    }

    public bool Remove(string id)
    {
        var list = LoadAll();
        int removed = list.RemoveAll(x => x.Id == id);
        if (removed == 0) return false;
        SaveAll(list);
        return true;
    }

    private void SaveAll(List<ServiceLogEntry> items)
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = $"{_filePath}.tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(items, JsonOpts));
        File.Move(tmp, _filePath, overwrite: true);
    }
}
