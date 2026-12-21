using GlassDesk.Core.Models;
using GlassDesk.Core.Utils;
using GlassDesk.Native;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace GlassDesk.Services;

/// <summary>
/// Polls CPU, RAM, battery, network throughput, and subscribes to real-time Windows audio endpoint events.
/// </summary>
public sealed class SystemMonitorService : IDisposable, IMMNotificationClient
{
    private readonly SystemStatsNative _native = new();
    private readonly RingBuffer<double> _downHistory = new(42);
    private readonly RingBuffer<double> _upHistory = new(42);
    private readonly MMDeviceEnumerator _deviceEnumerator = new();
    private readonly System.Timers.Timer _timer;
    private readonly object _audioLock = new();

    private MMDevice? _watchedAudioDevice;
    private bool _isThrottled;

    public event Action<SystemStatsSnapshot>? StatsUpdated;
    public event Action<string, int, bool>? AudioStateChanged;

    public SystemMonitorService()
    {
        _timer = new System.Timers.Timer(1000);
        _timer.Elapsed += (_, _) => SampleAndEmit();
        _timer.AutoReset = true;
    }

    public void Start()
    {
        _native.ReadCpuUsagePercent();
        _native.ReadNetworkKbps();
        try { _deviceEnumerator.RegisterEndpointNotificationCallback(this); } catch { }
        AttachDefaultAudioEndpoint();
        _timer.Start();
    }

    public void SetThrottled(bool throttled)
    {
        if (_isThrottled == throttled)
        {
            return;
        }

        _isThrottled = throttled;
        _timer.Interval = throttled ? 4000 : 1000;
    }

    public void ToggleAudioMute()
    {
        lock (_audioLock)
        {
            if (_watchedAudioDevice is null)
            {
                AttachDefaultAudioEndpoint();
            }

            try
            {
                if (_watchedAudioDevice is not null)
                {
                    bool nextMute = !_watchedAudioDevice.AudioEndpointVolume.Mute;
                    _watchedAudioDevice.AudioEndpointVolume.Mute = nextMute;
                    EmitCurrentAudioState(_watchedAudioDevice);
                }
            }
            catch { }
        }
    }

    public void AdjustAudioVolume(float deltaScalar)
    {
        lock (_audioLock)
        {
            if (_watchedAudioDevice is null)
            {
                AttachDefaultAudioEndpoint();
            }

            try
            {
                if (_watchedAudioDevice is not null)
                {
                    float current = _watchedAudioDevice.AudioEndpointVolume.MasterVolumeLevelScalar;
                    float next = Math.Clamp(current + deltaScalar, 0f, 1f);
                    _watchedAudioDevice.AudioEndpointVolume.MasterVolumeLevelScalar = next;
                    if (next > 0f && _watchedAudioDevice.AudioEndpointVolume.Mute)
                    {
                        _watchedAudioDevice.AudioEndpointVolume.Mute = false;
                    }
                    EmitCurrentAudioState(_watchedAudioDevice);
                }
            }
            catch { }
        }
    }

    public (string Name, int VolumePercent, bool Muted) GetCurrentAudioState()
    {
        lock (_audioLock)
        {
            if (_watchedAudioDevice is null)
            {
                AttachDefaultAudioEndpoint();
            }

            return ReadAudioDeviceState(_watchedAudioDevice);
        }
    }

    private void AttachDefaultAudioEndpoint()
    {
        lock (_audioLock)
        {
            if (_watchedAudioDevice is not null)
            {
                try { _watchedAudioDevice.AudioEndpointVolume.OnVolumeNotification -= OnAudioVolumeNotification; } catch { }
                _watchedAudioDevice.Dispose();
                _watchedAudioDevice = null;
            }

            try
            {
                _watchedAudioDevice = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                _watchedAudioDevice.AudioEndpointVolume.OnVolumeNotification += OnAudioVolumeNotification;
                EmitCurrentAudioState(_watchedAudioDevice);
            }
            catch
            {
                _watchedAudioDevice = null;
            }
        }
    }

    private void OnAudioVolumeNotification(AudioVolumeNotificationData data)
    {
        string name = "Audio Output";
        lock (_audioLock)
        {
            if (_watchedAudioDevice is not null)
            {
                try { name = _watchedAudioDevice.FriendlyName; } catch { }
            }
        }

        int vol = Math.Clamp((int)Math.Round(data.MasterVolume * 100f), 0, 100);
        AudioStateChanged?.Invoke(name, vol, data.Muted);
    }

    private void EmitCurrentAudioState(MMDevice? device)
    {
        var (name, vol, muted) = ReadAudioDeviceState(device);
        AudioStateChanged?.Invoke(name, vol, muted);
    }

    private static (string Name, int VolumePercent, bool Muted) ReadAudioDeviceState(MMDevice? device)
    {
        if (device is null)
        {
            return ("Audio Output", 0, false);
        }

        try
        {
            int vol = (int)Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100f);
            bool muted = device.AudioEndpointVolume.Mute;
            return (device.FriendlyName, Math.Clamp(vol, 0, 100), muted);
        }
        catch
        {
            return ("Audio Output", 0, false);
        }
    }

    private void SampleAndEmit()
    {
        try
        {
            double cpu = _native.ReadCpuUsagePercent();
            double clock = _native.ReadCpuClockGHz();
            var (ramUsed, ramTotal, ramPct) = _native.ReadMemory();
            var (hasBattery, batteryPct, isCharging) = _native.ReadBattery();
            var (downKbps, upKbps) = _native.ReadNetworkKbps();

            _downHistory.Push(downKbps);
            _upHistory.Push(upKbps);

            var (audioName, audioVol, audioMuted) = GetCurrentAudioState();

            var snapshot = new SystemStatsSnapshot(
                CpuPercent: cpu,
                CpuClockGHz: clock,
                LogicalThreads: Environment.ProcessorCount,
                RamUsedGb: ramUsed,
                RamTotalGb: ramTotal,
                RamPercent: ramPct,
                HasBattery: hasBattery,
                BatteryPercent: batteryPct,
                IsCharging: isCharging,
                Uptime: TimeSpan.FromMilliseconds(Environment.TickCount64),
                NetworkDownKbps: downKbps,
                NetworkUpKbps: upKbps,
                NetworkDownHistory: _downHistory.ToArray(),
                NetworkUpHistory: _upHistory.ToArray(),
                AudioDeviceName: audioName,
                AudioVolumePercent: audioVol,
                AudioMuted: audioMuted);

            StatsUpdated?.Invoke(snapshot);
        }
        catch
        {
            // Keep background timer resilient.
        }
    }

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia)
        {
            AttachDefaultAudioEndpoint();
        }
    }

    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) { }
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) { }
    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Dispose();
        try { _deviceEnumerator.UnregisterEndpointNotificationCallback(this); } catch { }
        lock (_audioLock)
        {
            if (_watchedAudioDevice is not null)
            {
                try { _watchedAudioDevice.AudioEndpointVolume.OnVolumeNotification -= OnAudioVolumeNotification; } catch { }
                _watchedAudioDevice.Dispose();
                _watchedAudioDevice = null;
            }
        }
        _deviceEnumerator.Dispose();
    }
}
