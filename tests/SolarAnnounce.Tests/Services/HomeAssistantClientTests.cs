using System.Net;
using Xunit;
using NSubstitute;
using SolarAnnounce.Models;
using SolarAnnounce.Services;

namespace SolarAnnounce.Tests.Services;

public class HomeAssistantClientTests
{
    private const string BaseUrl = "http://ha.local:8123/api";
    private const string ApiKey = "test-api-key";
    private static readonly string[] Entities = ["media_player.living_room", "media_player.bedroom"];

    [Fact]
    public async Task AnnounceSolarProduction_WithProduction_SendsCorrectMessage()
    {
        var handler = new FakeHttpMessageHandler(HttpStatusCode.OK);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri(BaseUrl) };
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("HomeAssistant").Returns(httpClient);

        var client = new HomeAssistantClient(factory, BaseUrl, ApiKey, Entities);
        var report = new SolarReport("12.5kWh", new DateTime(2026, 2, 17), new byte[] { 1 });

        await client.AnnounceSolarProductionAsync(report);

        Assert.Equal(Entities.Length, handler.Requests.Count);
        var body = handler.RequestBodies[0];
        Assert.Contains("12.5kWh", body);
        Assert.Contains("media_player.living_room", body);
    }

    [Fact]
    public async Task AnnounceSolarProduction_ZeroProduction_SendsDisappointedMessage()
    {
        var handler = new FakeHttpMessageHandler(HttpStatusCode.OK);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri(BaseUrl) };
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("HomeAssistant").Returns(httpClient);

        var client = new HomeAssistantClient(factory, BaseUrl, ApiKey, Entities);
        var report = new SolarReport("0kWh", new DateTime(2026, 2, 17), null);

        await client.AnnounceSolarProductionAsync(report);

        var body = handler.RequestBodies[0];
        Assert.Contains("zero", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AnnounceSolarProduction_SetsAuthorizationHeader()
    {
        var handler = new FakeHttpMessageHandler(HttpStatusCode.OK);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri(BaseUrl) };
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("HomeAssistant").Returns(httpClient);

        var client = new HomeAssistantClient(factory, BaseUrl, ApiKey, Entities);
        var report = new SolarReport("5kWh", new DateTime(2026, 2, 17), new byte[] { 1 });

        await client.AnnounceSolarProductionAsync(report);

        var authHeader = handler.Requests[0].Headers.Authorization;
        Assert.NotNull(authHeader);
        Assert.Equal("Bearer", authHeader!.Scheme);
        Assert.Equal(ApiKey, authHeader.Parameter);
    }
}

/// <summary>
/// Test double that captures HTTP requests for assertion.
/// </summary>
public class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly HttpStatusCode _statusCode;
    public List<HttpRequestMessage> Requests { get; } = [];
    public List<string> RequestBodies { get; } = [];

    public FakeHttpMessageHandler(HttpStatusCode statusCode)
    {
        _statusCode = statusCode;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        if (request.Content != null)
            RequestBodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
        return new HttpResponseMessage(_statusCode);
    }
}
