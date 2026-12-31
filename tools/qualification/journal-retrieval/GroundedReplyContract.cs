using System.Text.Json;

static class GroundedReplyContract
{
    public static object Validate(string response, IReadOnlyDictionary<string, string> sources)
    {
        using var document = JsonDocument.Parse(response);
        var root = document.RootElement;
        RequireProperties(root, "claims", "clarification");
        var claims = root.GetProperty("claims");
        if (claims.ValueKind != JsonValueKind.Array || claims.GetArrayLength() > 8)
        {
            throw new InvalidDataException("Expected at most eight claims.");
        }
        var checkedClaims = new List<object>();
        foreach (var claim in claims.EnumerateArray())
        {
            RequireProperties(claim, "text", "citations");
            var text = claim.GetProperty("text").GetString();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 2000)
            {
                throw new InvalidDataException("Invalid claim text.");
            }
            var citations = claim.GetProperty("citations");
            if (citations.ValueKind != JsonValueKind.Array || citations.GetArrayLength() is < 1 or > 8)
            {
                throw new InvalidDataException("Every claim requires citations.");
            }
            var seen = new HashSet<(string, string)>();
            var checkedCitations = new List<object>();
            foreach (var citation in citations.EnumerateArray())
            {
                RequireProperties(citation, "source_id", "quote");
                var id = citation.GetProperty("source_id").GetString();
                var quote = citation.GetProperty("quote").GetString();
                if (id is null || !sources.TryGetValue(id, out var source) || string.IsNullOrWhiteSpace(quote)
                    || source is null || !source.Contains(quote, StringComparison.Ordinal) || !seen.Add((id, quote)))
                {
                    throw new InvalidDataException("Unknown source, altered quote, or duplicate citation.");
                }
                checkedCitations.Add(new { source_id = id, quote });
            }
            checkedClaims.Add(new { text, citations = checkedCitations });
        }
        var clarification = root.GetProperty("clarification").GetString();
        if (clarification is { Length: > 2000 } || (checkedClaims.Count == 0 && string.IsNullOrWhiteSpace(clarification)))
        {
            throw new InvalidDataException("An empty answer must request clarification.");
        }
        return new { claims = checkedClaims, clarification, citations_verified = true, semantic_verified = false };
    }
    private static void RequireProperties(JsonElement element, params string[] expected)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Expected an object.");
        }
        var names = element.EnumerateObject().Select(property => property.Name).ToArray();
        if (names.Length != expected.Length || !names.ToHashSet(StringComparer.Ordinal).SetEquals(expected))
        {
            throw new InvalidDataException("Missing, duplicate, or unknown fields.");
        }
    }

}
