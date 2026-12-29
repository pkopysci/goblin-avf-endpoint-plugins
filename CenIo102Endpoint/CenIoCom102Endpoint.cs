using Crestron.SimplSharpPro;
using Crestron.SimplSharpPro.GeneralIO;
using goblin_tools.Logging;
using goblin_tools.Logging.LoggingTypes;
using goblin_tools.SerialComs;
using GoblinDomain.Data.EndpointData;
using GoblinHardware;
using GoblinHardware.BaseDevice;
using GoblinHardware.EndpointDevices;

namespace CenIo102Endpoint;

public class CenIoCom102Endpoint : BaseDevice, IEndpointDevice, ICrestronDevice, ISerialEndpoint
{
    private readonly List<ISerialPort> _serialPorts = [];
    private CenIoCom102? _device;
    private CrestronControlSystem? _processor;

    public bool IsRegistered => _processor != null && _device is { Registered: true };
    public bool SupportsRelays => false;
    public bool SupportsIr => false;
    public bool SupportsRs232 => true;
    
    public void SetControlSystem(CrestronControlSystem controlSystem) => _processor = controlSystem;

    public void Initialize(Endpoint configData)
    {
        if (_processor == null)
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                configData.Id,
                "Initialize() - Call SetControlSystem() first.");
            
            return;
        }
        
        Logger.Debug(
            LogServiceTypes.Hardware,
            LogDeviceTypes.Endpoint,
            configData.Id,
            "Initialize()");
        
        IsInitialized = false;
        Id = configData.Id;
        Manufacturer = string.IsNullOrWhiteSpace(configData.Manufacturer) ? "Crestron" : configData.Manufacturer;
        Model =  string.IsNullOrWhiteSpace(configData.Model) ? "CEN-IO-COM-102" : configData.Model;
        _device = new CenIoCom102((uint)configData.Port, _processor);
        _device.OnlineStatusChange += DeviceOnOnlineStatusChange;

        foreach (var port in _device.ComPorts)
        {
            if (port == null) continue;
            _serialPorts.Add(new CrestronComPort( $"{Id}.{port}", port));
        }
        
        IsInitialized = true;
    }

    public void Register()
    {
        if (_processor == null || _device == null)
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                string.IsNullOrWhiteSpace(Id) ? nameof(CenIoCom102Endpoint) : Id,
                $"Registration failed. Please call SetControlSystem() and Initialize() first.");
            return;
        }
        
        Logger.Debug(LogServiceTypes.Hardware,
            LogDeviceTypes.Endpoint,
            Id,
            "Register()");
        
        if (_device.Register() != eDeviceRegistrationUnRegistrationResponse.Success)
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                string.IsNullOrWhiteSpace(Id) ? nameof(CenIoCom102Endpoint) : Id,
                $"Registration failed: {_device.RegistrationFailureReason}");
        }
    }

    public ISerialPort GetComPort(int port)
    {
        Logger.Debug(LogServiceTypes.Hardware,
            LogDeviceTypes.Endpoint,
            Id,
            $"GetComPort({port})");
        
        if (!CheckInit(nameof(GetComPort))) throw new InvalidOperationException();
        
        if (port > _serialPorts.Count || port < 1)
        {
            Logger.Error(
                LogServiceTypes.Hardware,
                LogDeviceTypes.Endpoint,
                Id,
                $"{port} is out of range. it must be between 1 and {_serialPorts.Count}. ");

            throw new ArgumentOutOfRangeException(nameof(port), port, "Target port does not exist.");
        }

        return _serialPorts[port - 1];
    }
    
    private void DeviceOnOnlineStatusChange(GenericBase currentDevice, OnlineOfflineEventArgs args)
    {
        IsOnline = args.DeviceOnLine;
        
        Logger.Debug(
            LogServiceTypes.Hardware,
            LogDeviceTypes.Endpoint,
            Id,
            $"Device online status changed: {args.DeviceOnLine}");
        
        NotifyOnlineStatus();
    }

    private bool CheckInit(string callingMethodName)
    {
        if (_processor != null && _device is { Registered: true }) return true;
        
        Logger.Error(
            LogServiceTypes.Hardware,
            LogDeviceTypes.Endpoint,
            string.IsNullOrWhiteSpace(Id) ? nameof(CenIoCom102Endpoint) : Id,
            $"{callingMethodName}() - Device is not initialized.");
        
        return false;
    }
}
