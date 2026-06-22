using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using DroneKurye.Data;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace DroneKurye.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ChatController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly IHttpClientFactory _httpClientFactory;

    public ChatController(AppDbContext db, IConfiguration config, IHttpClientFactory httpClientFactory)
    {
        _db = db;
        _config = config;
        _httpClientFactory = httpClientFactory;
    }

    public class ChatRequest
    {
        public string Message { get; set; } = string.Empty;
        public List<MessageItem>? History { get; set; }
    }

    public class MessageItem
    {
        public string Role { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
    }

    [HttpPost("send")]
    public async Task<IActionResult> Send([FromBody] ChatRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Message))
            return BadRequest(new { message = "Mesaj boş olamaz." });

        var role = User.FindFirstValue(ClaimTypes.Role) ?? "Guest";
        var isGuest = role == "Guest";
        var maxTokens = isGuest ? 300 : 1000;

        if (isGuest && (req.History?.Count ?? 0) >= 10)
            return Ok(new { reply = "Ücretsiz mesaj limitine ulaştınız. Sınırsız erişim için Premium'a geçin.", limited = true });

        var latest = await _db.DroneDataHistory
            .OrderByDescending(d => d.RecordedAt)
            .FirstOrDefaultAsync();

        var telemetryContext = latest != null
            ? $@"Anlık drone telemetri verisi ({latest.RecordedAt:HH:mm:ss} UTC itibarıyla):
- Konum: {latest.Latitude}, {latest.Longitude}
- İrtifa: {latest.Altitude} m
- Hız: {latest.Speed} m/s
- Batarya: {latest.BatteryPercent}%
- Sinyal: {latest.SignalStrength}%
- RTK Durumu: {latest.RtkStatus}
- Uçuş Modu: {latest.FlightMode}
- GPS Bağlı: {latest.GpsConnected}
- Engel Algılandı: {latest.ObstacleDetected}
- Rüzgar Seviyesi: {latest.WindLevel}/5
- Roll: {latest.Roll}° | Pitch: {latest.Pitch}° | Yaw: {latest.Yaw}°"
            : "Henüz telemetri verisi mevcut değil.";

        var systemPrompt = $@"Sen Drone Kurye sisteminin yapay zeka asistanısın. Drone Kurye, Eskişehir'de faaliyet gösteren hibrit bir insansız hava aracı (drone) kurye sistemidir.

Gerçek zamanlı drone telemetri verilerine erişimin var ve şu konularda yardımcı olabilirsin:
- Anlık drone durumu, konumu ve uçuş verileri
- Teslimat sistemi operasyonları
- DJI M300 RTK drone teknik özellikleri
- Batarya, sinyal ve uçuş modu bilgileri
- Rota ve teslimat bilgileri

{telemetryContext}

Kullanıcı rolü: {role}
{(isGuest ? "Not: Bu kullanıcı Ücretsiz plandadır. Uygun durumlarda Premium özelliklerden bahset." : "Bu kullanıcı tüm özelliklere erişimi olan bir Premium abonedir.")}

Kısa, yardımcı ve doğru cevaplar ver. Telemetri değerleriyle ilgili sorularda yukarıdaki verileri kullan.
Her zaman Türkçe yanıt ver.";

        var groqKey = _config["AI:GroqApiKey"];
        var geminiKey = _config["AI:GeminiApiKey"];

        var messages = new List<MessageItem>();
        if (req.History != null)
            messages.AddRange(req.History);
        messages.Add(new MessageItem { Role = "user", Content = req.Message });

        string? reply = null;
        string? provider = null;

        if (!string.IsNullOrEmpty(groqKey))
        {
            reply = await TryGroq(groqKey, systemPrompt, messages, maxTokens);
            if (reply != null) provider = "Groq";
        }

        if (reply == null && !string.IsNullOrEmpty(geminiKey))
        {
            reply = await TryGemini(geminiKey, systemPrompt, messages, maxTokens);
            if (reply != null) provider = "Gemini";
        }

        if (reply == null)
            return StatusCode(500, new { message = "Tüm yapay zeka sağlayıcıları başarısız oldu." });

        return Ok(new { reply, limited = false, role, provider });
    }

    private async Task<string?> TryGroq(string apiKey, string systemPrompt, List<MessageItem> messages, int maxTokens)
    {
        try
        {
            var client = _httpClientFactory.CreateClient();
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            var groqMessages = new List<object> { new { role = "system", content = systemPrompt } };
            foreach (var m in messages)
                groqMessages.Add(new { role = m.Role, content = m.Content });

            var body = new
            {
                model = "llama-3.3-70b-versatile",
                messages = groqMessages,
                max_tokens = maxTokens
            };

            var response = await client.PostAsync(
                "https://api.groq.com/openai/v1/chat/completions",
                new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));

            if (!response.IsSuccessStatusCode) return null;

            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();
        }
        catch
        {
            return null;
        }
    }

    private async Task<string?> TryGemini(string apiKey, string systemPrompt, List<MessageItem> messages, int maxTokens)
    {
        try
        {
            var client = _httpClientFactory.CreateClient();

            var contents = messages.Select(m => new
            {
                role = m.Role == "assistant" ? "model" : "user",
                parts = new[] { new { text = m.Content } }
            }).ToList<object>();

            var body = new
            {
                systemInstruction = new { parts = new[] { new { text = systemPrompt } } },
                contents,
                generationConfig = new { maxOutputTokens = maxTokens }
            };

            var url = $"https://generativelanguage.googleapis.com/v1beta/models/gemini-2.0-flash:generateContent?key={apiKey}";
            var response = await client.PostAsync(
                url,
                new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));

            if (!response.IsSuccessStatusCode) return null;

            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement
                .GetProperty("candidates")[0]
                .GetProperty("content")
                .GetProperty("parts")[0]
                .GetProperty("text")
                .GetString();
        }
        catch
        {
            return null;
        }
    }
}
