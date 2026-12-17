using StickLock.Services;

namespace StickLock.Tests;

public class LinuxPlatformTests : IDisposable {
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"sticklock_linux_{Guid.NewGuid():N}");

    public LinuxPlatformTests() {
        Directory.CreateDirectory(_root);
    }

    public void Dispose() {
        try {
            Directory.Delete(_root, true);
        } catch { }
    }

    // --- fake sysfs/udev helpers -------------------------------------------------------------------------

    private void AddInputDevice(int eventNum, string name, string vendor, string product, int? jsIndex, bool udevJoystick,
        string phys = "usb-0000:00:14.0-1/input0") {
        var sys = Path.Combine(_root, "sys");
        var dev = Path.Combine(sys, $"event{eventNum}", "device");
        Directory.CreateDirectory(Path.Combine(dev, "id"));
        File.WriteAllText(Path.Combine(sys, $"event{eventNum}", "dev"), $"13:{64 + eventNum}\n");
        File.WriteAllText(Path.Combine(dev, "name"), name + "\n");
        File.WriteAllText(Path.Combine(dev, "phys"), phys + "\n");
        File.WriteAllText(Path.Combine(dev, "id", "vendor"), vendor + "\n");
        File.WriteAllText(Path.Combine(dev, "id", "product"), product + "\n");
        if (jsIndex != null) {
            Directory.CreateDirectory(Path.Combine(dev, $"js{jsIndex}"));
        }
        var udev = Path.Combine(_root, "udev");
        Directory.CreateDirectory(udev);
        File.WriteAllText(Path.Combine(udev, $"c13:{64 + eventNum}"),
            "I:1\n" + (udevJoystick ? "E:ID_INPUT=1\nE:ID_INPUT_JOYSTICK=1\n" : "E:ID_INPUT=1\nE:ID_INPUT_KEYBOARD=1\n"));
    }

    private EvdevInputService CreateService() => new(Path.Combine(_root, "sys"), Path.Combine(_root, "udev"));

    // --- tests ------------------------------------------------------------------------------------------

    [Fact]
    public void ProductGuid_UsesWindowsPidVidLayout() {
        // VKB (VID 0x231D) Gladiator, PID 0x0200 -> the value stored in Star Citizen's actionmaps.xml.
        Assert.Equal(Guid.Parse("0200231D-0000-0000-0000-504944564944"), EvdevInputService.MakeProductGuid(0x231D, 0x0200));
    }

    [Fact]
    public void InstanceGuid_IsStableAndDiffersPerPort() {
        var a1 = EvdevInputService.MakeInstanceGuid(0x231D, 0x0200, "usb-1/input0");
        var a2 = EvdevInputService.MakeInstanceGuid(0x231D, 0x0200, "usb-1/input0");
        var b = EvdevInputService.MakeInstanceGuid(0x231D, 0x0200, "usb-2/input0");
        Assert.Equal(a1, a2);
        Assert.NotEqual(a1, b);
    }

    [Fact]
    public void RefreshDevices_OrdersByJoydevIndex_AndSkipsNonJoysticks() {
        AddInputDevice(5, "Some Keyboard", "046d", "c31c", null, udevJoystick: false);
        AddInputDevice(16, "VKBsim Gladiator Right", "231d", "0200", jsIndex: 1, udevJoystick: true, phys: "usb-a/input0");
        AddInputDevice(17, "VKBsim Gladiator Left", "231d", "0201", jsIndex: 0, udevJoystick: true, phys: "usb-b/input0");

        var devices = CreateService().RefreshDevices();

        Assert.Equal(2, devices.Count);
        Assert.Equal("VKBsim Gladiator Left", devices[0].ProductName);
        Assert.Equal(1, devices[0].SlotIndex);
        Assert.Equal("js1", devices[0].SlotName);
        Assert.Equal("VKBsim Gladiator Right", devices[1].ProductName);
        Assert.Equal(Guid.Parse("0200231D-0000-0000-0000-504944564944"), devices[1].ProductGuid);
        Assert.NotEqual(devices[0].InstanceGuid, devices[1].InstanceGuid);
    }

    [Fact]
    public void RefreshDevices_IncludesUdevJoystickWithoutJoydevNode_AfterJoydevOnes() {
        AddInputDevice(3, "Event Only Pad", "28de", "11ff", null, udevJoystick: true, phys: "usb-c/input0");
        AddInputDevice(9, "Stick", "231d", "0200", jsIndex: 0, udevJoystick: true, phys: "usb-d/input0");

        var devices = CreateService().RefreshDevices();

        Assert.Equal(new[] { "Stick", "Event Only Pad" }, devices.Select(d => d.ProductName).ToArray());
    }

    [Fact]
    public void RefreshDevices_ReturnsEmpty_WhenSysfsMissing() {
        var service = new EvdevInputService(Path.Combine(_root, "nope"), Path.Combine(_root, "nope2"));
        Assert.Empty(service.RefreshDevices());
    }

    [Fact]
    public void WinePrefixLocator_FindsPrefixesAndTranslatesWindowsPaths() {
        if (!OperatingSystem.IsLinux()) {
            return;
        }

        var home = Path.Combine(_root, "home");
        var prefix = Path.Combine(home, "Games", "star-citizen");
        Directory.CreateDirectory(Path.Combine(prefix, "drive_c", "windows"));
        Directory.CreateDirectory(Path.Combine(prefix, "drive_c", "users", "wineuser", "AppData", "Local", "Foo"));
        File.WriteAllText(Path.Combine(prefix, "system.reg"), "");
        // A directory that merely looks similar must not be detected.
        Directory.CreateDirectory(Path.Combine(home, "Games", "not-a-prefix", "docs"));

        var prefixes = WinePrefixLocator.FindPrefixes(home);
        Assert.Contains(prefix, prefixes);
        Assert.DoesNotContain(Path.Combine(home, "Games", "not-a-prefix"), prefixes);

        var users = WinePrefixLocator.GetPrefixUserDirs(prefix);
        Assert.Contains(users, u => u.EndsWith("wineuser"));
    }

    [Theory]
    [InlineData("StarCitizen", "StarCitizen")]
    [InlineData("StarCitizen.exe", "StarCitizen")]
    public void GameProcess_DoesNotFindAbsentProcess(string name, string _) {
        Assert.False(GameProcess.IsRunning(name + "_definitely_not_running"));
    }

    [Fact]
    public void GameProcess_IgnoresEmptyName() {
        Assert.False(GameProcess.IsRunning(""));
        Assert.False(GameProcess.IsRunning(null));
    }

    [Fact]
    public void WinePrefixLocator_ExpandPath_PassesThroughNativeLinuxPaths() {
        if (!OperatingSystem.IsLinux()) {
            return;
        }

        Assert.Equal("/opt/game/config", WinePrefixLocator.ExpandPath("/opt/game/config"));
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"),
            WinePrefixLocator.ExpandPath("~/.config"));
    }

    [Fact]
    public void ParseCapabilityBits_ReadsMostSignificantWordFirst() {
        if (IntPtr.Size != 8) {
            return;
        }

        // Two 64-bit words: bits 0,1 set in the low word and bit 64 set in the high word.
        Assert.Equal(new[] { 0, 1, 64 }, EvdevInputService.ParseCapabilityBits("1 3").ToArray());
        Assert.Empty(EvdevInputService.ParseCapabilityBits(""));
        Assert.Empty(EvdevInputService.ParseCapabilityBits(null));
    }

    [Fact]
    public void FindHatAxes_UsesPositionAmongPresentAxes() {
        if (IntPtr.Size != 8) {
            return;
        }

        // Axes present: ABS_X(0) ABS_Y(1) ABS_Z(2) ABS_RZ(5) ABS_HAT0X(16) ABS_HAT0Y(17) -> joydev axis numbers 0..5
        ulong mask = (1UL << 0) | (1UL << 1) | (1UL << 2) | (1UL << 5) | (1UL << 16) | (1UL << 17);
        var file = Path.Combine(_root, "abs");
        File.WriteAllText(file, mask.ToString("x") + "\n");

        var (hatX, hatY) = EvdevInputService.FindHatAxes(file);
        Assert.Equal(4, hatX);
        Assert.Equal(5, hatY);

        File.WriteAllText(file, ((1UL << 0) | (1UL << 1)).ToString("x") + "\n");
        Assert.Equal((-1, -1), EvdevInputService.FindHatAxes(file));
    }

    [Fact]
    public void InputMonitoring_StartAndStopAreSafeWithNoJoydevDevices() {
        var service = CreateService();
        service.StartInputMonitoring(1);
        service.StopInputMonitoring();
        service.StopInputMonitoring();
    }
}
