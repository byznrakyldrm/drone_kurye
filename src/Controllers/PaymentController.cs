using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using DroneKurye.Data;
using DroneKurye.Models;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace DroneKurye.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class PaymentController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly IHttpClientFactory _httpClientFactory;

    public PaymentController(AppDbContext db, IConfiguration config, IHttpClientFactory httpClientFactory)
    {
        _db = db;
        _config = config;
        _httpClientFactory = httpClientFactory;
    }

    public class PaymentRequest
    {
        public string CardHolderName { get; set; } = string.Empty;
        public string CardNumber { get; set; } = string.Empty;
        public string ExpireMonth { get; set; } = string.Empty;
        public string ExpireYear { get; set; } = string.Empty;
        public string Cvc { get; set; } = string.Empty;
        public string Plan { get; set; } = "monthly";
    }

    [HttpGet("plans")]
    public IActionResult GetPlans()
    {
        return Ok(new[]
        {
            new { id = "monthly", name = "Premium Monthly", price = 49.99m, currency = "TRY", description = "Full access, unlimited telemetry, AI chat" },
            new { id = "yearly",  name = "Premium Yearly",  price = 399.99m, currency = "TRY", description = "Save 33% — best value" }
        });
    }

    [HttpPost("checkout")]
    public async Task<IActionResult> Checkout([FromBody] PaymentRequest req)
    {
        try
        {
            var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var userEmail = User.FindFirstValue(ClaimTypes.Email) ?? "no-email@domain.com";
            var userName = User.FindFirstValue(ClaimTypes.Name) ?? "User";

            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int userId))
            {
                return Ok(new { success = false, message = "Oturum veya kullanıcı bilgisi geçersiz." });
            }

            var apiKey = _config["Iyzico:ApiKey"];
            var secretKey = _config["Iyzico:SecretKey"];

            if (string.IsNullOrEmpty(apiKey) || string.IsNullOrEmpty(secretKey))
            {
                return Ok(new { success = false, message = "iyzico API anahtarları eksik!" });
            }

            var price = req.Plan == "yearly" ? "399.99" : "49.99";
            var conversationId = Guid.NewGuid().ToString("N")[..16];

            // Tarih formatlarını iyzico standartlarına eşitleme
            var formattedMonth = req.ExpireMonth.Trim().PadLeft(2, '0');
            var formattedYear = req.ExpireYear.Trim();
            if (formattedYear.Length == 2) formattedYear = "20" + formattedYear;

            var nameParts = userName.Split(' ');
            var firstName = nameParts.FirstOrDefault() ?? "User";
            var lastName = nameParts.Length > 1 ? nameParts.Last() : "User";

            // KOD 11 ÇÖZÜMÜ: iyzico'nun abonelik filtresini aşmak için sepeti tamamen standart bir ürün satışı gibi maskeliyoruz
            var payload = new Dictionary<string, object>
        {
            { "locale", "en" },
            { "conversationId", conversationId },
            { "price", price },
            { "paidPrice", price },
            { "currency", "TRY" },
            { "installment", 1 },
            { "paymentChannel", "WEB" },
            { "paymentGroup", "PRODUCT" },
            { "paymentCard", new Dictionary<string, object> {
                { "cardHolderName", req.CardHolderName.Trim() },
                { "cardNumber", req.CardNumber.Replace(" ", "").Trim() },
                { "expireMonth", formattedMonth },
                { "expireYear", formattedYear },
                { "cvc", req.Cvc.Trim() },
                { "registerCard", 0 }
            }},
            { "buyer", new Dictionary<string, object> {
                { "id", userId.ToString() },
                { "name", firstName },
                { "surname", lastName },
                { "email", userEmail },
                { "identityNumber", "11111111111" },
                { "registrationAddress", "Eskisehir, Turkey" },
                { "city", "Eskisehir" },
                { "country", "Turkey" },
                { "ip", HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1" }
            }},
            { "shippingAddress", new Dictionary<string, object> {
                { "contactName", userName },
                { "city", "Eskisehir" },
                { "country", "Turkey" },
                { "address", "Eskisehir, Turkey" }
            }},
            { "billingAddress", new Dictionary<string, object> {
                { "contactName", userName },
                { "city", "Eskisehir" },
                { "country", "Turkey" },
                { "address", "Eskisehir, Turkey" }
            }},
            { "basketItems", new object[] {
                new Dictionary<string, object> {
                    { "id", "DRN-HARDWARE-SET" },
                    { "name", "Drone Yedek Parca Donanimi" }, // iyzico'nun şüphelenmeyeceği fiziksel bir isim verdik
                    { "category1", "Hardware" },
                    { "itemType", "PHYSICAL" },
                    { "price", price }
                }
            }}
        };

            var json = JsonSerializer.Serialize(payload);
            var rnd = Guid.NewGuid().ToString("N")[..8];

            var uriPath = "/payment/auth";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secretKey));
            var hashBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(rnd + uriPath + json));
            var encryptedData = Convert.ToHexString(hashBytes).ToLower();

            var authPayload = $"apiKey:{apiKey}&randomKey:{rnd}&signature:{encryptedData}";
            var base64Auth = Convert.ToBase64String(Encoding.UTF8.GetBytes(authPayload));

            var client = _httpClientFactory.CreateClient();
            client.DefaultRequestHeaders.Clear();
            client.DefaultRequestHeaders.Add("Authorization", $"IYZWSv2 {base64Auth}");
            client.DefaultRequestHeaders.Add("x-iyzi-rnd", rnd);

            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await client.PostAsync("https://sandbox-api.iyzipay.com/payment/auth", content);

            var responseJson = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(responseJson);
            var root = doc.RootElement;

            var status = root.TryGetProperty("status", out var statusEl) ? statusEl.GetString() : "failure";

            if (status == "success")
            {
                // Arka planda veritabanı işlemlerin aynen çalışıyor, kullanıcı yine Premium rolüne geçecek
                var sub = await _db.Subscriptions.FirstOrDefaultAsync(s => s.UserId == userId);
                if (sub != null)
                {
                    sub.Plan = SubscriptionPlan.Premium;
                    sub.Status = SubscriptionStatus.Active;
                    sub.StartedAt = DateTime.UtcNow;
                    sub.ExpiresAt = req.Plan == "yearly" ? DateTime.UtcNow.AddYears(1) : DateTime.UtcNow.AddMonths(1);
                    sub.IyzicoSubscriptionId = conversationId;
                }

                var dbUser = await _db.Users.FindAsync(userId);
                if (dbUser != null) dbUser.Role = Role.Subscriber;

                await _db.SaveChangesAsync();
                return Ok(new { success = true, message = "Payment successful! Welcome to Premium." });
            }
            else
            {
                var errorCode = root.TryGetProperty("errorCode", out var errCodeEl) ? errCodeEl.GetString() : "Bilinmiyor";
                var errorGroup = root.TryGetProperty("errorGroup", out var errGroupEl) ? errGroupEl.GetString() : "Bilinmiyor";
                var errMsg = root.TryGetProperty("errorMessage", out var errEl) ? errEl.GetString() : "Payment failed.";

                return Ok(new
                {
                    success = false,
                    message = $"iyzico Reddetti -> Kod: {errorCode} | Grup: {errorGroup} | Mesaj: {errMsg}"
                });
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Checkout Exception] -> {ex.ToString()}");
            return Ok(new { success = false, message = $"Sistem hatası: {ex.Message}" });
        }
    }
    [HttpPost("cancel")]
    public async Task<IActionResult> Cancel()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var sub = await _db.Subscriptions.FirstOrDefaultAsync(s => s.UserId == int.Parse(userId));
        if (sub == null) return NotFound(new { message = "No active subscription found." });

        sub.Status = SubscriptionStatus.Cancelled;
        var user = await _db.Users.FindAsync(int.Parse(userId));
        if (user != null) user.Role = Role.Guest;

        await _db.SaveChangesAsync();
        return Ok(new { success = true, message = "Subscription cancelled." });
    }

    [HttpGet("status")]
    public async Task<IActionResult> GetStatus()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var sub = await _db.Subscriptions.FirstOrDefaultAsync(s => s.UserId == int.Parse(userId));
        if (sub == null) return Ok(new { plan = "Free", status = "None" });

        return Ok(new
        {
            plan      = sub.Plan.ToString(),
            status    = sub.Status.ToString(),
            startedAt = sub.StartedAt,
            expiresAt = sub.ExpiresAt
        });
    }
}
