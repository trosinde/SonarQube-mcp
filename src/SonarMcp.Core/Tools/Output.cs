using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SonarMcp.Core.Infrastructure;

namespace SonarMcp.Core.Tools;

/// <summary>
/// Tool answers: one summary line, then compact JSON without null, empty strings, empty lists
/// or empty objects.
/// </summary>
public static class Output
{
    public static string Format(string summary, JsonNode body)
    {
        var cleaned = Clean(body.DeepClone()) ?? new JsonObject();
        return summary + "\n" + cleaned.ToJsonString(Json.Compact);
    }

    internal static JsonNode? Clean(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject o:
                foreach (var key in o.Select(kv => kv.Key).ToList())
                {
                    var cleaned = Clean(o[key]);
                    if (cleaned is null)
                    {
                        o.Remove(key);
                    }
                    else if (!ReferenceEquals(cleaned, o[key]))
                    {
                        o[key] = cleaned;
                    }
                }

                return o.Count == 0 ? null : o;
            case JsonArray a:
                for (var i = a.Count - 1; i >= 0; i--)
                {
                    var cleaned = Clean(a[i]);
                    if (cleaned is null)
                    {
                        a.RemoveAt(i);
                    }
                    else if (!ReferenceEquals(cleaned, a[i]))
                    {
                        a[i] = cleaned;
                    }
                }

                return a.Count == 0 ? null : a;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String && string.IsNullOrEmpty(v.GetValue<string>()):
                return null;
            default:
                return node;
        }
    }

    public static string? Date(DateTimeOffset? d) => d?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture);

    public static JsonArray Array(IEnumerable<JsonNode?> items) => new(items.ToArray());

    public static JsonArray Strings(IEnumerable<string> items) => new(items.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray());

    public static string Count(long n, string singular, string? plural = null) =>
        n.ToString("#,0", CultureInfo.InvariantCulture) + " " + (n == 1 ? singular : plural ?? singular + "s");
}
