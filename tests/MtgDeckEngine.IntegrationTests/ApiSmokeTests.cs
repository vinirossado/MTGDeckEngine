using Xunit;

namespace MtgDeckEngine.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class ApiSmokeTests(ApiFactory api)
{
    [Fact]
    public async Task The_app_starts_and_serves_health()
    {
        var res = await api.CreateClient().GetAsync("/health");
        Assert.True(res.IsSuccessStatusCode, $"/health returned {(int)res.StatusCode}");
    }
}
