using System.Text.Json;
using System.Text.Json.Serialization;
using HCM.Domain.Common;
using HCM.Domain.Organization;
using HCM.Domain.Tenancy;
using HCM.Domain.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HCM.Infrastructure.Persistence;

/// <summary>Model-wide storage conventions: enums as strings, money precision and JSON columns for value objects and lists.</summary>
internal static class ValueConventions
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static void Apply(ModelConfigurationBuilder b)
    {
        b.Properties<Enum>().HaveConversion<string>().HaveMaxLength(50);
        b.Properties<decimal>().HavePrecision(18, 4);
        b.Properties<decimal?>().HavePrecision(18, 4);
        AsJson<LocalizedText>(b);
        AsJson<Address>(b);
        AsJson<Branding>(b);
        AsJson<Geofence>(b);
        AsJson<List<string>>(b);
        AsJson<List<Guid>>(b);
        AsJson<List<DayOfWeek>>(b);
        AsJson<List<ResolvedStep>>(b);
        AsJson<List<CustomFieldOption>>(b);
        AsJson<Dictionary<int, decimal>>(b);
    }

    private static void AsJson<T>(ModelConfigurationBuilder b) where T : class =>
        b.Properties<T>().HaveConversion<JsonValueConverter<T>, JsonValueComparer<T>>().HaveColumnType("nvarchar(max)");
}

internal sealed class JsonValueConverter<T>() : ValueConverter<T, string>(
    v => JsonSerializer.Serialize(v, ValueConventions.Json),
    s => JsonSerializer.Deserialize<T>(s, ValueConventions.Json)!) where T : class;

/// <summary>Compares by serialized form so in-place mutation of lists/dictionaries is detected as a change.</summary>
internal sealed class JsonValueComparer<T>() : ValueComparer<T>(
    (a, c) => JsonSerializer.Serialize(a, ValueConventions.Json) == JsonSerializer.Serialize(c, ValueConventions.Json),
    v => v == null ? 0 : JsonSerializer.Serialize(v, ValueConventions.Json).GetHashCode(),
    v => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(v, ValueConventions.Json), ValueConventions.Json)!) where T : class;
