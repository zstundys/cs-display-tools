using System.Runtime.InteropServices;
using System.Text;

namespace DisplayRefreshRate.Services;

/// <summary>
/// Queries and sets display color depth (8-bit, 10-bit, 12-bit bpc) via NVIDIA NVAPI (nvapi64.dll).
/// Gracefully reports IsAvailable = false on non-NVIDIA GPUs.
/// </summary>
public sealed class NvApiColorService : IDisposable
{
    private const uint ID_Initialize = 0x0150E828;
    private const uint ID_Unload = 0xD22BDD7E;
    private const uint ID_EnumNvidiaDisplayHandle = 0x9ABDD40D;
    private const uint ID_GetAssociatedNvidiaDisplayName = 0x22A78B05;
    private const uint ID_DISP_GetDisplayIdByDisplayName = 0xAE457190;
    private const uint ID_Disp_ColorControl = 0x92F9D80D;

    private const byte NV_COLOR_CMD_GET = 1;
    private const byte NV_COLOR_CMD_SET = 2;
    private const byte NV_COLOR_CMD_IS_SUPPORTED_COLOR = 3;

    private const uint NV_BPC_DEFAULT = 0;
    private const uint NV_BPC_6 = 1;
    private const uint NV_BPC_8 = 2;
    private const uint NV_BPC_10 = 3;
    private const uint NV_BPC_12 = 4;
    private const uint NV_BPC_16 = 5;

    private const uint NV_COLOR_SELECTION_POLICY_USER = 0;

    private readonly object _lock = new();
    private bool _initialized;
    private bool _disposed;

    private NvAPI_Unload_Delegate? _unload;
    private NvAPI_EnumNvidiaDisplayHandle_Delegate? _enumDisplayHandle;
    private NvAPI_GetAssociatedNvidiaDisplayName_Delegate? _getDisplayName;
    private NvAPI_DISP_GetDisplayIdByDisplayName_Delegate? _getDisplayIdByName;
    private NvAPI_Disp_ColorControl_Delegate? _dispColorControl;

    public bool IsAvailable => _initialized && !_disposed;

    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr NvApiQueryInterface(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvAPI_Initialize_Delegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvAPI_Unload_Delegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvAPI_EnumNvidiaDisplayHandle_Delegate(uint thisEnum, out IntPtr displayHandle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvAPI_GetAssociatedNvidiaDisplayName_Delegate(IntPtr displayHandle, [Out] byte[] szDisplayName);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvAPI_DISP_GetDisplayIdByDisplayName_Delegate([MarshalAs(UnmanagedType.LPStr)] string displayName, out uint displayId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvAPI_Disp_ColorControl_Delegate(uint displayId, ref NV_COLOR_DATA_V4 colorData);

    [StructLayout(LayoutKind.Sequential)]
    private struct NV_COLOR_DATA_V4
    {
        public uint version;
        public ushort size;
        public byte cmd;
        public byte pad0;
        public byte colorFormat;
        public byte colorimetry;
        public byte dynamicRange;
        public byte pad1;
        public uint bpc;
        public uint colorSelectionPolicy;

        public static NV_COLOR_DATA_V4 Create(byte cmd)
        {
            ushort sz = (ushort)Marshal.SizeOf<NV_COLOR_DATA_V4>();
            return new NV_COLOR_DATA_V4
            {
                size = sz,
                version = (4u << 16) | sz,
                cmd = cmd
            };
        }
    }

    public NvApiColorService()
    {
        TryInitialize();
    }

    private void TryInitialize()
    {
        lock (_lock)
        {
            try
            {
                var init = GetDelegate<NvAPI_Initialize_Delegate>(ID_Initialize);
                _unload = GetDelegate<NvAPI_Unload_Delegate>(ID_Unload);
                _enumDisplayHandle = GetDelegate<NvAPI_EnumNvidiaDisplayHandle_Delegate>(ID_EnumNvidiaDisplayHandle);
                _getDisplayName = GetDelegate<NvAPI_GetAssociatedNvidiaDisplayName_Delegate>(ID_GetAssociatedNvidiaDisplayName);
                _getDisplayIdByName = GetDelegate<NvAPI_DISP_GetDisplayIdByDisplayName_Delegate>(ID_DISP_GetDisplayIdByDisplayName);
                _dispColorControl = GetDelegate<NvAPI_Disp_ColorControl_Delegate>(ID_Disp_ColorControl);

                if (init != null &&
                    _enumDisplayHandle != null &&
                    _getDisplayName != null &&
                    _getDisplayIdByName != null &&
                    _dispColorControl != null &&
                    init() == 0)
                {
                    _initialized = true;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"NVAPI unavailable: {ex.Message}");
                _initialized = false;
            }
        }
    }

    private static T? GetDelegate<T>(uint id) where T : Delegate
    {
        IntPtr ptr = NvApiQueryInterface(id);
        return ptr == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(ptr);
    }

    /// <summary>
    /// Gets the current active display color depth in bits per channel (e.g., 8, 10, 12), or 0 if unavailable.
    /// </summary>
    public int GetCurrentColorDepth(string? gdiDeviceName = null)
    {
        return GetCurrentColorInfo(gdiDeviceName).BitsPerChannel;
    }

    /// <summary>
    /// Gets the current active display color depth (bpc), normalized color format, and dynamic range ("Full" or "Limited").
    /// </summary>
    public (int BitsPerChannel, string ColorFormat, string DynamicRange) GetCurrentColorInfo(string? gdiDeviceName = null)
    {
        lock (_lock)
        {
            if (!IsAvailable || !TryGetActiveDisplayId(gdiDeviceName, out uint displayId))
                return (0, "RGB", "Full");

            var data = NV_COLOR_DATA_V4.Create(NV_COLOR_CMD_GET);
            if (_dispColorControl!(displayId, ref data) != 0)
                return (0, "RGB", "Full");

            string format = data.colorFormat switch
            {
                0 => "RGB",
                1 => "YCbCr 4:2:2",
                2 => "YCbCr 4:4:4",
                3 => "YCbCr 4:2:0",
                _ => "RGB"
            };

            string dynamicRange = data.dynamicRange switch
            {
                1 => "Limited",
                _ => "Full"
            };

            return (NvBpcToBits(data.bpc), format, dynamicRange);
        }
    }

    /// <summary>
    /// Queries which standard color depths (12, 10, 8 bpc) are supported for the current display mode,
    /// capped by the monitor's EDID maximum bit depth when known.
    /// </summary>
    public List<int> GetSupportedColorDepths(string? gdiDeviceName = null, int maxEdidBpc = 0)
    {
        lock (_lock)
        {
            var supported = new List<int>();
            if (!IsAvailable || !TryGetActiveDisplayId(gdiDeviceName, out uint displayId))
                return supported;

            var current = NV_COLOR_DATA_V4.Create(NV_COLOR_CMD_GET);
            if (_dispColorControl!(displayId, ref current) != 0)
                return supported;

            int cap = maxEdidBpc >= 8 ? maxEdidBpc : 12;
            int[] candidates = [12, 10, 8];
            foreach (int bits in candidates)
            {
                if (bits > cap)
                    continue;

                var test = current;
                test.cmd = NV_COLOR_CMD_IS_SUPPORTED_COLOR;
                test.bpc = BitsToNvBpc(bits);
                test.colorSelectionPolicy = NV_COLOR_SELECTION_POLICY_USER;

                if (_dispColorControl(displayId, ref test) == 0)
                {
                    supported.Add(bits);
                }
            }

            return supported;
        }
    }

    /// <summary>
    /// Sets the active display's color depth (8, 10, or 12 bpc). Passing 0 (Auto) is a no-op.
    /// Preserves existing color format, colorimetry, and dynamic range.
    /// </summary>
    public bool SetColorDepth(int bitsPerChannel, string? gdiDeviceName = null)
    {
        if (bitsPerChannel <= 0)
            return true;

        uint targetBpc = BitsToNvBpc(bitsPerChannel);
        if (targetBpc == NV_BPC_DEFAULT)
            return false;

        lock (_lock)
        {
            if (!IsAvailable || !TryGetActiveDisplayId(gdiDeviceName, out uint displayId))
                return false;

            var data = NV_COLOR_DATA_V4.Create(NV_COLOR_CMD_GET);
            if (_dispColorControl!(displayId, ref data) != 0)
                return false;

            // Already at requested color depth under user selection — skip to avoid unnecessary HDMI resync
            if (data.bpc == targetBpc && data.colorSelectionPolicy == NV_COLOR_SELECTION_POLICY_USER)
                return true;

            data.cmd = NV_COLOR_CMD_SET;
            data.bpc = targetBpc;
            data.colorSelectionPolicy = NV_COLOR_SELECTION_POLICY_USER;

            int status = _dispColorControl(displayId, ref data);
            if (status != 0)
            {
                System.Diagnostics.Debug.WriteLine($"NvAPI_Disp_ColorControl SET {bitsPerChannel}-bit failed: {status}");
                return false;
            }

            return true;
        }
    }

    private bool TryGetActiveDisplayId(string? gdiDeviceName, out uint displayId)
    {
        displayId = 0;

        if (!string.IsNullOrEmpty(gdiDeviceName))
        {
            if (_getDisplayIdByName!(gdiDeviceName, out displayId) == 0)
                return true;
        }

        // Fall back to the first enumerated active NVIDIA display handle
        if (_enumDisplayHandle!(0, out IntPtr handle) != 0)
            return false;

        var nameBuf = new byte[64];
        if (_getDisplayName!(handle, nameBuf) != 0)
            return false;

        string name = Encoding.ASCII.GetString(nameBuf).TrimEnd('\0');
        if (string.IsNullOrEmpty(name))
            return false;

        return _getDisplayIdByName!(name, out displayId) == 0;
    }

    private static int NvBpcToBits(uint bpc) => bpc switch
    {
        NV_BPC_6 => 6,
        NV_BPC_8 => 8,
        NV_BPC_10 => 10,
        NV_BPC_12 => 12,
        NV_BPC_16 => 16,
        _ => 0
    };

    private static uint BitsToNvBpc(int bits) => bits switch
    {
        6 => NV_BPC_6,
        8 => NV_BPC_8,
        10 => NV_BPC_10,
        12 => NV_BPC_12,
        16 => NV_BPC_16,
        _ => NV_BPC_DEFAULT
    };

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;

            if (_initialized)
            {
                try { _unload?.Invoke(); } catch { }
                _initialized = false;
            }
        }
    }
}
