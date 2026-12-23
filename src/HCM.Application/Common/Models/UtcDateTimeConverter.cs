using System.Text.Json;
using System.Text.Json.Serialization;

namespace HCM.Application.Common.Models;

/// <summary>
/// Every stored time is UTC, but the databases return it without a kind. Written as is it has no "Z", and clients then read it as their own local time.
/// </summary>
public sealed class UtcDateTimeConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDateTime();

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value);
}
