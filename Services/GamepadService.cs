using System.Runtime.InteropServices;
using System.Windows.Interop;
using DisplayRefreshRate.Native;

namespace DisplayRefreshRate.Services;

/// <summary>
/// Listens for controller toggle combos in the background:
/// - Xbox / XInput: Back + Start (via XInput polling)
/// - PlayStation DualSense / DualSense Edge / DualShock 4: Share (Create) + Options (via Raw Input HID, USB &amp; Bluetooth)
/// </summary>
public class GamepadService : IDisposable
{
    private readonly System.Threading.Timer _pollTimer;
    private readonly bool[] _wasXboxComboPressed = new bool[NativeMethods.XUSER_MAX_COUNT];
    private readonly Dictionary<IntPtr, SonyControllerKind> _rawDeviceCache = new();
    private readonly Dictionary<IntPtr, bool> _wasSonyComboPressed = new();
    private readonly object _triggerLock = new();
    private HwndSource? _hwndSource;
    private DateTime _lastTriggerUtc = DateTime.MinValue;
    private bool _disposed;

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan TriggerCooldown = TimeSpan.FromSeconds(2);

    private const ushort XboxBackStartMask =
        NativeMethods.XINPUT_GAMEPAD_BACK | NativeMethods.XINPUT_GAMEPAD_START;

    // Sony Interactive Entertainment VID & PlayStation controller PIDs
    private const uint SonyVendorId = 0x054C;
    private const uint PidDualSense = 0x0CE6;
    private const uint PidDualSenseEdge = 0x0DF2;
    private const uint PidDualShock4V1 = 0x05C4;
    private const uint PidDualShock4V2 = 0x09CC;
    private const uint PidDualShock4Dongle = 0x0BA0;

    // In Sony DualSense/DualShock 4 HID button byte 1: bit 4 (0x10) = Create/Share, bit 5 (0x20) = Options
    private const byte SonyShareOptionsMask = 0x10 | 0x20;

    private enum SonyControllerKind
    {
        Unsupported = 0,
        DualSense = 1,
        DualShock4 = 2
    }

    /// <summary>
    /// Invoked when Xbox Back+Start or PlayStation Share(Create)+Options is pressed (edge-triggered, with cooldown).
    /// </summary>
    public Action? OnBackStartPressed { get; set; }

    public GamepadService()
    {
        InitializeRawInput();
        _pollTimer = new System.Threading.Timer(PollXInput, null, PollInterval, PollInterval);
    }

    private void InitializeRawInput()
    {
        try
        {
            var parameters = new HwndSourceParameters("GamepadRawInputWindow")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0
            };

            _hwndSource = new HwndSource(parameters);
            _hwndSource.AddHook(WndProc);

            var devices = new[]
            {
                new NativeMethods.RAWINPUTDEVICE
                {
                    usUsagePage = NativeMethods.HID_USAGE_PAGE_GENERIC,
                    usUsage = NativeMethods.HID_USAGE_GENERIC_GAMEPAD,
                    dwFlags = NativeMethods.RIDEV_INPUTSINK,
                    hwndTarget = _hwndSource.Handle
                }
            };

            if (!NativeMethods.RegisterRawInputDevices(
                    devices,
                    (uint)devices.Length,
                    (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICE>()))
            {
                System.Diagnostics.Debug.WriteLine($"RegisterRawInputDevices failed: {Marshal.GetLastWin32Error()}");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"InitializeRawInput error: {ex.Message}");
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_INPUT && !_disposed && OnBackStartPressed != null)
        {
            ProcessRawInput(lParam);
        }
        return IntPtr.Zero;
    }

    private void ProcessRawInput(IntPtr hRawInput)
    {
        uint headerSize = (uint)Marshal.SizeOf<NativeMethods.RAWINPUTHEADER>();
        uint dataSize = 0;

        if (NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, null, ref dataSize, headerSize) != 0 ||
            dataSize <= headerSize + 8)
        {
            return;
        }

        byte[] buffer = new byte[dataSize];
        if (NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, buffer, ref dataSize, headerSize) != dataSize)
        {
            return;
        }

        uint dwType = BitConverter.ToUInt32(buffer, 0);
        if (dwType != NativeMethods.RIM_TYPEHID)
            return;

        IntPtr hDevice = IntPtr.Size == 8
            ? new IntPtr(BitConverter.ToInt64(buffer, 8))
            : new IntPtr(BitConverter.ToInt32(buffer, 8));

        var kind = GetSonyControllerKind(hDevice);
        if (kind == SonyControllerKind.Unsupported)
            return;

        int hidOffset = (int)headerSize;
        int reportSize = (int)BitConverter.ToUInt32(buffer, hidOffset);
        int reportCount = (int)BitConverter.ToUInt32(buffer, hidOffset + 4);
        int payloadStart = hidOffset + 8;

        if (reportSize <= 0 || reportCount <= 0)
            return;

        for (int i = 0; i < reportCount; i++)
        {
            int offset = payloadStart + i * reportSize;
            if (offset + reportSize > buffer.Length)
                break;

            if (!TryReadSonyButtons1(kind, buffer, offset, reportSize, out byte buttons1))
                continue;

            bool comboPressed = (buttons1 & SonyShareOptionsMask) == SonyShareOptionsMask;
            bool wasPressed = _wasSonyComboPressed.TryGetValue(hDevice, out bool prev) && prev;
            _wasSonyComboPressed[hDevice] = comboPressed;

            if (comboPressed && !wasPressed)
            {
                TryTrigger();
            }
        }
    }

    private SonyControllerKind GetSonyControllerKind(IntPtr hDevice)
    {
        if (_rawDeviceCache.TryGetValue(hDevice, out var cached))
            return cached;

        var kind = SonyControllerKind.Unsupported;
        var info = new NativeMethods.RID_DEVICE_INFO
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.RID_DEVICE_INFO>()
        };
        uint size = info.cbSize;

        if (NativeMethods.GetRawInputDeviceInfoW(hDevice, NativeMethods.RIDI_DEVICEINFO, ref info, ref size) != uint.MaxValue &&
            info.dwType == NativeMethods.RIM_TYPEHID &&
            info.hid.dwVendorId == SonyVendorId)
        {
            kind = info.hid.dwProductId switch
            {
                PidDualSense or PidDualSenseEdge => SonyControllerKind.DualSense,
                PidDualShock4V1 or PidDualShock4V2 or PidDualShock4Dongle => SonyControllerKind.DualShock4,
                _ => SonyControllerKind.Unsupported
            };
        }

        if (_rawDeviceCache.Count > 32)
        {
            _rawDeviceCache.Clear();
            _wasSonyComboPressed.Clear();
        }
        _rawDeviceCache[hDevice] = kind;
        return kind;
    }

    private static bool TryReadSonyButtons1(
        SonyControllerKind kind,
        byte[] buffer,
        int offset,
        int reportSize,
        out byte buttons1)
    {
        buttons1 = 0;
        if (reportSize < 7)
            return false;

        byte reportId = buffer[offset];

        if (kind == SonyControllerKind.DualSense)
        {
            if (reportId == 0x01)
            {
                // USB full report is exactly 64 bytes (buttons1 at index 9).
                // Bluetooth simple report is 10 bytes (or padded to 78 bytes by Windows HID; buttons1 at index 6).
                int idx = reportSize == 64 ? 9 : 6;
                if (reportSize <= idx) return false;
                buttons1 = buffer[offset + idx];
                return true;
            }

            if (reportId == 0x31 && reportSize > 10)
            {
                // Bluetooth enhanced report (78 bytes): buttons1 at index 10
                buttons1 = buffer[offset + 10];
                return true;
            }
        }
        else if (kind == SonyControllerKind.DualShock4)
        {
            if (reportId == 0x01 && reportSize > 6)
            {
                // USB & Bluetooth simple report: buttons1 at index 6
                buttons1 = buffer[offset + 6];
                return true;
            }

            if (reportId == 0x11 && reportSize > 8)
            {
                // Bluetooth enhanced report (78 bytes): buttons1 at index 8
                buttons1 = buffer[offset + 8];
                return true;
            }
        }

        return false;
    }

    private void PollXInput(object? state)
    {
        if (_disposed || OnBackStartPressed == null) return;

        for (uint i = 0; i < NativeMethods.XUSER_MAX_COUNT; i++)
        {
            var xstate = new NativeMethods.XINPUT_STATE();
            if (NativeMethods.XInputGetState(i, ref xstate) != NativeMethods.ERROR_SUCCESS)
            {
                _wasXboxComboPressed[i] = false;
                continue;
            }

            bool comboPressed = (xstate.Gamepad.wButtons & XboxBackStartMask) == XboxBackStartMask;

            if (comboPressed && !_wasXboxComboPressed[i])
            {
                TryTrigger();
            }

            _wasXboxComboPressed[i] = comboPressed;
        }
    }

    private void TryTrigger()
    {
        bool shouldFire = false;
        lock (_triggerLock)
        {
            var now = DateTime.UtcNow;
            if (now - _lastTriggerUtc >= TriggerCooldown)
            {
                _lastTriggerUtc = now;
                shouldFire = true;
            }
        }

        if (!shouldFire)
            return;

        try
        {
            OnBackStartPressed?.Invoke();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"GamepadService callback error: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _pollTimer.Dispose();

        if (_hwndSource != null)
        {
            try
            {
                var devices = new[]
                {
                    new NativeMethods.RAWINPUTDEVICE
                    {
                        usUsagePage = NativeMethods.HID_USAGE_PAGE_GENERIC,
                        usUsage = NativeMethods.HID_USAGE_GENERIC_GAMEPAD,
                        dwFlags = NativeMethods.RIDEV_REMOVE,
                        hwndTarget = IntPtr.Zero
                    }
                };
                NativeMethods.RegisterRawInputDevices(
                    devices,
                    (uint)devices.Length,
                    (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICE>());
            }
            catch { }

            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }

        OnBackStartPressed = null;
    }
}
