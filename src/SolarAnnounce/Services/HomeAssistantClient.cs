using System.Text;
using System.Text.Json;
using Serilog;
using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public class HomeAssistantClient : IHomeAssistantClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string _baseUrl;
    private readonly string _apiKey;
    private readonly string[] _ttsEntities;

    public HomeAssistantClient(
        IHttpClientFactory httpClientFactory,
        string baseUrl,
        string apiKey,
        string[] ttsEntities)
    {
        _httpClientFactory = httpClientFactory;
        _baseUrl = baseUrl.TrimEnd('/');
        _apiKey = apiKey;
        _ttsEntities = ttsEntities;
    }

    public async Task AnnounceSolarProductionAsync(SolarReport report, CancellationToken cancellationToken = default)
    {
        var message = report.HasProduction
            ? $"Solar production today was {report.DailyEnergy}"
            : "Bummer. Solar production today was a big fat zero.";

        foreach (var entity in _ttsEntities)
        {
            try
            {
                var client = _httpClientFactory.CreateClient("HomeAssistant");
                var request = new HttpRequestMessage(HttpMethod.Post,
                    $"{_baseUrl}/services/tts/google_cloud_say");
                request.Headers.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _apiKey);

                var payload = JsonSerializer.Serialize(new
                {
                    entity_id = entity,
                    message
                });
                request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

                var response = await client.SendAsync(request, cancellationToken);
                Log.Information("TTS announcement to {Entity}: {StatusCode}", entity, response.StatusCode);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to announce to {Entity}", entity);
            }
        }
    }
}
