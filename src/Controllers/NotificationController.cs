using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using DroneKurye.Data;
using System.Security.Claims;

namespace DroneKurye.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize]
public class NotificationController : ControllerBase
{
    private readonly AppDbContext _db;
    public NotificationController(AppDbContext db) => _db = db;

    private int CurrentUserId =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    [HttpGet]
    public async Task<IActionResult> GetNotifications()
    {
        var userId = CurrentUserId;
        var notifications = await _db.Notifications
            .Where(n => n.UserId == null || n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .Take(50)
            .Select(n => new
            {
                n.Id,
                Type = n.Type.ToString(),
                n.Message,
                n.IsRead,
                n.CreatedAt
            })
            .ToListAsync();

        return Ok(notifications);
    }

    [HttpPut("{id}/read")]
    public async Task<IActionResult> MarkRead(int id)
    {
        var userId = CurrentUserId;
        var notif = await _db.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && (n.UserId == null || n.UserId == userId));

        if (notif is null) return NotFound();

        notif.IsRead = true;
        await _db.SaveChangesAsync();
        return Ok(new { message = "Bildirim okundu olarak işaretlendi." });
    }

    [HttpPut("read-all")]
    public async Task<IActionResult> MarkAllRead()
    {
        var userId = CurrentUserId;
        var updated = await _db.Notifications
            .Where(n => (n.UserId == null || n.UserId == userId) && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));

        return Ok(new { updatedCount = updated });
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount()
    {
        var userId = CurrentUserId;
        var count = await _db.Notifications
            .CountAsync(n => (n.UserId == null || n.UserId == userId) && !n.IsRead);

        return Ok(new { unreadCount = count });
    }
}
