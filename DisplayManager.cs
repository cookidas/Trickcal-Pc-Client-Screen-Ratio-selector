using System.Runtime.InteropServices;

namespace GpgRatioLauncher;

public sealed class MonitorInfo
{
    public string DeviceName { get; }
    public string FriendlyName { get; }
    public bool IsPrimary { get; }
    public int CurrentWidth { get; }
    public int CurrentHeight { get; }
    public int CurrentFrequency { get; }

    public MonitorInfo(
        string deviceName,
        string friendlyName,
        bool isPrimary,
        int currentWidth,
        int currentHeight,
        int currentFrequency)
    {
        DeviceName = deviceName;
        FriendlyName = friendlyName;
        IsPrimary = isPrimary;
        CurrentWidth = currentWidth;
        CurrentHeight = currentHeight;
        CurrentFrequency = currentFrequency;
    }

    public string DisplayLabel =>
        $"{(IsPrimary ? "[주 모니터] " : "")}{DeviceName.Replace(@"\\.\", "")} ({CurrentWidth}×{CurrentHeight} @{CurrentFrequency}Hz)";

    public override string ToString() => DisplayLabel;
}

public sealed class DisplayModeOption
{
    public int Width { get; }
    public int Height { get; }
    public int Frequency { get; }
    public int BitsPerPel { get; }
    public string RatioGroup { get; }
    public string RatioSubtitle { get; }
    public bool IsCurrent { get; }
    public bool IsSupported { get; }

    public DisplayModeOption(
        int width,
        int height,
        int frequency,
        int bitsPerPel,
        string ratioGroup,
        string ratioSubtitle,
        bool isCurrent,
        bool isSupported = true)
    {
        Width = width;
        Height = height;
        Frequency = frequency;
        BitsPerPel = bitsPerPel;
        RatioGroup = ratioGroup;
        RatioSubtitle = ratioSubtitle;
        IsCurrent = isCurrent;
        IsSupported = isSupported;
    }

    public string ResolutionText => $"{Width} × {Height}";
    public string MetaText => IsSupported
        ? $"{Frequency}Hz{(IsCurrent ? " · 현재" : "")}"
        : "사용자 정의 추가 필요";
    public string DropdownLabel => $"{RatioGroup,-7}  {Width} × {Height}  (@{Frequency}Hz){(IsCurrent ? "  [현재]" : "")}";

    public override string ToString() => DropdownLabel;
}

public static class DisplayManager
{
    private const int ENUM_CURRENT_SETTINGS = -1;
    private const uint DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x00000001;
    private const uint DISPLAY_DEVICE_PRIMARY_DEVICE = 0x00000004;

    private const uint DM_DISPLAYORIENTATION = 0x00000080;
    private const uint DM_BITSPERPEL = 0x00040000;
    private const uint DM_PELSWIDTH = 0x00080000;
    private const uint DM_PELSHEIGHT = 0x00100000;
    private const uint DM_DISPLAYFREQUENCY = 0x00400000;

    private const uint CDS_FULLSCREEN = 0x00000004;
    private const int DISP_CHANGE_SUCCESSFUL = 0;

    private static readonly object RestoreLock = new();
    private static string? _pendingRestoreDevice;
    private static DEVMODE? _pendingOriginalMode;

    public static bool HasPendingRestore
    {
        get
        {
            lock (RestoreLock)
            {
                return _pendingRestoreDevice is not null && _pendingOriginalMode.HasValue;
            }
        }
    }

    public static List<MonitorInfo> GetMonitors()
    {
        var monitors = new List<MonitorInfo>();
        var device = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };

        for (uint i = 0; EnumDisplayDevices(null, i, ref device, 0); i++)
        {
            if ((device.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0)
            {
                bool isPrimary = (device.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0;
                if (TryGetCurrentMode(device.DeviceName, out var dm))
                {
                    monitors.Add(new MonitorInfo(
                        device.DeviceName,
                        device.DeviceString.Trim(),
                        isPrimary,
                        (int)dm.dmPelsWidth,
                        (int)dm.dmPelsHeight,
                        (int)dm.dmDisplayFrequency));
                }
            }

            device = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        }

        return monitors
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool TryGetCurrentMode(string deviceName, out DEVMODE mode)
    {
        mode = CreateDevMode();
        return EnumDisplaySettingsEx(deviceName, ENUM_CURRENT_SETTINGS, ref mode, 0);
    }

    public static List<DisplayModeOption> GetSupportedModes(string deviceName)
    {
        if (!TryGetCurrentMode(deviceName, out var current))
        {
            return [];
        }

        int currentW = (int)current.dmPelsWidth;
        int currentH = (int)current.dmPelsHeight;
        int currentHz = (int)current.dmDisplayFrequency;
        uint currentOrientation = current.dmDisplayOrientation;

        var bestByResolution = new Dictionary<(int W, int H), DEVMODE>();
        var dm = CreateDevMode();

        for (int i = 0; EnumDisplaySettingsEx(deviceName, i, ref dm, 0); i++)
        {
            if (dm.dmBitsPerPel == 32 && dm.dmDisplayOrientation == currentOrientation)
            {
                var key = ((int)dm.dmPelsWidth, (int)dm.dmPelsHeight);
                if (!bestByResolution.TryGetValue(key, out var existing) ||
                    IsBetterRefreshCandidate(dm, existing, currentHz))
                {
                    bestByResolution[key] = dm;
                }
            }

            dm = CreateDevMode();
        }

        return bestByResolution.Values
            .Select(m =>
            {
                int w = (int)m.dmPelsWidth;
                int h = (int)m.dmPelsHeight;
                var (ratioGroup, subtitle) = ClassifyAspectRatio(w, h);
                return new DisplayModeOption(
                    w,
                    h,
                    (int)m.dmDisplayFrequency,
                    (int)m.dmBitsPerPel,
                    ratioGroup,
                    subtitle,
                    w == currentW && h == currentH);
            })
            .OrderByDescending(m => (long)m.Width * m.Height)
            .ThenByDescending(m => m.Width)
            .ToList();
    }

    public static List<DisplayModeOption> BuildRatioPresets(List<DisplayModeOption> allModes, MonitorInfo? monitor = null)
    {
        // Prefer modes with reasonable height (>= 720) when available, one highest-res mode per ratio group.
        var usable = allModes.Where(m => Math.Min(m.Width, m.Height) >= 720).ToList();
        if (usable.Count == 0)
        {
            usable = allModes;
        }

        var grouped = usable
            .GroupBy(m => m.RatioGroup)
            .Select(g => g
                .OrderByDescending(m => (long)m.Width * m.Height)
                .ThenByDescending(m => m.Frequency)
                .First())
            .ToList();

        // Always include 3:2 — pick highest supported 3:2 mode from allModes (including e.g. 720x480 if no higher 3:2 is registered)
        if (!grouped.Any(m => m.RatioGroup == "3:2"))
        {
            var best3By2 = allModes
                .Where(m => m.RatioGroup == "3:2")
                .OrderByDescending(m => (long)m.Width * m.Height)
                .ThenByDescending(m => m.Frequency)
                .FirstOrDefault();

            if (best3By2 is not null)
            {
                grouped.Add(best3By2);
            }
            else
            {
                int h = monitor is not null
                    ? Math.Min(monitor.CurrentHeight, 1440)
                    : 1080;
                int w = (int)Math.Round(h * 1.5);
                int hz = monitor?.CurrentFrequency ?? (allModes.Count > 0 ? allModes[0].Frequency : 60);
                grouped.Add(new DisplayModeOption(
                    w,
                    h,
                    hz,
                    32,
                    "3:2",
                    "클래식 3:2 · 미등록",
                    isCurrent: false,
                    isSupported: false));
            }
        }

        grouped = grouped
            .OrderByDescending(m => (double)m.Width / m.Height)
            .ThenByDescending(m => (long)m.Width * m.Height)
            .ToList();

        if (grouped.Count > 8)
        {
            var threeByTwo = grouped.FirstOrDefault(m => m.RatioGroup == "3:2");
            var others = grouped.Where(m => m.RatioGroup != "3:2").Take(7).ToList();
            if (threeByTwo is not null)
            {
                others.Add(threeByTwo);
            }
            grouped = others
                .OrderByDescending(m => (double)m.Width / m.Height)
                .ThenByDescending(m => (long)m.Width * m.Height)
                .ToList();
        }

        return grouped;
    }

    public static (bool Success, string Message, DEVMODE? OriginalMode) SwitchResolutionTemporary(
        string deviceName,
        int targetWidth,
        int targetHeight)
    {
        if (!TryGetCurrentMode(deviceName, out var original))
        {
            return (false, $"모니터({deviceName})의 현재 디스플레이 설정을 읽을 수 없습니다.", null);
        }

        if (original.dmPelsWidth == targetWidth && original.dmPelsHeight == targetHeight)
        {
            return (true, "이미 선택한 해상도와 동일하여 해상도 변경을 건너뜁니다.", original);
        }

        if (!TryFindMatchingMode(deviceName, targetWidth, targetHeight, (int)original.dmDisplayFrequency, original.dmDisplayOrientation, out var target))
        {
            return (false, $"모니터({deviceName})에서 {targetWidth}×{targetHeight} 모드를 찾지 못했습니다.", null);
        }

        target.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL | DM_DISPLAYFREQUENCY | DM_DISPLAYORIENTATION;

        lock (RestoreLock)
        {
            _pendingRestoreDevice ??= deviceName;
            _pendingOriginalMode ??= original;
        }

        int rc = ChangeDisplaySettingsEx(deviceName, ref target, IntPtr.Zero, CDS_FULLSCREEN, IntPtr.Zero);
        if (rc != DISP_CHANGE_SUCCESSFUL)
        {
            // Retry without CDS_FULLSCREEN flag if driver rejects it
            rc = ChangeDisplaySettingsEx(deviceName, ref target, IntPtr.Zero, 0, IntPtr.Zero);
        }

        if (rc != DISP_CHANGE_SUCCESSFUL)
        {
            lock (RestoreLock)
            {
                _pendingRestoreDevice = null;
                _pendingOriginalMode = null;
            }
            return (false, $"해상도 변경 실패 (Win32 코드: {rc}).", null);
        }

        return (true, $"해상도를 {target.dmPelsWidth}×{target.dmPelsHeight} @{target.dmDisplayFrequency}Hz로 임시 변경했습니다.", original);
    }

    public static (bool Success, string Message) RestoreOriginalResolution(string? deviceName = null, DEVMODE? explicitOriginal = null)
    {
        string? dev;
        DEVMODE? orig;

        lock (RestoreLock)
        {
            dev = deviceName ?? _pendingRestoreDevice;
            orig = explicitOriginal ?? _pendingOriginalMode;
        }

        if (string.IsNullOrWhiteSpace(dev))
        {
            return (true, "복구할 해상도 상태가 없습니다.");
        }

        int rc;
        if (orig.HasValue)
        {
            var dm = orig.Value;
            dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL | DM_DISPLAYFREQUENCY | DM_DISPLAYORIENTATION;
            rc = ChangeDisplaySettingsEx(dev, ref dm, IntPtr.Zero, 0, IntPtr.Zero);
            if (rc != DISP_CHANGE_SUCCESSFUL)
            {
                rc = ChangeDisplaySettingsEx(dev, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
            }
        }
        else
        {
            rc = ChangeDisplaySettingsEx(dev, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        }

        lock (RestoreLock)
        {
            _pendingRestoreDevice = null;
            _pendingOriginalMode = null;
        }

        if (rc == DISP_CHANGE_SUCCESSFUL)
        {
            string info = orig.HasValue
                ? $"{orig.Value.dmPelsWidth}×{orig.Value.dmPelsHeight} @{orig.Value.dmDisplayFrequency}Hz"
                : "기본 해상도";
            return (true, $"원래 해상도({info})로 복구 완료했습니다.");
        }

        return (false, $"원래 해상도 복구 중 오류가 발생했습니다 (Win32 코드: {rc}).");
    }

    public static void RestoreEmergencyIfNeeded()
    {
        if (HasPendingRestore)
        {
            RestoreOriginalResolution();
        }
    }

    private static bool TryFindMatchingMode(
        string deviceName,
        int width,
        int height,
        int preferredHz,
        uint preferredOrientation,
        out DEVMODE bestMode)
    {
        bestMode = default;
        bool found = false;
        var dm = CreateDevMode();

        for (int i = 0; EnumDisplaySettingsEx(deviceName, i, ref dm, 0); i++)
        {
            if (dm.dmBitsPerPel == 32 &&
                dm.dmPelsWidth == width &&
                dm.dmPelsHeight == height &&
                dm.dmDisplayOrientation == preferredOrientation)
            {
                if (!found || IsBetterRefreshCandidate(dm, bestMode, preferredHz))
                {
                    bestMode = dm;
                    found = true;
                }
            }

            dm = CreateDevMode();
        }

        return found;
    }

    private static bool IsBetterRefreshCandidate(DEVMODE candidate, DEVMODE currentBest, int preferredHz)
    {
        bool candMatchesPref = candidate.dmDisplayFrequency == preferredHz;
        bool bestMatchesPref = currentBest.dmDisplayFrequency == preferredHz;
        if (candMatchesPref != bestMatchesPref)
        {
            return candMatchesPref;
        }

        if (candidate.dmDisplayFrequency != currentBest.dmDisplayFrequency)
        {
            return candidate.dmDisplayFrequency > currentBest.dmDisplayFrequency;
        }

        // Prefer default scaling mode (0) when refresh rates are equal
        return candidate.dmDisplayFixedOutput < currentBest.dmDisplayFixedOutput;
    }

    public static (string RatioGroup, string Subtitle) ClassifyAspectRatio(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return ("?", "");
        }

        double ratio = (double)width / height;

        (double Target, string Label, string Sub)[] known =
        [
            (32.0 / 9.0, "32:9", "슈퍼 와이드"),
            (21.0 / 9.0, "21:9", "울트라와이드"),
            (16.0 / 9.0, "16:9", "표준 와이드"),
            (5.0 / 3.0, "5:3", "와이드"),
            (16.0 / 10.0, "16:10", "와이드 16:10"),
            (25.0 / 16.0, "25:16", "3:2 근사"),
            (3.0 / 2.0, "3:2", "클래식 3:2"),
            (4.0 / 3.0, "4:3", "표준 4:3"),
            (5.0 / 4.0, "5:4", "정사각 근사"),
            (1.0, "1:1", "정사각형"),
            (9.0 / 16.0, "9:16", "세로 화면"),
            (3.0 / 4.0, "3:4", "세로 3:4"),
            (10.0 / 16.0, "10:16", "세로 10:16")
        ];

        // Special-case 3440x1440 (2.3889) and 2560x1080 (2.3704) as 21:9
        if (ratio is >= 2.30 and <= 2.42)
        {
            return ("21:9", "울트라와이드");
        }

        foreach (var item in known)
        {
            if (Math.Abs(ratio - item.Target) <= 0.025)
            {
                return (item.Label, item.Sub);
            }
        }

        int gcd = Gcd(width, height);
        int rw = width / gcd;
        int rh = height / gcd;
        if (rw <= 32 && rh <= 32)
        {
            return ($"{rw}:{rh}", $"{ratio:0.00}:1");
        }

        return ($"{ratio:0.00}:1", "사용자 정의");
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0)
        {
            int t = a % b;
            a = b;
            b = t;
        }
        return a;
    }

    private static DEVMODE CreateDevMode()
    {
        return new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsEx(string? lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd, uint dwFlags, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? lpszDeviceName, IntPtr lpDevMode, IntPtr hwnd, uint dwFlags, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }
}
