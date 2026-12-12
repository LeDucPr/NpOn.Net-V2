using System.Text.Json;
using System.Text.Json.Serialization;

namespace Common.Applications.NpOn.CommonApplication.Extensions;

public sealed class GuidEmptyAsNullConverter : JsonConverter<Guid?>
{
    public override void Write(Utf8JsonWriter writer, Guid? value, JsonSerializerOptions options)
    {
        if (value == null || value == Guid.Empty)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStringValue(value.Value);
    }

    public override Guid? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.GetGuid();
    }
}
