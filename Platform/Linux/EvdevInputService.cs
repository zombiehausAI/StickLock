using System.Security.Cryptography;
using System.Text;
using StickLock.Models;

namespace StickLock.Services;

/// <summary>
/// Linux joystick enumeration. Reads sysfs and the udev database (no device nodes are opened, so no special
/// permissions are required) and presents the same <see cref="DirectInputDevice"/> model the rest of the app uses.
///
/// Slot order follows the kernel joydev index (js0, js1, ...), which is the stable order Linux hands to SDL and,
/// through winebus, to Wine's DirectInput. Product GUIDs use the same VID/PID layout as Windows/Wine
/// ({PPPPVVVV-0000-0000-0000-504944564944}) so they match the "Product" values stored in actionmaps.xml.
/// </summary>
public class EvdevInputService : IDirectInputService, IDisposable {
    private readonly object _lock = new();
    private readonly string _sysInputRoot;
    private readonly string _udevDataRoot;
    private List<DirectInputDevice> _currentDevices = new();

    public IReadOnlyList<DirectInputDevice> CurrentDevices {
        get {
            lock (_lock) {
                return _currentDevices.ToList();
            }
        }
    }

    public event Action<IReadOnlyList<DirectInputDevice>>? DevicesRefreshed;

    public EvdevInputService() : this("/sys/class/input", "/run/udev/data") {
    }

    public EvdevInputService(string sysInputRoot, string udevDataRoot) {
        _sysInputRoot = sysInputRoot;
        _udevDataRoot = udevDataRoot;
        RefreshDevices();
    }

    public IReadOnlyList<DirectInputDevice> RefreshDevices() {
        lock (_lock) {
            var found = new List<(int Order, DirectInputDevice Device)>();

            try {
                foreach (var dir in Directory.EnumerateDirectories(_sysInputRoot, "event*")) {
                    var eventName = Path.GetFileName(dir);
                    if (!int.TryParse(eventName.AsSpan(5), out var eventNum)) {
                        continue;
                    }

                    var device = TryReadDevice(dir, eventNum, out var joyIndex);
                    if (device != null) {
                        // joydev index first, then devices that only have an event node (sorted after, by event number)
                        found.Add((joyIndex >= 0 ? joyIndex : 10_000 + eventNum, device));
                    }
                }
            } catch {
                // sysfs unavailable; return whatever we gathered
            }

            var result = new List<DirectInputDevice>();
            var slot = 1;
            foreach (var (_, device) in found.OrderBy(f => f.Order)) {
                device.SlotIndex = slot++;
                result.Add(device);
            }

            _currentDevices = result;
            DevicesRefreshed?.Invoke(result);
            return result;
        }
    }

    public Task<IReadOnlyList<DirectInputDevice>> RefreshDevicesAsync() {
        return Task.Run(() => RefreshDevices());
    }

    private DirectInputDevice? TryReadDevice(string eventDir, int eventNum, out int joyIndex) {
        joyIndex = -1;
        var deviceDir = Path.Combine(eventDir, "device");
        if (!Directory.Exists(deviceDir)) {
            return null;
        }

        // The kernel creates a jsN directory under the input device when joydev has claimed it.
        foreach (var d in Directory.EnumerateDirectories(deviceDir, "js*")) {
            if (int.TryParse(Path.GetFileName(d).AsSpan(2), out var js)) {
                joyIndex = js;
                break;
            }
        }

        var udev = ReadUdevProperties(eventDir);
        var isJoystick = joyIndex >= 0
                         || (udev.TryGetValue("ID_INPUT_JOYSTICK", out var flag) && flag == "1");
        if (!isJoystick) {
            return null;
        }

        var vendor = ParseHex(ReadFirstLine(Path.Combine(deviceDir, "id", "vendor")));
        var product = ParseHex(ReadFirstLine(Path.Combine(deviceDir, "id", "product")));
        if (vendor == 0 && udev.TryGetValue("ID_VENDOR_ID", out var vid)) {
            vendor = ParseHex(vid);
        }
        if (product == 0 && udev.TryGetValue("ID_MODEL_ID", out var pid)) {
            product = ParseHex(pid);
        }

        var name = ResolveProductName(deviceDir, udev, eventNum);
        var physOrUniq = FirstNonEmpty(
            ReadFirstLine(Path.Combine(deviceDir, "uniq")),
            ReadFirstLine(Path.Combine(deviceDir, "phys")),
            udev.GetValueOrDefault("ID_PATH"),
            $"event{eventNum}");

        return new DirectInputDevice {
            ProductName = name,
            ProductGuid = MakeProductGuid(vendor, product),
            InstanceGuid = MakeInstanceGuid(vendor, product, physOrUniq!)
        };
    }

    /// <summary>The Windows/Wine layout: PID in the high word, VID in the low word, then the fixed "PIDVID" suffix.</summary>
    public static Guid MakeProductGuid(int vendorId, int productId) {
        return Guid.Parse($"{productId & 0xFFFF:x4}{vendorId & 0xFFFF:x4}-0000-0000-0000-504944564944");
    }

    /// <summary>A stable per-port identity: identical sticks on different USB ports get different instance GUIDs.</summary>
    public static Guid MakeInstanceGuid(int vendorId, int productId, string physicalIdentity) {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes($"{vendorId:x4}:{productId:x4}:{physicalIdentity}"));
        return new Guid(hash);
    }

    private string ResolveProductName(string deviceDir, Dictionary<string, string> udev, int eventNum) {
        // Prefer the USB product string (what Windows and Wine report), found on an ancestor of the input device.
        // sysfs is full of relative symlinks, so resolve the physical path first and then walk up from there.
        try {
            var real = RealPath(deviceDir);
            for (var node = real == null ? null : new DirectoryInfo(real).Parent; node != null; node = node.Parent) {
                var productFile = Path.Combine(node.FullName, "product");
                if (File.Exists(productFile)) {
                    var usbName = ReadFirstLine(productFile);
                    if (!string.IsNullOrWhiteSpace(usbName)) {
                        return usbName.Trim();
                    }
                }
                if (node.Name == "devices") {
                    break;
                }
            }
        } catch {
            // fall through
        }

        var sysName = ReadFirstLine(Path.Combine(deviceDir, "name"));
        if (!string.IsNullOrWhiteSpace(sysName)) {
            return sysName.Trim();
        }

        if (udev.TryGetValue("ID_MODEL", out var model) && !string.IsNullOrWhiteSpace(model)) {
            return model.Replace('_', ' ').Trim();
        }

        return $"Joystick #{eventNum}";
    }

    private Dictionary<string, string> ReadUdevProperties(string eventDir) {
        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        var dev = ReadFirstLine(Path.Combine(eventDir, "dev")); // "13:80"
        if (string.IsNullOrWhiteSpace(dev)) {
            return props;
        }

        try {
            var file = Path.Combine(_udevDataRoot, "c" + dev.Trim());
            if (!File.Exists(file)) {
                return props;
            }

            foreach (var line in File.ReadLines(file)) {
                if (!line.StartsWith("E:", StringComparison.Ordinal)) {
                    continue;
                }
                var eq = line.IndexOf('=');
                if (eq > 2) {
                    props[line[2..eq]] = line[(eq + 1)..];
                }
            }
        } catch {
            // ignore unreadable udev data
        }

        return props;
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "realpath", SetLastError = true)]
    private static extern IntPtr RealPathNative([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path, IntPtr resolved);

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "free")]
    private static extern void FreeNative(IntPtr ptr);

    private static string? RealPath(string path) {
        var ptr = RealPathNative(path, IntPtr.Zero);
        if (ptr == IntPtr.Zero) {
            return null;
        }

        try {
            return System.Runtime.InteropServices.Marshal.PtrToStringUTF8(ptr);
        } finally {
            FreeNative(ptr);
        }
    }

    private static string? ReadFirstLine(string path) {
        try {
            return File.Exists(path) ? File.ReadLines(path).FirstOrDefault()?.Trim() : null;
        } catch {
            return null;
        }
    }

    private static int ParseHex(string? s) {
        return int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : 0;
    }

    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    public void Dispose() {
    }
}
