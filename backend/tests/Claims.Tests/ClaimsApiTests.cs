using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Claims.Api.Contracts;
using Claims.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Claims.Tests;

/// <summary>Starts the real API in-process with its own throw-away database and the in-memory bus.</summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"claims-test-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Claims", $"Data Source={_db}");
        builder.UseSetting("Messaging:Transport", "InMemory");
    }
}

/// <summary>End-to-end through HTTP: auth, role rules, concurrency, idempotency, outbox -> consumer -> notifications.</summary>
public class ClaimsApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    // ---------- helpers

    private async Task<HttpClient> LoginAs(string email)
    {
        var client = factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Passw0rd!" });
        res.EnsureSuccessStatusCode();
        var login = (await res.Content.ReadFromJsonAsync<LoginResponse>(Json))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        return client;
    }

    private static async Task<ClaimDetailDto> Ok(HttpResponseMessage res)
    {
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());   // show the server's error if not
        return (await res.Content.ReadFromJsonAsync<ClaimDetailDto>(Json))!;
    }

    private async Task<ClaimDetailDto> SubmitMotorClaim(HttpClient aisyah, string? idempotencyKey = null)
    {
        var policies = await aisyah.GetFromJsonAsync<List<PolicyDto>>("/api/policies/mine", Json);
        var motor = policies!.First(p => p.ProductType == ClaimType.Motor);
        var msg = new HttpRequestMessage(HttpMethod.Post, "/api/claims")
        {
            Content = JsonContent.Create(new SubmitClaimRequest(motor.Id, ClaimType.Motor, DateTime.UtcNow.AddDays(-1),
                "Klang", "Scraped by motorcycle", 2_500), options: Json),
        };
        if (idempotencyKey is not null) msg.Headers.Add("Idempotency-Key", idempotencyKey);
        return await Ok(await aisyah.SendAsync(msg));
    }

    // ---------- tests

    [Fact]
    public async Task Full_lifecycle_and_claimant_gets_notified()
    {
        var aisyah = await LoginAs("aisyah@demo.com");
        var raj = await LoginAs("raj@demo.com");

        var claim = await SubmitMotorClaim(aisyah);
        Assert.Equal(ClaimStatus.Submitted, claim.Status);
        Assert.Null(claim.Reserve);                                   // claimant never sees reserve

        claim = await Ok(await raj.PostAsJsonAsync($"/api/claims/{claim.Id}/assign", new { }));
        Assert.Contains("approve", claim.AllowedActions);

        claim = await Ok(await raj.PostAsJsonAsync($"/api/claims/{claim.Id}/information-requests", new { question = "Photos?" }));
        var reqId = claim.InformationRequests.Single().Id;
        claim = await Ok(await aisyah.PostAsJsonAsync($"/api/claims/{claim.Id}/information-requests/{reqId}/response", new { response = "Sent" }));
        Assert.Equal(ClaimStatus.InReview, claim.Status);

        var overLimit = await raj.PostAsJsonAsync($"/api/claims/{claim.Id}/approve", new { amount = 50_000 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overLimit.StatusCode);   // 422 authority limit

        await Ok(await raj.PostAsJsonAsync($"/api/claims/{claim.Id}/approve", new { amount = 2_000 }));
        claim = await Ok(await raj.PostAsJsonAsync($"/api/claims/{claim.Id}/settle", new { paymentReference = "PAY-T1" }));
        Assert.Equal(ClaimStatus.Settled, claim.Status);

        // Async path: outbox -> bus -> consumer. Poll until the notification lands (max ~5s).
        List<NotificationDto>? notes = null;
        for (var i = 0; i < 50; i++)
        {
            notes = await aisyah.GetFromJsonAsync<List<NotificationDto>>("/api/notifications", Json);
            if (notes!.Any(n => n.ClaimId == claim.Id && n.Message.Contains("Payment"))) break;
            await Task.Delay(100);
        }
        Assert.Contains(notes!, n => n.ClaimId == claim.Id && n.Message.Contains("Payment"));
    }

    [Fact]
    public async Task Idempotency_key_prevents_duplicate_submission()
    {
        var aisyah = await LoginAs("aisyah@demo.com");
        var first = await SubmitMotorClaim(aisyah, "retry-key-1");
        var second = await SubmitMotorClaim(aisyah, "retry-key-1");   // simulated retry
        Assert.Equal(first.Id, second.Id);
    }

    [Fact]
    public async Task Two_handlers_racing_to_pick_up_only_one_wins()
    {
        var aisyah = await LoginAs("aisyah@demo.com");
        var claim = await SubmitMotorClaim(aisyah);
        var raj = await LoginAs("raj@demo.com");
        var mei = await LoginAs("meiling@demo.com");

        // Fire both at the same moment
        var results = await Task.WhenAll(
            raj.PostAsJsonAsync($"/api/claims/{claim.Id}/assign", new { }),
            mei.PostAsJsonAsync($"/api/claims/{claim.Id}/assign", new { }));

        Assert.Single(results, r => r.IsSuccessStatusCode);
        // The loser gets 409 (concurrency token) or 422 (domain: already assigned), depending on timing
        Assert.Single(results, r => r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Claimants_cannot_see_each_others_claims_or_staff_endpoints()
    {
        var aisyah = await LoginAs("aisyah@demo.com");
        var weiming = await LoginAs("weiming@demo.com");
        var claim = await SubmitMotorClaim(aisyah);

        Assert.Equal(HttpStatusCode.NotFound, (await weiming.GetAsync($"/api/claims/{claim.Id}")).StatusCode);  // 404 not 403
        Assert.Equal(HttpStatusCode.Forbidden, (await aisyah.GetAsync("/api/dashboard/exposure")).StatusCode);
    }

    [Fact]
    public async Task Handler_only_sees_own_market_and_exposure_is_per_currency()
    {
        var jason = await LoginAs("jason@demo.com");   // SG handler
        var list = await jason.GetFromJsonAsync<PagedResult<ClaimSummaryDto>>("/api/claims", Json);
        Assert.All(list!.Items, c => Assert.Equal("SG", c.Market));

        var manager = await LoginAs("manager@demo.com");
        var exposure = await manager.GetFromJsonAsync<ExposureDto>("/api/dashboard/exposure", Json);
        Assert.Equal(exposure!.TotalByCurrency.Select(x => x.Currency).Distinct().Count(), exposure.TotalByCurrency.Count);
        Assert.Contains(exposure.TotalByCurrency, x => x.Currency == "MYR");
    }

    [Fact]
    public async Task No_token_means_401()
    {
        var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/claims")).StatusCode);
    }
}