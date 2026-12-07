namespace HCM.Application.Common.Models;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(Total / (double)PageSize);
}

/// <summary>Cursor pagination for mobile infinite scroll. Cursor is opaque (base64 of last sort key + id).</summary>
public sealed record CursorPage<T>(IReadOnlyList<T> Items, string? NextCursor, bool HasMore);

public record PageRequest(int Page = 1, int PageSize = 25, string? Search = null, string? Sort = null)
{
    public int SafePage => Math.Max(1, Page);
    public int SafePageSize => Math.Clamp(PageSize, 1, 200);
    public int Skip => (SafePage - 1) * SafePageSize;
}

public sealed record LookupItem(Guid Id, string Code, string Name);
public sealed record IdResponse(Guid Id);

/// <summary>Binary file produced by a query (exports, PDFs).</summary>
public sealed record FileDto(byte[] Content, string ContentType, string FileName);
