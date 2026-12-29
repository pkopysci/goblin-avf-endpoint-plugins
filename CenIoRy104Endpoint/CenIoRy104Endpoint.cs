using Crestron.SimplSharp;
using Crestron.SimplSharpPro;
using Crestron.SimplSharpPro.GeneralIO;
using goblin_tools.GenericEventArgs;
using goblin_tools.Logging;
using goblin_tools.Logging.LoggingTypes;
using GoblinDomain.Data.EndpointData;
using GoblinHardware;
using GoblinHardware.BaseDevice;
using GoblinHardware.EndpointDevices;

namespace CenIo102Endpoint;

public class CenIoRy104Endpoint :
BaseDevice,
IEndpointDevice,
IRelayDevice,
ICrestronDevice,
IDisposable
{
    private CenIoRy104? _device;
    private CrestronControlSystem? _processor;
    private bool _disposed;
    private readonly Dictionary<int, CTimer> _pulseTimers = new();
    private readonly object _timerLock = new();

    /// <summary>
    /// Creates a new instance of <see cref="CenIoRy401RelayDevice"/>.
    /// </summary>
    public CenIoRy104Endpoint()
    {
        Manufacturer = "Crestron";
        Model = "CEN-IO-RY104";
    }

    /// <inheritdoc />
    ~CenIoRy104Endpoint()
    {
        Dispose(false);
    }

    /// <inheritdoc />
    public void SetControlSystem(CrestronControlSystem controlSystem)
    {
        _processor = controlSystem;
    }

    /// <inheritdoc />
    public void Initialize(Endpoint configData)
    {
        if (_processor == null) return;

        Id = configData.Id;
        Label = configData.Id;
        _device = new CenIoRy104((uint)configData.Port, _processor);
        _device.OnlineStatusChange += OnlineStatusChangeHandler;

        foreach (var relay in _device.RelayPorts)
        {
            if (relay == null) continue;
            relay.StateChange += RelayStateChangeHandler;
        }
    }

    /// <inheritdoc/>
    public event EventHandler<GenericDualEventArgs<string, int>>? RelayChanged;

    /// <inheritdoc/>
    public bool IsRegistered => CheckRegistered();

    /// <inheritdoc/>
    public bool SupportsRelays => true;

    /// <inheritdoc/>
    public bool SupportsRs232 => false;

    /// <inheritdoc/>
    public void Register()
    {
        Logger.Debug(
            LogServiceTypes.Hardware,
            LogDeviceTypes.Endpoint,
            Id,
            "Registering device...");

        if (CheckRegistered())
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                Id,
                "Device already registered.");
            return;
        }

        if (_device?.Register() != eDeviceRegistrationUnRegistrationResponse.Success)
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                Id,
                $"Failed to register device: {_device?.RegistrationFailureReason}");
        }
    }

    /// <inheritdoc/>
    public bool? GetCurrentRelayState(int index)
    {
        if (!CheckRegistered())
        {
            return false;
        }

        return index <= _device?.RelayPorts.Count ? _device.RelayPorts[(uint)index]?.State : false;
    }

    /// <inheritdoc/>
    public void PulseRelay(int index, int timeMs)
    {
        Logger.Debug(
            LogServiceTypes.Hardware,
            LogDeviceTypes.Endpoint,
            Id,
            $"PulseRelay({index},{timeMs})");

        if (!CheckRegistered())
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                Id,
                $"PulseRelay() - device is not registered.");
            return;
        }

        if (index > _device?.RelayPorts.Count)
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                Id,
                $"PulseRelay() - index {index} is greater than the number of supported relays.");
            return;
        }

        _device?.RelayPorts[(uint)index]?.Close();

        lock (_timerLock)
        {
            if (_pulseTimers.TryGetValue(index, out var existing))
            {
                existing.Reset(timeMs);
            }
            else
            {
                _pulseTimers[index] = new CTimer(_ =>
                {
                    if (CheckRegistered())
                        _device?.RelayPorts[(uint)index]?.Open();

                    lock (_timerLock)
                    {
                        if (_pulseTimers.Remove(index, out var t))
                            t.Dispose();
                    }
                }, timeMs);
            }
        }
    }

    /// <inheritdoc/>
    public void LatchRelayClosed(int index)
    {
        if (!CheckRegistered())
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                Id,
                "LatchRelayClosed() - device is not registered.");
            return;
        }

        if (index > _device?.RelayPorts.Count)
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                Id,
                $"LatchRelayClosed() - index {index} is greater than the number of supported relays.");
            return;
        }

        _device?.RelayPorts[(uint)index]?.Close();
    }

    /// <inheritdoc/>
    public void LatchRelayOpen(int index)
    {
        if (!CheckRegistered())
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                Id,
                "LatchRelayOpen() - device is not registered.");
            return;
        }

        if (index > _device?.RelayPorts.Count)
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                Id,
                $"Index {index} is greater than the number of supported relays.");
            return;
        }

        _device?.RelayPorts[(uint)index]?.Open();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    private void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        if (disposing)
        {
            if (CheckRegistered())
            {
                foreach (var relay in _device!.RelayPorts)
                {
                    relay?.Open();
                }

                _device.UnRegister();
                _device.Dispose();
            }

            lock (_timerLock)
            {
                foreach (var t in _pulseTimers.Values)
                {
                    t.Stop();
                    t.Dispose();
                }
                _pulseTimers.Clear();
            }

        }

        _disposed = true;
    }

    private void OnlineStatusChangeHandler(GenericBase currentDevice, OnlineOfflineEventArgs args)
    {
        IsOnline = args.DeviceOnLine;
        NotifyOnlineStatus();
    }

    private void RelayStateChangeHandler(Relay relay, RelayEventArgs args)
    {
        Logger.Debug(
            LogServiceTypes.Hardware,
            LogDeviceTypes.Endpoint,
            Id,
            $"Relay event for relay {relay.ID}: {args.State}");

        var temp = RelayChanged;
        temp?.Invoke(this, new GenericDualEventArgs<string, int>(Id, (int)relay.ID));
    }

    private bool CheckRegistered()
    {
        return _processor != null && _device is { Registered: true };
    }
}