using HCM.Domain.Common;

namespace HCM.Domain.Files;

public sealed class StoredFile : TenantEntity, IAggregateRoot
{
    private StoredFile() { }
    public string FileName { get; private set; } = default!;
    public string ContentType { get; private set; } = default!;
    public long SizeBytes { get; private set; }
    public string StorageKey { get; private set; } = default!;
    public string Sha256 { get; private set; } = default!;
    public string? Category { get; private set; }
    public string? OwnerEntityType { get; private set; }
    public Guid? OwnerEntityId { get; private set; }
    public Guid? UploadedByUserId { get; private set; }
    public bool IsPublic { get; private set; }

    public static StoredFile Create(Guid tenantId, string fileName, string contentType, long size, string storageKey, string sha256, string? category,
        string? ownerType, Guid? ownerId, Guid? userId, bool isPublic = false)
    {
        Rule.Ensure(size > 0, "empty_file", "File is empty.");
        var safeName = Path.GetFileName(fileName);
        return new StoredFile
        {
            TenantId = tenantId, FileName = Guard.NotEmpty(safeName, nameof(fileName), 255), ContentType = contentType, SizeBytes = size, StorageKey = storageKey,
            Sha256 = sha256, Category = category, OwnerEntityType = ownerType, OwnerEntityId = ownerId, UploadedByUserId = userId, IsPublic = isPublic
        };
    }

    public void LinkTo(string ownerType, Guid ownerId) { OwnerEntityType = ownerType; OwnerEntityId = ownerId; }
}
