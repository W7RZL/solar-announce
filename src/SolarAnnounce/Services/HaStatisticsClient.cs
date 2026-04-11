using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using SolarAnnounce.Models;
using SolarAnnounce.Options;

namespace SolarAnnounce.Services;

public sealed class HaStatisticsClient : IHaStatisticsClient
{
    private readonly Func<IHaWebSocketTransport> _transportFactory;
    private readonly HaClientOptions _options;
    private readonly ILogger<HaStatisticsClient> _logger;

    // Production ctor — uses the real transport.
    public HaStatisticsClient(HaClientOptions options, ILogger<HaStatisticsClient> logger)
        : this(() => new HaWebSocketTransport(), options, logger)
    {
    }

    // Test ctor — lets tests inject a fake transport.
    internal HaStatisticsClient(
        Func<IHaWebSocketTransport> transportFactory,
        HaClientOptions options,
        ILogger<HaStatisticsClient> logger)
    {
        _transportFactory = transportFactory;
        _options = options;
        _logger = logger;
    }

    public async Task<HaStatisticsResult> GetTodaysHourlyStatisticsAsync(
        CancellationToken cancellationToken = default)
    {
        var (startLocal, endLocal, localDate) = ComputeTodayWindow(_options.Timezone);

        var wsUri = BuildWebSocketUri(_options.Url);
        await using var transport = _transportFactory();
        await transport.ConnectAsync(wsUri, cancellationToken);

        // 1. auth_required
        var authRequired = await transport.ReceiveJsonAsync(cancellationToken);
        EnsureType(authRequired, "auth_required");

        // 2. send auth
        var authMsg = JsonSerializer.Serialize(new
        {
            type = "auth",
            access_token = _options.Token,
        });
        await transport.SendJsonAsync(authMsg, cancellationToken);

        // 3. auth_ok
        var authResult = await transport.ReceiveJsonAsync(cancellationToken);
        EnsureType(authResult, "auth_ok");

        // 4. statistics_during_period request
        var request = JsonSerializer.Serialize(new
        {
            id = 1,
            type = "recorder/statistics_during_period",
            start_time = startLocal.ToString("o"),
            end_time = endLocal.ToString("o"),
            statistic_ids = new[]
            {
                _options.SolarSensor,
                _options.GridImportSensor,
                _options.GridExportSensor,
            },
            period = "hour",
            types = new[] { "change" },
        });
        await transport.SendJsonAsync(request, cancellationToken);

        // 5. result
        var resultJson = await transport.ReceiveJsonAsync(cancellationToken);
        var result = ParseStatisticsResult(resultJson, localDate);

        await transport.CloseAsync(cancellationToken);
        return result;
    }

    private static (DateTimeOffset startLocal, DateTimeOffset endLocal, DateOnly localDate)
        ComputeTodayWindow(string timezone)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(timezone);
        var utcNow = DateTimeOffset.UtcNow;
        var nowLocal = TimeZoneInfo.ConvertTime(utcNow, tz);
        var localDate = DateOnly.FromDateTime(nowLocal.DateTime);

        // Midnight local today — derive the offset through the tz at that
        // instant, not via nowLocal.Offset, so DST transition days stay correct.
        var midnightUnspecified = new DateTime(
            localDate.Year, localDate.Month, localDate.Day,
            0, 0, 0, DateTimeKind.Unspecified);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(midnightUnspecified, tz);
        var startOffset = tz.GetUtcOffset(startUtc);
        var startLocal = new DateTimeOffset(startUtc).ToOffset(startOffset);

        return (startLocal, nowLocal, localDate);
    }

    private static Uri BuildWebSocketUri(string httpUrl)
    {
        var u = new Uri(httpUrl);
        var scheme = u.Scheme == "https" ? "wss" : "ws";
        return new Uri($"{scheme}://{u.Host}:{u.Port}/api/websocket");
    }

    private static void EnsureType(string json, string expected)
    {
        var node = JsonNode.Parse(json)
            ?? throw new InvalidOperationException("Empty HA response");
        var type = (string?)node["type"];
        if (type != expected)
            throw new InvalidOperationException(
                $"Expected HA message type '{expected}', got '{type}'");
    }

    private HaStatisticsResult ParseStatisticsResult(string json, DateOnly localDate)
    {
        var root = JsonNode.Parse(json)!.AsObject();

        var success = (bool?)root["success"] ?? false;
        if (!success)
        {
            var error = (string?)root["error"]?["message"] ?? "unknown error";
            throw new InvalidOperationException($"HA statistics request failed: {error}");
        }

        var result = root["result"]?.AsObject();
        if (result is null)
            throw new InvalidOperationException("HA response missing 'result' field");

        return new HaStatisticsResult(
            LocalDate: localDate,
            SolarProduction: ParseBuckets(result, _options.SolarSensor),
            GridImport: ParseBuckets(result, _options.GridImportSensor),
            GridExport: ParseBuckets(result, _options.GridExportSensor));
    }

    private static IReadOnlyList<HourlyBucket> ParseBuckets(JsonObject result, string sensorId)
    {
        if (!result.TryGetPropertyValue(sensorId, out var node) || node is null)
            return Array.Empty<HourlyBucket>();

        var list = new List<HourlyBucket>();
        foreach (var item in node.AsArray())
        {
            var obj = item!.AsObject();
            var startNode = obj["start"]
                ?? throw new InvalidOperationException(
                    $"HA bucket for {sensorId} missing 'start' field");
            if (!obj.TryGetPropertyValue("change", out var changeNode) || changeNode is null)
                throw new InvalidOperationException(
                    $"HA bucket for {sensorId} missing 'change' field — " +
                    $"verify the HA version supports \"types\": [\"change\"]");
            var kwh = (double)changeNode!;
            var hourStart = ParseBucketStart(startNode, sensorId);
            list.Add(new HourlyBucket(hourStart, kwh));
        }
        return list;
    }

    /// <summary>
    /// Parses a bucket's 'start' field. HA 2023.3+ returns this as a Unix
    /// millisecond timestamp (JSON number). Older versions returned an
    /// ISO-8601 string. Accept both so the client is robust across versions.
    /// </summary>
    private static DateTimeOffset ParseBucketStart(JsonNode startNode, string sensorId)
    {
        var value = startNode.AsValue();
        if (value.TryGetValue<double>(out var ms))
        {
            return DateTimeOffset.FromUnixTimeMilliseconds((long)ms);
        }
        if (value.TryGetValue<string>(out var str) && str is not null)
        {
            return DateTimeOffset.Parse(str);
        }
        throw new InvalidOperationException(
            $"HA bucket for {sensorId} has 'start' in unsupported JSON type " +
            "(expected number of Unix milliseconds or ISO-8601 string)");
    }
}
