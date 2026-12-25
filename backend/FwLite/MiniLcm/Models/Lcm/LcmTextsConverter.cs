using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiniLcm.Models.Lcm;

/// <summary>
/// Writes XML into JSON with as little escaping as JSON allows. By default each angle bracket, quote and letter outside of
/// ASCII takes six characters, which doubles the size of a project.
/// </summary>
public class LcmTextsConverter : JsonConverter<Dictionary<string, string?>>
{
    public override Dictionary<string, string?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException();
        var texts = new Dictionary<string, string?>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var name = reader.GetString()!;
            reader.Read();
            texts[name] = reader.GetString();
        }
        return texts;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, string?> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (name, text) in value)
        {
            if (text is null) writer.WriteNull(name);
            else writer.WriteString(JsonEncodedText.Encode(name), JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping));
        }
        writer.WriteEndObject();
    }
}

/// <summary>The same for multilingual fields, by field and writing system.</summary>
public class LcmAlternativesConverter : JsonConverter<Dictionary<string, Dictionary<string, string?>>>
{
    private static readonly LcmTextsConverter Texts = new();

    public override Dictionary<string, Dictionary<string, string?>> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException();
        var fields = new Dictionary<string, Dictionary<string, string?>>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var name = reader.GetString()!;
            reader.Read();
            fields[name] = Texts.Read(ref reader, typeof(Dictionary<string, string?>), options);
        }
        return fields;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, Dictionary<string, string?>> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (name, texts) in value)
        {
            writer.WritePropertyName(name);
            Texts.Write(writer, texts, options);
        }
        writer.WriteEndObject();
    }
}
