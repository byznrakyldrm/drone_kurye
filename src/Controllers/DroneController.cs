using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using DroneKurye.Data;
using DroneKurye.Middleware;
using System.Security.Claims;

namespace DroneKurye.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class DroneController : ControllerBase
{
    private readonly AppDbContext _db;
    public DroneController(AppDbContext db) => _db = db;

    /// <summary>History telemetry — filtered by time range</summary>
    [HttpGet("history")]
    public async Task<IActionResult> GetHistory([FromQuery] string range = "24h")
    {
        var role = User.FindFirstValue(ClaimTypes.Role);
        var isGuest = role == "Guest";

        // Time range
        var now = DateTime.UtcNow;
        DateTime from = range switch
        {
            "3d"  => now.AddDays(-3),
            "1w"  => now.AddDays(-7),
            "1m"  => now.AddDays(-30),
            _     => now.AddHours(-24) // default: 24h
        };

        // Guest can only see last 24h
        if (isGuest) from = now.AddHours(-24);

        var query = _db.DroneDataHistory
            .Where(d => d.RecordedAt >= from)
            .OrderByDescending(d => d.RecordedAt);

        var allInRange = await query.Select(d => new {
            d.RecordedAt,
            d.Latitude, d.Longitude, d.Altitude,
            d.Speed, d.BatteryPercent, d.SignalStrength,
            d.Roll, d.Pitch, d.Yaw,
            d.FlightMode, d.ObstacleDetected,
            d.WindLevel, d.RtkStatus
        }).ToListAsync();

        // Evenly sample across range — max 300 for guests, 600 for premium
        var maxPoints = isGuest ? 300 : 600;
        var sampled = allInRange.Count <= maxPoints
            ? allInRange
            : Enumerable.Range(0, maxPoints)
                .Select(i => allInRange[(int)((double)i * allInRange.Count / maxPoints)])
                .ToList();

        return Ok(sampled.OrderBy(d => d.RecordedAt));
    }

    /// <summary>Son telemetri kaydı</summary>
    [HttpGet("latest")]
    public async Task<IActionResult> GetLatest()
    {
        var latest = await _db.DroneDataHistory
            .OrderByDescending(d => d.RecordedAt)
            .FirstOrDefaultAsync();
        if (latest is null) return NotFound(new { message = "Henüz veri yok." });
        return Ok(latest);
    }

    /// <summary>Geçmiş özet istatistikler</summary>
    [HttpGet("stats")]
    public async Task<IActionResult> GetHistoryStats()
    {
        var total = await _db.DroneDataHistory.CountAsync();
        if (total == 0) return Ok(new { total = 0 });

        var data = await _db.DroneDataHistory.ToListAsync();
        return Ok(new {
            total,
            avgBattery    = Math.Round(data.Average(d => d.BatteryPercent), 1),
            avgSpeed      = Math.Round(data.Average(d => d.Speed), 1),
            avgAltitude   = Math.Round(data.Average(d => d.Altitude), 1),
            maxSpeed      = Math.Round(data.Max(d => d.Speed), 1),
            maxAltitude   = Math.Round(data.Max(d => d.Altitude), 1),
            minBattery    = data.Min(d => d.BatteryPercent),
            obstacleCount = data.Count(d => d.ObstacleDetected),
            firstRecord   = data.Min(d => d.RecordedAt),
            lastRecord    = data.Max(d => d.RecordedAt)
        });
    }
}
