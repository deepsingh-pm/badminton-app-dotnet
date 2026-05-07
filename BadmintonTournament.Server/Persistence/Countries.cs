using System.Text.Json;
using System.Text.Json.Serialization;

namespace BadmintonTournament.Server.Persistence;

public static class Countries
{
    // Mirror of COUNTRY_NAMES in server.js — kept verbatim. The C# UI will
    // import from the same canonical list once it lands.
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["IN"] = "India", ["CN"] = "China", ["MY"] = "Malaysia", ["ID"] = "Indonesia", ["JP"] = "Japan",
        ["KR"] = "South Korea", ["TH"] = "Thailand", ["TW"] = "Chinese Taipei", ["HK"] = "Hong Kong",
        ["SG"] = "Singapore", ["VN"] = "Vietnam", ["PH"] = "Philippines", ["PK"] = "Pakistan",
        ["BD"] = "Bangladesh", ["LK"] = "Sri Lanka", ["NP"] = "Nepal", ["AE"] = "United Arab Emirates",
        ["SA"] = "Saudi Arabia", ["IL"] = "Israel", ["IR"] = "Iran", ["TR"] = "Türkiye", ["EG"] = "Egypt",
        ["NG"] = "Nigeria", ["ZA"] = "South Africa", ["DK"] = "Denmark", ["GB"] = "United Kingdom",
        ["FR"] = "France", ["DE"] = "Germany", ["ES"] = "Spain", ["NL"] = "Netherlands", ["IT"] = "Italy",
        ["SE"] = "Sweden", ["NO"] = "Norway", ["FI"] = "Finland", ["PL"] = "Poland", ["RU"] = "Russia",
        ["US"] = "United States", ["CA"] = "Canada", ["MX"] = "Mexico", ["BR"] = "Brazil",
        ["AR"] = "Argentina", ["AU"] = "Australia", ["NZ"] = "New Zealand",
    };

    public static string LookupName(string? code)
    {
        if (string.IsNullOrEmpty(code)) return "";
        return Names.TryGetValue(code, out var name) ? name : code;
    }

    public static Country? ExpandFromString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var code = raw.Trim().ToUpperInvariant();
        if (code.Length == 0) return null;
        return new Country(code, LookupName(code));
    }

    public static Country? ExpandFromObject(string? code, string? name)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var c = code.Trim().ToUpperInvariant();
        return new Country(c, string.IsNullOrEmpty(name) ? LookupName(c) : name);
    }
}

// Accepts either a bare string code (legacy v1/v2 + a few un-renormalized v3
// match snapshots) or the canonical { code, name } object form. Always
// emits the object form on write — round-tripping a state through this
// converter normalizes any stray bare strings.
public sealed class CountryJsonConverter : JsonConverter<Country>
{
    public override bool HandleNull => true;

    public override Country? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.String:
                return Countries.ExpandFromString(reader.GetString());
            case JsonTokenType.StartObject:
            {
                string? code = null;
                string? name = null;
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndObject) break;
                    if (reader.TokenType != JsonTokenType.PropertyName) throw new JsonException("Expected property name");
                    var prop = reader.GetString();
                    reader.Read();
                    if (string.Equals(prop, "code", StringComparison.OrdinalIgnoreCase))
                        code = reader.TokenType == JsonTokenType.Null ? null : reader.GetString();
                    else if (string.Equals(prop, "name", StringComparison.OrdinalIgnoreCase))
                        name = reader.TokenType == JsonTokenType.Null ? null : reader.GetString();
                    else
                        reader.Skip();
                }
                return Countries.ExpandFromObject(code, name);
            }
            default:
                throw new JsonException($"Unexpected token {reader.TokenType} for Country");
        }
    }

    public override void Write(Utf8JsonWriter writer, Country value, JsonSerializerOptions options)
    {
        if (value is null) { writer.WriteNullValue(); return; }
        writer.WriteStartObject();
        writer.WriteString("code", value.Code);
        writer.WriteString("name", value.Name);
        writer.WriteEndObject();
    }
}
