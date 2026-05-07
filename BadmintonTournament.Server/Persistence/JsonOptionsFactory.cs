using System.Text.Encodings.Web;
using System.Text.Json;

namespace BadmintonTournament.Server.Persistence;

public static class JsonOptionsFactory
{
    // The single canonical options instance used for both reading and writing
    // master state. camelCase property names + null-tolerant Country converter
    // means a v3 file written by Node deserializes losslessly, and a state
    // serialized by us is byte-stable across round-trips (apart from country
    // normalization of legacy bare strings, which is intentional).
    public static JsonSerializerOptions Create(bool prettyPrint)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = null,
            WriteIndented = prettyPrint,
            // Force LF unconditionally. The default is Environment.NewLine, which
            // emits CRLF on Windows — Node's JSON.stringify always writes LF, so
            // CRLF would break byte-equality with Node-produced files on every
            // line. Harmless when prettyPrint=false (compact mode emits no
            // newlines at all).
            NewLine = "\n",
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
            // Match Node JSON.stringify — it does not escape non-ASCII; using
            // UnsafeRelaxedJsonEscaping keeps characters like ü in "Türkiye"
            // unescaped in the on-disk file.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        options.Converters.Add(new CountryJsonConverter());
        return options;
    }

    // HTTP responses are always compact for parity with Express's res.json,
    // independent of the on-disk PrettyPrint setting. Same converter set so
    // Country still serializes as the canonical { code, name } object.
    public static JsonSerializerOptions CreateForHttp() => Create(prettyPrint: false);
}
