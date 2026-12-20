using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AccessAudit.AuditAndCompliance.IntegrationTests;

[Collection(ComplianceApiCollection.Name)]
public class ComplianceApiTests(ComplianceApiFactory api)
{
    private const string Evaluations = "/api/v1/compliance-evaluations";
    private const string Dom = """<html lang="en"><title>T</title><img src="a.png"><label>E <input type="email"></label></html>""";
    private readonly HttpClient _client = api.CreateClient();

    [Fact]
    public async Task Evaluate_WhenValid_ReturnsContractJsonAndPersistsInSqlServer()
    {
        var body = ValidRequest();

        var response = await PostAsync(Evaluations, body, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"Completed\"", raw); // Enum as a string, checked on the raw wire format.
        var json = JsonNode.Parse(raw)!.AsObject();
        Assert.Equal(["complianceReportId", "projectId", "auditScopeId", "wcagVersion", "status", "auditScore",
            "aiRemediationSummary", "failureReason", "evaluatedAtUtc"], json.Select(p => p.Key));
        var id = json["complianceReportId"]!.GetValue<Guid>();
        Assert.Equal($"/api/v1/compliance-reports/{id}", response.Headers.Location!.ToString());

        var stored = await api.SqlAsync("""
            SELECT CONCAT(ProjectId, '|', Status, '|', AuditScore, '|', WcagVersion, '|', ScreenshotReferences)
            FROM auditandcompliance.ComplianceReports WHERE Id = @id
            """, ("@id", id));
        Assert.Equal($"{body["projectId"]!.ToString().ToUpperInvariant()}|Completed|96|2.0|[\"shots/home.png\"]", stored);
    }

    [Fact]
    public async Task Evaluate_WhenRetriedWithSameKey_ReplaysResponseWithoutSecondReport()
    {
        var (body, key) = (ValidRequest(), Guid.NewGuid());
        var first = await PostAsync(Evaluations, body, key);

        var replay = await PostAsync(Evaluations, body, key);

        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replayed")));
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(first.Headers.Location, replay.Headers.Location);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal(1, await CountReportsAsync(body));
        Assert.Equal("Completed|64", await api.SqlAsync("""
            SELECT CONCAT(Status, '|', LEN(RequestPayloadHash)) FROM auditandcompliance.IdempotentRequests
            WHERE IdempotencyKey = @key
            """, ("@key", key)));
    }

    [Fact]
    public async Task Evaluate_WhenKeyIsReusedWithTamperedBody_Returns422Problem()
    {
        var (body, key) = (ValidRequest(), Guid.NewGuid());
        (await PostAsync(Evaluations, body, key)).EnsureSuccessStatusCode();
        body["websiteUrl"] = "https://tampered.example.com/";

        var response = await PostAsync(Evaluations, body, key);

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "idempotency.payload_mismatch");
        Assert.Equal(1, await CountReportsAsync(body));
    }

    [Fact]
    public async Task Evaluate_WhenSentInParallelWithSameKey_CreatesExactlyOneReport()
    {
        var (body, key) = (ValidRequest(), Guid.NewGuid());

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PostAsync(Evaluations, body, key)));

        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }));
        Assert.All(responses.Where(r => r.StatusCode == HttpStatusCode.Conflict), r => Assert.NotNull(r.Headers.RetryAfter));
        Assert.Equal(1, await CountReportsAsync(body));
    }

    [Fact]
    public async Task Evaluate_WhenSameRequestIsInProgress_Returns409WithRetryAfter()
    {
        var (body, key) = (ValidRequest(), Guid.NewGuid());
        (await PostAsync(Evaluations, body, key)).EnsureSuccessStatusCode();
        // Puts the record back into the state it has while the first worker is still running.
        await api.SqlAsync("UPDATE auditandcompliance.IdempotentRequests SET Status = 'InProgress' WHERE IdempotencyKey = @key",
            ("@key", key));

        var response = await PostAsync(Evaluations, body, key);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "idempotency.request_in_progress");
        Assert.NotNull(response.Headers.RetryAfter);
    }

    [Fact]
    public async Task Evaluate_WhenDomainRejects_ReleasesKeyForCorrectedRequest()
    {
        var (body, key) = (ValidRequest(), Guid.NewGuid());
        body["wcagVersion"] = "3.0";
        await AssertProblemAsync(await PostAsync(Evaluations, body, key),
            HttpStatusCode.UnprocessableEntity, "audit.unsupported_wcag_version");
        body["wcagVersion"] = "2.2";

        var corrected = await PostAsync(Evaluations, body, key);

        Assert.Equal(HttpStatusCode.Created, corrected.StatusCode);
    }

    [Theory]
    [InlineData("websiteUrl", "\"ftp://example.com/file\"", "websiteUrl")]
    [InlineData("projectId", "null", "projectId")]
    [InlineData("auditScopeId", "\"not-a-uuid\"", "auditScopeId")]
    [InlineData("screenshotReferences", "[\"\"]", "screenshotReferences")]
    [InlineData("unknownField", "1", "unknownField")]
    public async Task Evaluate_WhenContractIsViolated_Returns400WithFieldErrors(string field, string json, string errorKey)
    {
        var body = ValidRequest();
        body[field] = JsonNode.Parse(json);

        var problem = await AssertProblemAsync(await PostAsync(Evaluations, body, Guid.NewGuid()),
            HttpStatusCode.BadRequest, "validation.contract_violation");

        Assert.Equal([errorKey], problem["errors"]!.AsObject().Select(p => p.Key));
        Assert.NotNull(problem["traceId"]);
    }

    [Fact]
    public async Task Evaluate_WhenIdempotencyKeyIsMissing_Returns400()
    {
        var problem = await AssertProblemAsync(await PostAsync(Evaluations, ValidRequest(), key: null),
            HttpStatusCode.BadRequest, "validation.contract_violation");
        Assert.Equal(["Idempotency-Key"], problem["errors"]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public async Task GetReport_WhenMissingOrMalformed_Returns404Or400()
    {
        await AssertProblemAsync(await _client.GetAsync($"/api/v1/compliance-reports/{Guid.NewGuid()}"),
            HttpStatusCode.NotFound, "compliance.report_not_found");
        await AssertProblemAsync(await _client.GetAsync("/api/v1/compliance-reports/abc"),
            HttpStatusCode.BadRequest, "compliance.invalid_report_id");
    }

    [Fact]
    public async Task GetReport_IsServedFromRedisUntilReevaluationInvalidatesIt()
    {
        var created = await PostAsync(Evaluations, ValidRequest(), Guid.NewGuid());
        var url = created.Headers.Location!.ToString();
        var redisKey = "accessaudit:compliance:report:" + url.Split('/').Last();
        var id = Guid.Parse(url.Split('/').Last());
        Assert.False(await api.Redis.KeyExistsAsync(redisKey));

        var first = await _client.GetStringAsync(url);
        Assert.True(await api.Redis.KeyExistsAsync(redisKey));
        Assert.InRange((await api.Redis.KeyTimeToLiveAsync(redisKey))!.Value, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(5));

        // Changing SQL behind the API's back proves that the second read really comes from Redis.
        await api.SqlAsync("UPDATE auditandcompliance.ComplianceReports SET AuditScore = 1 WHERE Id = @id", ("@id", id));
        Assert.Equal(first, await _client.GetStringAsync(url));

        var reevaluated = await PostAsync(url + "/re-evaluations",
            new JsonObject { ["targetWcagVersion"] = "2.1", ["reason"] = "Stricter policy" }, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, reevaluated.StatusCode);
        Assert.False(await api.Redis.KeyExistsAsync(redisKey));

        var report = (await _client.GetFromJsonAsync<JsonObject>(url))!;
        Assert.Equal("2.1", report["wcagVersion"]!.GetValue<string>());
        Assert.Equal(92, report["auditScore"]!.GetValue<int>());
        Assert.Equal(2, report["violationCount"]!.GetValue<int>());
        Assert.Equal(["complianceReportId", "projectId", "auditScopeId", "websiteUrl", "wcagVersion", "status", "auditScore",
            "violationCount", "aiRemediationSummary", "failureReason", "updatedAtUtc"], report.Select(p => p.Key));
    }

    private static JsonObject ValidRequest() => new()
    {
        ["projectId"] = Guid.NewGuid().ToString(),
        ["auditScopeId"] = Guid.NewGuid().ToString(),
        ["websiteUrl"] = "https://www.example.com/",
        ["wcagVersion"] = "2.0",
        ["domSnapshot"] = Dom,
        ["screenshotReferences"] = new JsonArray("shots/home.png")
    };

    private async Task<HttpResponseMessage> PostAsync(string url, JsonObject body, Guid? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        if (key is not null) request.Headers.Add("Idempotency-Key", key.Value.ToString());
        return await _client.SendAsync(request);
    }

    private async Task<int> CountReportsAsync(JsonObject body)
        => (int)(await api.SqlAsync("SELECT COUNT(*) FROM auditandcompliance.ComplianceReports WHERE ProjectId = @id",
            ("@id", Guid.Parse(body["projectId"]!.GetValue<string>()))))!;

    private static async Task<JsonObject> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(status == response.StatusCode, $"Expected {status}, got {response.StatusCode}: {raw}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonSerializer.Deserialize<JsonObject>(raw)!;
        Assert.Equal(errorCode, problem["errorCode"]!.GetValue<string>());
        Assert.Equal($"https://accessaudit.local/errors/{errorCode}", problem["type"]!.GetValue<string>());
        return problem;
    }
}
