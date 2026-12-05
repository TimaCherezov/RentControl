using System.Net;
using RentControl.IntegrationTests.Realtime.Infrastructure;

namespace RentControl.IntegrationTests.Realtime;

[Collection(RealtimeApiCollection.Name)]
public class RealtimeApiSmokeTests(RealtimeApiFixture fixture)
{
    [Fact]
    public async Task BookingHub_ReturnsUnauthorizedWithoutToken()
    {
        var response = await fixture.Client.PostAsync(
            "/hubs/bookings/negotiate",
            content: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Request_PropagatesCorrelationIdHeader()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/hubs/bookings/negotiate");
        request.Headers.Add("X-Correlation-Id", "it-corr-999");

        var response = await fixture.Client.SendAsync(request);

        Assert.True(response.Headers.TryGetValues("X-Correlation-Id", out var values));
        Assert.Equal("it-corr-999", values.Single());
    }
}
