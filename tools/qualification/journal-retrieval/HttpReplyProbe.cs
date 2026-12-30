using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LifeTracker.Application.Abstractions;
using LifeTracker.Host;

static class HttpReplyProbe
{
    public static async Task<HttpReplyMeasurement> MeasureAsync(string root, int modelPort, int encoderPort, string token,
        string query, string[] expectedQuotes, IUtcClock clock)
    {
        await using var host = await LocalApiHost.CreateAsync(new(root, 0, modelPort,
            ExperimentalJournalEncoderPort: encoderPort, ExperimentalJournalEncoderToken: token), clock);
        await host.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(host.Address, "/api/v1/"),
            Timeout = TimeSpan.FromSeconds(60),
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            await File.ReadAllTextAsync(Path.Combine(root, "owner.credential")));
        var rows = new List<object>();
        var failures = 0;
        for (var index = 0; index < 2; index++)
        {
            var timer = Stopwatch.StartNew();
            try
            {
            using var create = new HttpRequestMessage(HttpMethod.Post, "messages")
            {
                Content = JsonContent.Create(new { text = query }),
            };
            create.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
            using var created = await client.SendAsync(create);
            created.EnsureSuccessStatusCode();
            var receipt = await created.Content.ReadFromJsonAsync<JsonElement>();
            var id = receipt.GetProperty("resource_id").GetGuid();
            using var request = new HttpRequestMessage(HttpMethod.Post, $"messages/{id:D}/reply")
            {
                Content = JsonContent.Create(new { expected_revision = 1 }),
            };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            timer.Stop();
            rows.Add(new { index, phase = index == 0 ? "first_host_reply" : "warm_host_reply",
                elapsed_ms = timer.Elapsed.TotalMilliseconds, status = (int)response.StatusCode, response = body });
            if (!response.IsSuccessStatusCode) { failures++; }
            }
            catch (Exception error)
            {
                failures++;
                rows.Add(new { index, phase = index == 0 ? "first_host_reply" : "warm_host_reply",
                    elapsed_ms = timer.Elapsed.TotalMilliseconds, error = error.GetType().Name });
            }
        }
        return new HttpReplyMeasurement(query, expectedQuotes, rows, failures == 0);
    }
}

sealed record HttpReplyMeasurement(string Query, string[] ExpectedQuotes, List<object> Results, bool TransportSucceeded)
{
    public string Scope => "Two new messages and HTTP replies; model processes running; no voice or GUI; quality review pending";
    public bool QualityVerified => false;
}
