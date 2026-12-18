using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>
/// Reads a JSON object as a dictionary, and also an empty array as an empty dictionary:
/// Lua has one table type, so an empty name-keyed table can arrive as [] rather than {}.
/// </summary>
public sealed class LenientDictionaryConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType
        && typeToConvert.GetGenericTypeDefinition() is var d
        && (d == typeof(IReadOnlyDictionary<,>) || d == typeof(Dictionary<,>))
        && typeToConvert.GetGenericArguments()[0] == typeof(string);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var valueType = typeToConvert.GetGenericArguments()[1];
        return (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(valueType))!;
    }

    private sealed class Converter<TValue> : JsonConverter<IReadOnlyDictionary<string, TValue>>
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert == typeof(IReadOnlyDictionary<string, TValue>) || typeToConvert == typeof(Dictionary<string, TValue>);

        public override IReadOnlyDictionary<string, TValue>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null) return null;
            var result = new Dictionary<string, TValue>();
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.EndArray) throw new JsonException("Expected an object or an empty array.");
                return result;
            }
            if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Expected an object.");
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                var key = reader.GetString()!;
                reader.Read();
                result[key] = JsonSerializer.Deserialize<TValue>(ref reader, options)!;
            }
            return result;
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<string, TValue> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var (key, item) in value)
            {
                writer.WritePropertyName(key);
                JsonSerializer.Serialize(writer, item, options);
            }
            writer.WriteEndObject();
        }
    }
}
