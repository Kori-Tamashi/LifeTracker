using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LifeTracker.Journal.Application;

namespace LifeTracker.Journal.Infrastructure;

public sealed class LocalJournalMemoryEncoder : IJournalMemoryEncoder, IDisposable
{
    private readonly HttpClient client;

    public LocalJournalMemoryEncoder(int port, string token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, ushort.MaxValue);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var credential = new AuthenticationHeaderValue("Bearer", token);
        client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
        })
        {
            BaseAddress = new UriBuilder(Uri.UriSchemeHttp, IPAddress.Loopback.ToString(), port).Uri,
            Timeout = TimeSpan.FromSeconds(5),
            MaxResponseContentBufferSize = 1024 * 1024,
        };
        client.DefaultRequestHeaders.Authorization = credential;
    }

    public async Task<IReadOnlyList<float[]>> EncodeAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        using var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(new { texts }));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await client.PostAsync("embeddings", content, ct);
        response.EnsureSuccessStatusCode();
        var vectors = await response.Content.ReadFromJsonAsync<float[][]>(ct);
        if (vectors is null || vectors.Length != texts.Count || vectors.Any(vector => vector is not { Length: 1024 }))
        {
            throw new InvalidDataException("Unexpected response from the local journal encoder.");
        }
        return vectors;
    }

    public void Dispose() => client.Dispose();
}
