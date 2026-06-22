using DroneKurye.Data;
using DroneKurye.Hubs;
using DroneKurye.Models;
using Microsoft.AspNetCore.SignalR;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace DroneKurye.Services;

public interface IDroneSimulationService
{
    bool IsRunning { get; }
    void Start();
    void Stop();
    void SetVehicleRoute(List<double[]> path, bool isReturnToDepot = false);
    string Phase { get; }
    int DeliveryIdx { get; }
}

public class DroneSimulationService : BackgroundService, IDroneSimulationService
{
    private readonly IHubContext<DroneHub> _hub;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DroneSimulationService> _logger;

    private bool _isRunning = true;
    public bool IsRunning => _isRunning;
    public string Phase => _phase;
    public int DeliveryIdx => _deliveryIdx;

    private readonly Random _rng = new();
    private int _step = 0;
    private int _battery = 100;

    // Bildirim eşik takibi
    private bool _lowBatteryNotified = false;
    private DateTime _lastObstacleNotification = DateTime.MinValue;
    private string _lastFlightModeForNotif = "Normal";
    private bool _lastGpsConnected = true;

    public record DeliveryPoint(
        string Name,
        double BaseLat, double BaseLng,
        double DestLat, double DestLng
    );

    // Sabit teslimat noktaları — her döngüde aynı
    public static readonly DeliveryPoint[] Deliveries = new[]
    {
        new DeliveryPoint("Alpu Village Pharmacy",
            39.7620, 30.9480,
            39.8200, 31.0400),
        new DeliveryPoint("Sundiken Forest Tower",
            39.7200, 30.7800,
            39.6600, 30.6900),
        new DeliveryPoint("Bozan Plateau",
            39.8800, 30.5500,
            39.9500, 30.4800),
    };

    private int _deliveryIdx = 0;
    private string _phase = "waiting_route"; // waiting_route | to_base | to_dest | returning | return_to_depot

    public readonly double StartLat = 39.7767;
    public readonly double StartLng = 30.5206;

    private double _vehicleLat, _vehicleLng;
    private double _droneLat, _droneLng;
    private double _droneAlt = 5.0;
    private double _droneSpeed = 0;
    private string _flightMode = "Normal";
    private double _roll = 0;
    private double _pitch = 0;

    // Araç rota noktaları — frontend'den gelir
    private List<double[]> _roadPath = new();
    private int _pathIdx = 0;

    public DroneSimulationService(
        IHubContext<DroneHub> hub,
        IServiceScopeFactory scopeFactory,
        ILogger<DroneSimulationService> logger)
    {
        _hub = hub;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _vehicleLat = StartLat;
        _vehicleLng = StartLng;
        _droneLat   = StartLat;
        _droneLng   = StartLng;
    }

    public void Start() { _isRunning = true;  _logger.LogInformation("Simulation started."); }
    public void Stop()  { _isRunning = false; _logger.LogInformation("Simulation stopped."); }

    // Frontend ORS rotasını hesaplayıp buraya gönderir
    public void SetVehicleRoute(List<double[]> path, bool isReturnToDepot = false)
    {
        _roadPath = path;
        _pathIdx  = 0;
        _phase    = isReturnToDepot ? "return_to_depot" : "to_base";
        _logger.LogInformation("Route received: {count} points, phase={phase}", path.Count, _phase);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Başlangıçta frontend'den rota iste
        

        while (!stoppingToken.IsCancellationRequested)
        {
            if (_isRunning)
            {
                var telemetry = GenerateTelemetry();
                await _hub.Clients.Group("DroneWatchers")
                    .SendAsync("TelemetryUpdate", telemetry, stoppingToken);

                await CheckAndNotify(telemetry);

                if (_step % 10 == 0)
                    await SaveToDatabase(telemetry);
            }
            await Task.Delay(500, stoppingToken);
        }
    }

    // Frontend'den rota iste
    private async Task RequestRoute()
    {
        var isDepot = _deliveryIdx >= Deliveries.Length;
        _phase = "waiting_route";

        await _hub.Clients.All.SendAsync("RequestRoute", new
        {
            deliveryIdx     = _deliveryIdx,
            fromLat         = _vehicleLat,
            fromLng         = _vehicleLng,
            toLat           = isDepot ? StartLat : Deliveries[_deliveryIdx].BaseLat,
            toLng           = isDepot ? StartLng : Deliveries[_deliveryIdx].BaseLng,
            isReturnToDepot = isDepot
        });
        _logger.LogInformation("Route requested: delivery={idx} isDepot={depot}", _deliveryIdx, isDepot);
    }

    private TelemetryData GenerateTelemetry()
    {
        _step++;
        _battery = Math.Max(0, _battery - (_step % 80 == 0 ? 1 : 0));

        var del = _deliveryIdx < Deliveries.Length ? Deliveries[_deliveryIdx] : null;

        switch (_phase)
        {
            case "waiting_route":
                _droneSpeed = 0;
                break;

            case "to_base":
                // Araç ORS yolu üzerinde ilerliyor, drone araçta
                if (_pathIdx < _roadPath.Count)
                {
                    _vehicleLat = _roadPath[_pathIdx][0];
                    _vehicleLng = _roadPath[_pathIdx][1];
                    _pathIdx++;
                }
                _droneLat   = _vehicleLat;
                _droneLng   = _vehicleLng;
                _droneAlt   = 5.0;
                _droneSpeed = 10 + _rng.NextDouble() * 3;

                if (del != null && (_pathIdx >= _roadPath.Count ||
                    Distance(_vehicleLat, _vehicleLng, del.BaseLat, del.BaseLng) < 30))
                {
                    _vehicleLat = del.BaseLat;
                    _vehicleLng = del.BaseLng;
                    _droneLat   = del.BaseLat;
                    _droneLng   = del.BaseLng;
                    _phase = "to_dest";
                    _logger.LogInformation("{0}: Vehicle at base, drone taking off.", del.Name);
                }
                break;

            case "to_dest":
                if (del == null) break;
                _droneAlt   = Math.Min(150, _droneAlt + 3);
                _droneSpeed = 16 + _rng.NextDouble() * 4;
                MoveToward(ref _droneLat, ref _droneLng, del.DestLat, del.DestLng, 0.0003);

                if (Distance(_droneLat, _droneLng, del.DestLat, del.DestLng) < 20)
                {
                    _droneLat = del.DestLat;
                    _droneLng = del.DestLng;
                    _phase = "returning";
                    _logger.LogInformation("{0}: Delivered, drone returning.", del.Name);
                }
                break;

            case "returning":
                _droneAlt   = Math.Max(5, _droneAlt - 2);
                _droneSpeed = 12 + _rng.NextDouble() * 3;
                MoveToward(ref _droneLat, ref _droneLng, _vehicleLat, _vehicleLng, 0.0004);

                if (Distance(_droneLat, _droneLng, _vehicleLat, _vehicleLng) < 50)
                {
                    _droneLat = _vehicleLat;
                    _droneLng = _vehicleLng;
                    _droneAlt = 5;
                    _deliveryIdx++;
                    // Sonraki rota için frontend'e iste (depot dönüşü dahil)
                    _ = Task.Run(async () => await RequestRoute());
                }
                break;

            case "return_to_depot":
                // Araç ORS yolu üzerinde depot'a dönüyor
                if (_pathIdx < _roadPath.Count)
                {
                    _vehicleLat = _roadPath[_pathIdx][0];
                    _vehicleLng = _roadPath[_pathIdx][1];
                    _pathIdx++;
                }
                _droneLat   = _vehicleLat;
                _droneLng   = _vehicleLng;
                _droneAlt   = 5.0;
                _droneSpeed = 10 + _rng.NextDouble() * 3;

                if (_pathIdx >= _roadPath.Count ||
                    Distance(_vehicleLat, _vehicleLng, StartLat, StartLng) < 30)
                {
                    _vehicleLat  = StartLat;
                    _vehicleLng  = StartLng;
                    _droneLat    = StartLat;
                    _droneLng    = StartLng;
                    _battery     = 100;
                    _deliveryIdx = 0;
                    _logger.LogInformation("Back at depot. New delivery cycle starting.");
                    _ = Task.Run(async () => await RequestRoute());
                }
                break;
        }

        if      (_battery < 10) _flightMode = "Failsafe";
        else if (_battery < 20) _flightMode = "ReturnToHome";
        else                    _flightMode = "Normal";
        _roll = Math.Clamp(_roll + (_rng.NextDouble() * 0.6 - 0.3), -8, 8);
        _pitch = Math.Clamp(_pitch + (_rng.NextDouble() * 0.6 - 0.3), -8, 8);

        return new TelemetryData
        {
            Timestamp  = DateTime.UtcNow,
            Latitude   = Math.Round(_droneLat, 6),
            Longitude  = Math.Round(_droneLng, 6),
            Altitude   = Math.Round(_droneAlt, 1),
            Speed      = Math.Round(_droneSpeed, 1),
            BatteryPercent   = _battery,
            SignalStrength   = _rng.Next(65, 100),
            RtkStatus        = _step % 30 < 25 ? "Fix" : "Float",
            BaseStationConnected  = true,
            BaseStationDistance   = Math.Round(_rng.NextDouble() * 500 + 100, 1),
            AccelerationX = Math.Round(_rng.NextDouble() * 2 - 1, 2),
            AccelerationY = Math.Round(_rng.NextDouble() * 2 - 1, 2),
            AccelerationZ = Math.Round(9.8 + _rng.NextDouble() * 0.4 - 0.2, 2),
            GyroscopeX    = Math.Round(_rng.NextDouble() * 0.1, 3),
            GyroscopeY    = Math.Round(_rng.NextDouble() * 0.1, 3),
            GyroscopeZ    = Math.Round(_rng.NextDouble() * 0.1, 3),
            Roll = Math.Round(_roll + (_rng.NextDouble() * 0.6 - 0.3), 1),
            Pitch = Math.Round(_pitch + (_rng.NextDouble() * 0.6 - 0.3), 1),
            Yaw           = Math.Round(_rng.NextDouble() * 360, 1),
            GpsConnected     = true,
            ObstacleDetected = _rng.Next(0, 40) == 0,
            WindLevel        = _rng.Next(0, 4),
            CameraOk         = true,
            MotorsOk         = true,
            MotorRpms        = new[] { _rng.Next(3500,5000), _rng.Next(3500,5000), _rng.Next(3500,5000), _rng.Next(3500,5000) },
            FlightMode       = _flightMode,
            HmsMessage       = _battery < 20 ? "Low battery warning" : null,
            VehicleLat       = Math.Round(_vehicleLat, 6),
            VehicleLng       = Math.Round(_vehicleLng, 6)
        };
    }

    private static void MoveToward(ref double lat, ref double lng, double tLat, double tLng, double step)
    {
        var dLat = tLat - lat; var dLng = tLng - lng;
        var dist = Math.Sqrt(dLat * dLat + dLng * dLng);
        if (dist < step) { lat = tLat; lng = tLng; return; }
        lat += dLat / dist * step;
        lng += dLng / dist * step;
    }

    private static double Distance(double lat1, double lng1, double lat2, double lng2)
    {
        var dLat = lat2 - lat1; var dLng = lng2 - lng1;
        return Math.Sqrt(dLat * dLat + dLng * dLng) * 111000;
    }

    private async Task CheckAndNotify(TelemetryData t)
    {
        // a) Batarya %20 eşiğini ilk geçtiğinde
        if (t.BatteryPercent < 20 && !_lowBatteryNotified)
        {
            _lowBatteryNotified = true;
            await SendNotificationAsync(NotificationType.LowBattery,
                $"Batarya kritik seviyede: %{t.BatteryPercent}. Drone yakında otomatik dönüş yapacak.");
        }
        if (t.BatteryPercent >= 20) _lowBatteryNotified = false;

        // b) Engel algılandığında (10 sn debounce)
        if (t.ObstacleDetected && (DateTime.UtcNow - _lastObstacleNotification).TotalSeconds > 10)
        {
            _lastObstacleNotification = DateTime.UtcNow;
            await SendNotificationAsync(NotificationType.ObstacleDetected,
                "Engel tespit edildi! Drone güvenli yüksekliğe çıkıyor.");
        }

        // c) FlightMode Failsafe veya ReturnToHome'a geçtiğinde
        if (t.FlightMode != _lastFlightModeForNotif)
        {
            _lastFlightModeForNotif = t.FlightMode;
            if (t.FlightMode == "Failsafe")
                await SendNotificationAsync(NotificationType.Failsafe,
                    "Drone Failsafe moduna geçti! Acil iniş prosedürü başlatıldı.");
            else if (t.FlightMode == "ReturnToHome")
                await SendNotificationAsync(NotificationType.ReturnToHome,
                    "Drone dönüş moduna geçti. Batarya düşük, araça geri dönüyor.");
        }

        // d) GPS bağlantısı kesildiğinde
        if (!t.GpsConnected && _lastGpsConnected)
            await SendNotificationAsync(NotificationType.ConnectionLost, "GPS bağlantısı kesildi!");
        _lastGpsConnected = t.GpsConnected;
    }

    private async Task SendNotificationAsync(NotificationType type, string message)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Notifications.Add(new Notification
            {
                UserId = null,
                Type = type,
                Message = message,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            await _hub.Clients.All.SendAsync("ReceiveNotification", new
            {
                type = type.ToString(),
                message,
                createdAt = DateTime.UtcNow
            });

            _logger.LogInformation("Notification: [{type}] {msg}", type, message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Notification failed: {msg}", ex.Message);
        }
    }

    private async Task SaveToDatabase(TelemetryData t)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.DroneDataHistory.Add(new DroneDataHistory
            {
                RecordedAt = t.Timestamp,
                Latitude = t.Latitude, Longitude = t.Longitude, Altitude = t.Altitude,
                Speed = t.Speed, BatteryPercent = t.BatteryPercent, SignalStrength = t.SignalStrength,
                RtkStatus = t.RtkStatus, BaseStationConnected = t.BaseStationConnected,
                BaseStationDistance = t.BaseStationDistance,
                AccelerationX = t.AccelerationX, AccelerationY = t.AccelerationY, AccelerationZ = t.AccelerationZ,
                GyroscopeX = t.GyroscopeX, GyroscopeY = t.GyroscopeY, GyroscopeZ = t.GyroscopeZ,
                Roll = t.Roll, Pitch = t.Pitch, Yaw = t.Yaw,
                GpsConnected = t.GpsConnected, ObstacleDetected = t.ObstacleDetected,
                WindLevel = t.WindLevel, CameraOk = t.CameraOk, MotorsOk = t.MotorsOk,
                MotorRpms = t.MotorRpms, FlightMode = t.FlightMode, HmsMessages = t.HmsMessage
            });
            await db.SaveChangesAsync();
        }
        catch (Exception ex) { _logger.LogWarning("Telemetry save failed: {msg}", ex.Message); }
    }
}
