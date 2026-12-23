using System.Text.Json;
using HCM.Application.Common.Models;
using Xunit;

namespace HCM.Application.Tests;

public class UtcDateTimeConverterTests
{
    private static readonly JsonSerializerOptions Options = new() { Converters = { new UtcDateTimeConverter() } };

    [Theory]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Utc)]
    public void Stored_times_are_written_as_utc(DateTimeKind kind) =>
        Assert.Equal("[\"2026-12-23T02:30:42Z\",null]", JsonSerializer.Serialize(new DateTime?[] { new(2026, 12, 23, 2, 30, 42, kind), null }, Options));
}
