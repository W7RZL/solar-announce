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
}
