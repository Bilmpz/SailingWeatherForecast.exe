using System.Collections.Concurrent;
using System.Text.Json;

namespace Sejlvejr.Core;

/// <summary>A data source answered with an error, or could not be reached.</summary>
public sealed class SourceException : Exception
{
    public SourceException(string sourceName, string message, int? status = null)
        : base($"{sourceName}: {message}")
    {
        SourceName = sourceName;
        Status = status;
    }

    public string SourceName { get; }
    public int? Status { get; }
}

/// <summary>Fetches a JSON document. <paramref name="ttl"/> says how long an identical request may be answered from memory.</summary>
public delegate Task<JsonElement> JsonFetcher(string url, string sourceName, TimeSpan ttl, CancellationToken cancellationToken);

public sealed class HttpJsonFetcher
{
    private const int MaxCacheEntries = 200;
    private readonly HttpClient http;
    private readonly ConcurrentDictionary<string, (DateTimeOffset Expires, JsonElement Value)> cache = new();

    public HttpJsonFetcher(HttpClient? client = null)
    {
        http = client ?? CreateClient();
    }

    public static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", AppInfo.UserAgent);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/geo+json, application/json");
        return client;
    }

    public async Task<JsonElement> GetAsync(string url, string sourceName, TimeSpan ttl, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(url, out var hit) && hit.Expires > DateTimeOffset.UtcNow) return hit.Value;

        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            throw new SourceException(sourceName, $"kunne ikke nås ({error.Message})");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new SourceException(sourceName, $"svarede HTTP {(int)response.StatusCode}", (int)response.StatusCode);
            }
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            JsonElement value;
            try
            {
                using var document = JsonDocument.Parse(text);
                value = document.RootElement.Clone();
            }
            catch (JsonException)
            {
                throw new SourceException(sourceName, "svarede ikke med gyldig JSON");
            }
            if (cache.Count >= MaxCacheEntries) cache.Clear();
            cache[url] = (DateTimeOffset.UtcNow + ttl, value);
            return value;
        }
    }
}
