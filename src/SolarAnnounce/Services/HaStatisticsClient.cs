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

    public async Task<HaStatisticsResult> GetHourlyStatisticsAsync(
        DateOnly? date = null,
        CancellationToken cancellationToken = default)
    {
        var (startLocal, endLocal, localDate, tz) = ComputeWindow(_options.Timezone, date);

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
        var result = ParseStatisticsResult(resultJson, localDate, tz);

        // 6. Optional second call: fossil/low-carbon energy computation.
        // When HA has an Electricity Maps (or similar CO₂-signal) integration
        // configured and we have the sensor's entity ID, we ask HA to compute
        // the fossil portion of grid_import for the same time range. HA uses
        // its own time-weighted integration against the CO₂ intensity sensor
        // — we do no math on this side beyond the final add.
        double? lowCarbonKwh = null;
        if (!string.IsNullOrWhiteSpace(_options.CO2IntensitySensor))
        {
            try
            {
                var fossilKwh = await FetchFossilEnergyAsync(
                    transport, startLocal, endLocal, cancellationToken);
                if (fossilKwh is double fossil)
                {
                    // Matches HA's Energy dashboard "Low-carbon" number exactly:
                    // it's the low-carbon portion of grid-imported energy only,
                    // NOT solar-on-site + grid_low_carbon. In the Sankey, solar
                    // is its own category — the "Low-carbon" circle shows just
                    // the clean portion of what came from the utility.
                    var importTotal = result.GridImport.Sum(b => b.Kwh);
                    lowCarbonKwh = Math.Max(0, importTotal - fossil);
                    _logger.LogInformation(
                        "Low-carbon: {LowCarbon:F2} kWh (grid_import={Import:F2} − fossil_import={Fossil:F2})",
                        lowCarbonKwh, importTotal, fossil);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Fossil energy lookup failed; low-carbon metric will be omitted");
            }

            result = result with { LowCarbonKwh = lowCarbonKwh };
        }

        await transport.CloseAsync(cancellationToken);
        return result;
    }

    /// <summary>
    /// Calls HA's energy/fossil_energy_consumption WebSocket command to get
    /// the fossil portion of grid_import for the current time window.
    /// Returns total fossil kWh, or null if HA returned an error or empty result.
    /// HA does the time-weighted integration against the configured CO₂ intensity
    /// sensor; we just sum the per-period values it returns.
    /// </summary>
    private async Task<double?> FetchFossilEnergyAsync(
        IHaWebSocketTransport transport,
        DateTimeOffset startLocal,
        DateTimeOffset endLocal,
        CancellationToken cancellationToken)
    {
        var request = JsonSerializer.Serialize(new
        {
            id = 2,
            type = "energy/fossil_energy_consumption",
            start_time = startLocal.ToString("o"),
            end_time = endLocal.ToString("o"),
            energy_statistic_ids = new[] { _options.GridImportSensor },
            co2_statistic_id = _options.CO2IntensitySensor,
            period = "hour",
        });
        await transport.SendJsonAsync(request, cancellationToken);

        var responseJson = await transport.ReceiveJsonAsync(cancellationToken);
        _logger.LogDebug("Fossil energy response: {Response}", responseJson);

        var root = JsonNode.Parse(responseJson)?.AsObject()
            ?? throw new InvalidOperationException("Empty HA fossil response");

        if ((bool?)root["success"] != true)
        {
            var error = (string?)root["error"]?["message"] ?? "unknown error";
            _logger.LogWarning("energy/fossil_energy_consumption failed: {Error}", error);
            return null;
        }

        var result = root["result"]?.AsObject();
        if (result is null)
            return null;

        // HA's energy/fossil_energy_consumption response is a flat dict keyed
        // by ISO timestamp, not by entity ID:
        //   { "2026-04-10T07:00:00+00:00": 0.585, "2026-04-10T08:00:00+00:00": 0.499, ... }
        // Sum all the numeric values to get total fossil kWh for the window.
        double total = 0;
        foreach (var kvp in result)
        {
            if (kvp.Value is JsonValue v && v.TryGetValue<double>(out var d))
            {
                total += d;
            }
        }

        return total;
    }

    private static (DateTimeOffset startLocal, DateTimeOffset endLocal, DateOnly localDate, TimeZoneInfo tz)
        ComputeWindow(string timezone, DateOnly? date)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(timezone);
        var utcNow = DateTimeOffset.UtcNow;
        var nowLocal = TimeZoneInfo.ConvertTime(utcNow, tz);

        var localDate = date ?? DateOnly.FromDateTime(nowLocal.DateTime);

        // Midnight local for the target date — derive the offset through the tz
        // at that instant, not via nowLocal.Offset, so DST transition days stay correct.
        var midnightUnspecified = new DateTime(
            localDate.Year, localDate.Month, localDate.Day,
            0, 0, 0, DateTimeKind.Unspecified);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(midnightUnspecified, tz);
        var startOffset = tz.GetUtcOffset(startUtc);
        var startLocal = new DateTimeOffset(startUtc).ToOffset(startOffset);

        // End of the target date: midnight of the following day (full 24h for
        // historical days; for today this is still "now" to avoid requesting
        // buckets that haven't happened yet).
        DateTimeOffset endLocal;
        var todayLocal = DateOnly.FromDateTime(nowLocal.DateTime);
        if (localDate < todayLocal)
        {
            var nextDay = localDate.AddDays(1);
            var endMidnightUnspecified = new DateTime(
                nextDay.Year, nextDay.Month, nextDay.Day,
                0, 0, 0, DateTimeKind.Unspecified);
            var endUtc = TimeZoneInfo.ConvertTimeToUtc(endMidnightUnspecified, tz);
            var endOffset = tz.GetUtcOffset(endUtc);
            endLocal = new DateTimeOffset(endUtc).ToOffset(endOffset);
        }
        else
        {
            endLocal = nowLocal;
        }

        return (startLocal, endLocal, localDate, tz);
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

    private HaStatisticsResult ParseStatisticsResult(string json, DateOnly localDate, TimeZoneInfo tz)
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
            SolarProduction: ParseBuckets(result, _options.SolarSensor, tz),
            GridImport: ParseBuckets(result, _options.GridImportSensor, tz),
            GridExport: ParseBuckets(result, _options.GridExportSensor, tz));
    }

    private static IReadOnlyList<HourlyBucket> ParseBuckets(JsonObject result, string sensorId, TimeZoneInfo tz)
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
            var hourStart = ParseBucketStart(startNode, sensorId, tz);
            list.Add(new HourlyBucket(hourStart, kwh));
        }
        return list;
    }

    /// <summary>
    /// Parses a bucket's 'start' field and returns a DateTimeOffset whose
    /// offset matches the configured local timezone. HA 2023.3+ returns
    /// 'start' as a Unix millisecond timestamp (JSON number); older versions
    /// returned an ISO-8601 string. Both are accepted.
    ///
    /// The returned DateTimeOffset carries the *local* timezone offset at
    /// that instant, not UTC, so callers that read .Hour (e.g. the chart
    /// renderer bucketing by hour-of-day) get the local hour rather than
    /// the UTC hour. Without this conversion, a noon-PDT bucket whose
    /// Unix timestamp corresponds to 19:00 UTC would render in slot 19
    /// instead of slot 12.
    /// </summary>
    private static DateTimeOffset ParseBucketStart(JsonNode startNode, string sensorId, TimeZoneInfo tz)
    {
        var value = startNode.AsValue();
        DateTimeOffset instant;
        if (value.TryGetValue<double>(out var ms))
        {
            instant = DateTimeOffset.FromUnixTimeMilliseconds((long)ms);
        }
        else if (value.TryGetValue<string>(out var str) && str is not null)
        {
            instant = DateTimeOffset.Parse(str);
        }
        else
        {
            throw new InvalidOperationException(
                $"HA bucket for {sensorId} has 'start' in unsupported JSON type " +
                "(expected number of Unix milliseconds or ISO-8601 string)");
        }

        // Re-project the instant into the local timezone offset so
        // DateTimeOffset.Hour returns the local hour.
        var localOffset = tz.GetUtcOffset(instant);
        return instant.ToOffset(localOffset);
    }
}
