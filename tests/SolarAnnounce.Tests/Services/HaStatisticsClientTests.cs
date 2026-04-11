using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using SolarAnnounce.Models;
using SolarAnnounce.Options;
using SolarAnnounce.Services;
using Xunit;

namespace SolarAnnounce.Tests.Services;

public class HaStatisticsClientTests
{
    /// <summary>
    /// Scripted fake transport. Each call to SendJsonAsync / ReceiveJsonAsync
    /// advances through _script in order. Test asserts the sends match
    /// expectations and injects canned receives.
    /// </summary>
    private sealed class FakeHaWebSocketTransport : IHaWebSocketTransport
    {
        private readonly Queue<ScriptEntry> _script;
        public Uri? ConnectedTo { get; private set; }
        public bool Closed { get; private set; }

        public FakeHaWebSocketTransport(IEnumerable<ScriptEntry> script) =>
            _script = new Queue<ScriptEntry>(script);

        public Task ConnectAsync(Uri uri, CancellationToken ct)
        {
            ConnectedTo = uri;
            return Task.CompletedTask;
        }

        public Task SendJsonAsync(string json, CancellationToken ct)
        {
            var next = _script.Dequeue();
            if (next is not ScriptEntry.ExpectSend es)
                throw new InvalidOperationException($"Unexpected send: {json}");
            es.Verifier(json);
            return Task.CompletedTask;
        }

        public Task<string> ReceiveJsonAsync(CancellationToken ct)
        {
            var next = _script.Dequeue();
            if (next is not ScriptEntry.InjectReceive ir)
                throw new InvalidOperationException("Unexpected receive call");
            return Task.FromResult(ir.Json);
        }

        public Task CloseAsync(CancellationToken ct)
        {
            Closed = true;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private abstract record ScriptEntry
    {
        public sealed record ExpectSend(Action<string> Verifier) : ScriptEntry;
        public sealed record InjectReceive(string Json) : ScriptEntry;
    }

    private static string LoadFixture(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        var resourceName = asm.GetManifestResourceNames()
            .Single(n => n.EndsWith($"Fixtures.{name}", StringComparison.Ordinal));
        using var stream = asm.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static HaClientOptions TestOptions() => new(
        Url: "http://test-ha:8123",
        Token: "test-token",
        SolarSensor: "sensor.solar_production_energy",
        GridImportSensor: "sensor.grid_import_energy",
        GridExportSensor: "sensor.grid_export_energy",
        Timezone: "America/Los_Angeles");

    [Fact]
    public async Task GetTodaysHourlyStatisticsAsync_HappyPath_ReturnsPopulatedResult()
    {
        // Arrange: scripted transport — auth_required → auth → auth_ok → request → result
        var script = new List<ScriptEntry>
        {
            new ScriptEntry.InjectReceive("{\"type\":\"auth_required\",\"ha_version\":\"2026.3.3\"}"),
            new ScriptEntry.ExpectSend(json =>
            {
                var obj = JsonNode.Parse(json)!.AsObject();
                Assert.Equal("auth", (string?)obj["type"]);
                Assert.Equal("test-token", (string?)obj["access_token"]);
            }),
            new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\",\"ha_version\":\"2026.3.3\"}"),
            new ScriptEntry.ExpectSend(json =>
            {
                var obj = JsonNode.Parse(json)!.AsObject();
                Assert.Equal("recorder/statistics_during_period", (string?)obj["type"]);
                Assert.Equal("hour", (string?)obj["period"]);
                var types = obj["types"]!.AsArray();
                Assert.Single(types);
                Assert.Equal("change", (string?)types[0]);
                var ids = obj["statistic_ids"]!.AsArray();
                Assert.Equal(3, ids.Count);
            }),
            new ScriptEntry.InjectReceive(LoadFixture("HaResponse_Happy.json")),
        };
        var transport = new FakeHaWebSocketTransport(script);
        var client = new HaStatisticsClient(
            () => transport,
            TestOptions(),
            NullLogger<HaStatisticsClient>.Instance);

        // Act
        var result = await client.GetTodaysHourlyStatisticsAsync();

        // Assert
        Assert.Equal(20, result.SolarProduction.Count);
        Assert.Equal(20, result.GridImport.Count);
        Assert.Equal(20, result.GridExport.Count);
        // Daily total from the Happy fixture = 26.54
        var dailyTotal = result.SolarProduction.Sum(b => b.Kwh);
        Assert.Equal(26.54, dailyTotal, precision: 2);
        Assert.True(transport.Closed, "Client should close the transport after use");
    }

    [Fact]
    public async Task GetTodaysHourlyStatisticsAsync_PartialDay_ReturnsOnlyAvailableBuckets()
    {
        var script = new List<ScriptEntry>
        {
            new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
            new ScriptEntry.ExpectSend(_ => { }),
            new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\"}"),
            new ScriptEntry.ExpectSend(_ => { }),
            new ScriptEntry.InjectReceive(LoadFixture("HaResponse_Partial.json")),
        };
        var client = new HaStatisticsClient(
            () => new FakeHaWebSocketTransport(script),
            TestOptions(),
            NullLogger<HaStatisticsClient>.Instance);

        var result = await client.GetTodaysHourlyStatisticsAsync();

        Assert.Equal(2, result.SolarProduction.Count);
        Assert.Equal(2, result.GridImport.Count);
        Assert.Equal(2, result.GridExport.Count);
        Assert.Equal(0.0, result.SolarProduction.Sum(b => b.Kwh));
    }

    [Fact]
    public async Task GetTodaysHourlyStatisticsAsync_EmptyResult_ReturnsEmptyLists()
    {
        var script = new List<ScriptEntry>
        {
            new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
            new ScriptEntry.ExpectSend(_ => { }),
            new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\"}"),
            new ScriptEntry.ExpectSend(_ => { }),
            new ScriptEntry.InjectReceive(LoadFixture("HaResponse_Empty.json")),
        };
        var client = new HaStatisticsClient(
            () => new FakeHaWebSocketTransport(script),
            TestOptions(),
            NullLogger<HaStatisticsClient>.Instance);

        var result = await client.GetTodaysHourlyStatisticsAsync();

        Assert.Empty(result.SolarProduction);
        Assert.Empty(result.GridImport);
        Assert.Empty(result.GridExport);
    }

    [Fact]
    public async Task GetTodaysHourlyStatisticsAsync_AuthInvalid_Throws()
    {
        var script = new List<ScriptEntry>
        {
            new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
            new ScriptEntry.ExpectSend(_ => { }),
            new ScriptEntry.InjectReceive("{\"type\":\"auth_invalid\",\"message\":\"Invalid access token\"}"),
        };
        var client = new HaStatisticsClient(
            () => new FakeHaWebSocketTransport(script),
            TestOptions(),
            NullLogger<HaStatisticsClient>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GetTodaysHourlyStatisticsAsync());
        Assert.Contains("auth_ok", ex.Message);
    }

    [Fact]
    public async Task GetTodaysHourlyStatisticsAsync_ResultFailure_Throws()
    {
        var script = new List<ScriptEntry>
        {
            new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
            new ScriptEntry.ExpectSend(_ => { }),
            new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\"}"),
            new ScriptEntry.ExpectSend(_ => { }),
            new ScriptEntry.InjectReceive(
                "{\"id\":1,\"type\":\"result\",\"success\":false,\"error\":{\"message\":\"unknown entity\"}}"),
        };
        var client = new HaStatisticsClient(
            () => new FakeHaWebSocketTransport(script),
            TestOptions(),
            NullLogger<HaStatisticsClient>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GetTodaysHourlyStatisticsAsync());
        Assert.Contains("unknown entity", ex.Message);
    }

    [Fact]
    public async Task GetTodaysHourlyStatisticsAsync_MissingChangeField_Throws()
    {
        var script = new List<ScriptEntry>
        {
            new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
            new ScriptEntry.ExpectSend(_ => { }),
            new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\"}"),
            new ScriptEntry.ExpectSend(_ => { }),
            new ScriptEntry.InjectReceive(LoadFixture("HaResponse_MissingChange.json")),
        };
        var client = new HaStatisticsClient(
            () => new FakeHaWebSocketTransport(script),
            TestOptions(),
            NullLogger<HaStatisticsClient>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GetTodaysHourlyStatisticsAsync());
        Assert.Contains("change", ex.Message);
    }

    [Fact]
    public async Task GetTodaysHourlyStatisticsAsync_ExtraSensorsInResponse_AreIgnored()
    {
        const string responseWithExtra = """
        {
          "id": 1,
          "type": "result",
          "success": true,
          "result": {
            "sensor.solar_production_energy": [
              {"start": "2026-04-10T10:00:00-07:00", "end": "2026-04-10T11:00:00-07:00", "change": 3.9}
            ],
            "sensor.grid_import_energy": [
              {"start": "2026-04-10T10:00:00-07:00", "end": "2026-04-10T11:00:00-07:00", "change": 0.15}
            ],
            "sensor.grid_export_energy": [
              {"start": "2026-04-10T10:00:00-07:00", "end": "2026-04-10T11:00:00-07:00", "change": 2.95}
            ],
            "sensor.some_other_sensor": [
              {"start": "2026-04-10T10:00:00-07:00", "end": "2026-04-10T11:00:00-07:00", "change": 99.9}
            ]
          }
        }
        """;
        var script = new List<ScriptEntry>
        {
            new ScriptEntry.InjectReceive("{\"type\":\"auth_required\"}"),
            new ScriptEntry.ExpectSend(_ => { }),
            new ScriptEntry.InjectReceive("{\"type\":\"auth_ok\"}"),
            new ScriptEntry.ExpectSend(_ => { }),
            new ScriptEntry.InjectReceive(responseWithExtra),
        };
        var client = new HaStatisticsClient(
            () => new FakeHaWebSocketTransport(script),
            TestOptions(),
            NullLogger<HaStatisticsClient>.Instance);

        var result = await client.GetTodaysHourlyStatisticsAsync();

        Assert.Single(result.SolarProduction);
        Assert.Equal(3.9, result.SolarProduction[0].Kwh);
        Assert.Single(result.GridImport);
        Assert.Single(result.GridExport);
        // The unrelated sensor's 99.9 value never shows up in the result —
        // if it did, daily total aggregation downstream would be wrong.
        Assert.DoesNotContain(result.SolarProduction, b => b.Kwh == 99.9);
        Assert.DoesNotContain(result.GridImport, b => b.Kwh == 99.9);
        Assert.DoesNotContain(result.GridExport, b => b.Kwh == 99.9);
    }
}
