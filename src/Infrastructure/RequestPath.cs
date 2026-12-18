namespace DataForSeo.Console.Infrastructure;

public static class RequestPath
{
    /// <summary>Appends <c>key=value</c> pairs, skipping empty values.</summary>
    public static string WithQuery(string path, IEnumerable<KeyValuePair<string, string?>> query)
    {
        var parts = query
            .Where(kv => !string.IsNullOrEmpty(kv.Value))
            .Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value!)}")
            .ToList();

        if (parts.Count == 0) return path;
        return path + (path.Contains('?') ? "&" : "?") + string.Join("&", parts);
    }

    /// <summary>Parses repeated <c>--query key=value</c> options.</summary>
    public static IEnumerable<KeyValuePair<string, string?>> Pairs(string[]? query)
    {
        foreach (var q in query ?? [])
        {
            var eq = q.IndexOf('=');
            if (eq <= 0) throw DataForSeoException.Invalid($"--query expects key=value, got '{q}'.");
            yield return new(q[..eq].Trim(), q[(eq + 1)..]);
        }
    }

    /// <summary>
    /// Accepts a pasted URL (<c>https://api.dataforseo.com/v3/...</c>), a leading <c>/v3/</c>, or a
    /// bare relative path, and returns the path relative to <c>/v3/</c>.
    /// </summary>
    public static string Normalize(string path)
    {
        var p = path.Trim();
        foreach (var prefix in new[] { "https://api.dataforseo.com", "https://sandbox.dataforseo.com" })
            if (p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) p = p[prefix.Length..];
        p = p.TrimStart('/');
        if (p.StartsWith("v3/", StringComparison.OrdinalIgnoreCase)) p = p[3..];
        return p;
    }
}
