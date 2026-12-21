using System;
using System.Text.Json;
using System.Text.Json.Serialization;

// IPC and saved book metadata can contain nested arrays and unknown fields.
// Materialize them as primitive values and collections, preserving numeric IDs.
sealed class JsonCodec : JsonConverter<object>
{
    public static readonly JsonCodec Instance = new();
    static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        MaxDepth = 64,
        Converters = { Instance }
    };
    public T Deserialize<T>(string data)
    {
        if (data.Length > 24000000) throw new JsonException();
        return JsonSerializer.Deserialize<T>(data, Options);
    }
    public string Serialize(object data) => JsonSerializer.Serialize(data, Options);
    public override object Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.True => true,
            JsonTokenType.False => false,
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number when reader.TryGetInt64(out var v) => v,
            JsonTokenType.Number => JsonElement.ParseValue(ref reader),
            JsonTokenType.StartArray => JsonSerializer.Deserialize<object[]>(ref reader, options),
            JsonTokenType.StartObject => JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, object>>(ref reader, options),
            _ => throw new JsonException()
        };
    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, value.GetType(), options);
}
