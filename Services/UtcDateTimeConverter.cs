using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiniNotify.Services;

/// <summary>Cơ sở dữ liệu trả giờ UTC không kèm múi giờ; thêm "Z" để màn hình đổi đúng sang giờ Việt Nam.</summary>
public sealed class UtcDateTimeConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetDateTime();
    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value);
}
