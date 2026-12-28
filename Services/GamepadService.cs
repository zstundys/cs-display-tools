using DisplayRefreshRate.Native;

namespace DisplayRefreshRate.Services;

/// <summary>
/// Polls XInput controllers and raises an event when Back+Start are pressed together.
/// </summary>
public class GamepadService : IDisposable
{
    private readonly System.Threading.Timer _pollTimer;
    private readonly bool[] _wasComboPressed = new bool[NativeMethods.XUSER_MAX_COUNT];
    private DateTime _lastTriggerUtc = DateTime.MinValue;
    private bool _disposed;

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan TriggerCooldown = TimeSpan.FromSeconds(2);

    private const ushort BackStartMask =
        NativeMethods.XINPUT_GAMEPAD_BACK | NativeMethods.XINPUT_GAMEPAD_START;

    /// <summary>
    /// Invoked on the thread-pool when Back+Start is pressed (edge-triggered, with cooldown).
    /// </summary>
    public Action? OnBackStartPressed { get; set; }

    public GamepadService()
    {
        _pollTimer = new System.Threading.Timer(Poll, null, PollInterval, PollInterval);
    }

    private void Poll(object? state)
    {
        if (_disposed || OnBackStartPressed == null) return;

        for (uint i = 0; i < NativeMethods.XUSER_MAX_COUNT; i++)
        {
            var xstate = new NativeMethods.XINPUT_STATE();
            if (NativeMethods.XInputGetState(i, ref xstate) != NativeMethods.ERROR_SUCCESS)
            {
                _wasComboPressed[i] = false;
                continue;
            }

            bool comboPressed = (xstate.Gamepad.wButtons & BackStartMask) == BackStartMask;

            if (comboPressed && !_wasComboPressed[i])
            {
                // Rising edge — both Back and Start just became held
                var now = DateTime.UtcNow;
                if (now - _lastTriggerUtc >= TriggerCooldown)
                {
                    _lastTriggerUtc = now;
                    try
                    {
                        OnBackStartPressed.Invoke();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"GamepadService callback error: {ex.Message}");
                    }
                }
            }

            _wasComboPressed[i] = comboPressed;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pollTimer.Dispose();
        OnBackStartPressed = null;
    }
}
