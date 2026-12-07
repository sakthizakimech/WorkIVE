using HCM.Domain.Common;
using HCM.Domain.Workflow;

namespace HCM.Domain.Assets;

public enum AssetStatus { Available = 0, Assigned = 1, InMaintenance = 2, Disposed = 3, Lost = 4, Reserved = 5 }
public enum AssetCondition { New = 0, Good = 1, Fair = 2, Poor = 3, Damaged = 4 }
public enum DepreciationMethod { None = 0, StraightLine = 1, DecliningBalance = 2 }
public enum DisposalMethod { Sold = 0, Scrapped = 1, Donated = 2, WrittenOff = 3 }

public sealed class AssetCategory : TenantEntity, IAggregateRoot
{
    private AssetCategory() { }
    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public string Icon { get; private set; } = "pi pi-box";
    public DepreciationMethod DepreciationMethod { get; private set; }
    public int UsefulLifeMonths { get; private set; }
    public decimal SalvagePercent { get; private set; }
    public bool RequiresHandoverSignature { get; private set; } = true;
    public bool BlocksFinalSettlement { get; private set; } = true;
    /// <summary>Custom attribute definitions for assets in this category (JSON array of {key,label,type,required}).</summary>
    public string AttributeSchemaJson { get; private set; } = "[]";
    public bool IsActive { get; private set; } = true;

    public static AssetCategory Create(Guid tenantId, string code, LocalizedText name, DepreciationMethod method, int usefulLifeMonths, decimal salvagePercent = 0, string icon = "pi pi-box") =>
        new() { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant(), Name = name, DepreciationMethod = method, UsefulLifeMonths = usefulLifeMonths, SalvagePercent = salvagePercent, Icon = icon };

    public void Update(LocalizedText name, string icon, DepreciationMethod method, int usefulLifeMonths, decimal salvagePercent, bool requiresSignature,
        bool blocksSettlement, string attributeSchemaJson, bool isActive)
    {
        Rule.Ensure(salvagePercent is >= 0 and <= 100, "invalid_salvage", "Salvage percent must be between 0 and 100.");
        Name = name;
        Icon = icon;
        DepreciationMethod = method;
        UsefulLifeMonths = usefulLifeMonths;
        SalvagePercent = salvagePercent;
        RequiresHandoverSignature = requiresSignature;
        BlocksFinalSettlement = blocksSettlement;
        AttributeSchemaJson = string.IsNullOrWhiteSpace(attributeSchemaJson) ? "[]" : attributeSchemaJson;
        IsActive = isActive;
    }
}

public sealed class AssetAssignment : TenantEntity
{
    private AssetAssignment() { }
    internal AssetAssignment(Guid tenantId, Guid employeeId, DateOnly assignedOn, DateOnly? expectedReturn, AssetCondition condition, Guid? signatureFileId, string? notes)
    {
        TenantId = tenantId; EmployeeId = employeeId; AssignedOn = assignedOn; ExpectedReturnOn = expectedReturn; ConditionOut = condition; HandoverSignatureFileId = signatureFileId; Notes = notes;
    }
    public Guid AssetId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public DateOnly AssignedOn { get; private set; }
    public DateOnly? ExpectedReturnOn { get; private set; }
    public DateOnly? ReturnedOn { get; private set; }
    public AssetCondition ConditionOut { get; private set; }
    public AssetCondition? ConditionIn { get; private set; }
    public Guid? HandoverSignatureFileId { get; private set; }
    public Guid? ReturnSignatureFileId { get; private set; }
    public string? Notes { get; private set; }
    public bool IsOpen => ReturnedOn is null;

    internal void Close(DateOnly on, AssetCondition condition, Guid? signatureFileId, string? notes)
    {
        ReturnedOn = on; ConditionIn = condition; ReturnSignatureFileId = signatureFileId; Notes = notes ?? Notes;
    }
}

public sealed class MaintenanceRecord : TenantEntity
{
    private MaintenanceRecord() { }
    internal MaintenanceRecord(Guid tenantId, DateOnly start, string description, string? vendor)
    {
        TenantId = tenantId; StartedOn = start; Description = Guard.NotEmpty(description, nameof(description), 1000); Vendor = vendor;
    }
    public Guid AssetId { get; private set; }
    public DateOnly StartedOn { get; private set; }
    public DateOnly? CompletedOn { get; private set; }
    public string Description { get; private set; } = default!;
    public string? Vendor { get; private set; }
    public decimal? Cost { get; private set; }
    public string? Resolution { get; private set; }
    internal void Complete(DateOnly on, decimal? cost, string? resolution) { CompletedOn = on; Cost = cost; Resolution = resolution; }
}

public sealed class Asset : TenantEntity, IAggregateRoot
{
    private readonly List<AssetAssignment> _assignments = [];
    private readonly List<MaintenanceRecord> _maintenance = [];
    private Asset() { }

    public string Tag { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public Guid CategoryId { get; private set; }
    public string? SerialNumber { get; private set; }
    public string? Manufacturer { get; private set; }
    public string? Model { get; private set; }
    public string? Vendor { get; private set; }
    public string? InvoiceNumber { get; private set; }
    public DateOnly? PurchaseDate { get; private set; }
    public decimal? PurchaseCost { get; private set; }
    public string? Currency { get; private set; }
    public DateOnly? WarrantyExpiry { get; private set; }
    public DateOnly? NextMaintenanceDue { get; private set; }
    public AssetStatus Status { get; private set; }
    public AssetCondition Condition { get; private set; }
    public Guid? LegalEntityId { get; private set; }
    public Guid? BranchId { get; private set; }
    public Guid? CurrentEmployeeId { get; private set; }
    public string AttributesJson { get; private set; } = "{}";
    public Guid? PhotoFileId { get; private set; }
    public DateOnly? DisposedOn { get; private set; }
    public DisposalMethod? DisposalMethod { get; private set; }
    public decimal? DisposalValue { get; private set; }
    public IReadOnlyCollection<AssetAssignment> Assignments => _assignments.OrderByDescending(a => a.AssignedOn).ToList().AsReadOnly();
    public IReadOnlyCollection<MaintenanceRecord> Maintenance => _maintenance.OrderByDescending(m => m.StartedOn).ToList().AsReadOnly();

    /// <summary>Payload encoded in the printed QR/barcode label.</summary>
    public string QrPayload => $"HCM-ASSET:{TenantId:N}:{Tag}";

    public static Asset Register(Guid tenantId, string tag, string name, Guid categoryId, string? serial, string? manufacturer, string? model,
        string? vendor, DateOnly? purchaseDate, decimal? cost, string? currency, DateOnly? warrantyExpiry, Guid? legalEntityId, Guid? branchId,
        AssetCondition condition = AssetCondition.New, string? attributesJson = null)
    {
        Rule.Ensure(cost is null || cost >= 0, "invalid_cost", "Purchase cost cannot be negative.");
        Rule.Ensure(warrantyExpiry is null || purchaseDate is null || warrantyExpiry >= purchaseDate, "invalid_warranty", "Warranty expiry must be after purchase date.");
        var asset = new Asset
        {
            TenantId = tenantId, Tag = Guard.NotEmpty(tag, nameof(tag), 50).ToUpperInvariant(), Name = Guard.NotEmpty(name, nameof(name)),
            CategoryId = categoryId, SerialNumber = serial, Manufacturer = manufacturer, Model = model, Vendor = vendor,
            PurchaseDate = purchaseDate, PurchaseCost = cost, Currency = currency?.ToUpperInvariant(), WarrantyExpiry = warrantyExpiry,
            LegalEntityId = legalEntityId, BranchId = branchId, Condition = condition, Status = AssetStatus.Available,
            AttributesJson = string.IsNullOrWhiteSpace(attributesJson) ? "{}" : attributesJson
        };
        asset.Raise(new AssetRegistered(tenantId, asset.Id, asset.Tag));
        return asset;
    }

    public void UpdateDetails(string name, string? serial, string? manufacturer, string? model, string? vendor, string? invoice, DateOnly? warranty,
        DateOnly? nextMaintenance, Guid? branchId, string attributesJson)
    {
        Name = Guard.NotEmpty(name, nameof(name));
        SerialNumber = serial;
        Manufacturer = manufacturer;
        Model = model;
        Vendor = vendor;
        InvoiceNumber = invoice;
        WarrantyExpiry = warranty;
        NextMaintenanceDue = nextMaintenance;
        BranchId = branchId;
        AttributesJson = string.IsNullOrWhiteSpace(attributesJson) ? "{}" : attributesJson;
    }

    public void SetPhoto(Guid? fileId) => PhotoFileId = fileId;

    public AssetAssignment Assign(Guid employeeId, DateOnly on, DateOnly? expectedReturn, Guid? signatureFileId, bool signatureRequired, string? notes)
    {
        Rule.Ensure(Status is AssetStatus.Available or AssetStatus.Reserved, "asset_unavailable", $"Asset {Tag} is {Status} and cannot be assigned.");
        Rule.Ensure(!signatureRequired || signatureFileId is not null, "signature_required", "Employee handover signature is required.");
        var assignment = new AssetAssignment(TenantId, employeeId, on, expectedReturn, Condition, signatureFileId, notes);
        _assignments.Add(assignment);
        Status = AssetStatus.Assigned;
        CurrentEmployeeId = employeeId;
        Raise(new AssetAssigned(TenantId, Id, employeeId, on));
        return assignment;
    }

    public void Return(DateOnly on, AssetCondition condition, Guid? signatureFileId, string? notes)
    {
        Rule.Ensure(Status == AssetStatus.Assigned, "not_assigned", "Asset is not assigned.");
        var open = _assignments.Single(a => a.IsOpen);
        Rule.Ensure(on >= open.AssignedOn, "invalid_return_date", "Return date cannot be before assignment date.");
        open.Close(on, condition, signatureFileId, notes);
        var employeeId = CurrentEmployeeId!.Value;
        CurrentEmployeeId = null;
        Condition = condition;
        Status = condition == AssetCondition.Damaged ? AssetStatus.InMaintenance : AssetStatus.Available;
        Raise(new AssetReturned(TenantId, Id, employeeId, on, condition));
    }

    public void Reserve() { Rule.Ensure(Status == AssetStatus.Available, "asset_unavailable", "Only available assets can be reserved."); Status = AssetStatus.Reserved; }
    public void ReleaseReservation() { if (Status == AssetStatus.Reserved) Status = AssetStatus.Available; }

    public MaintenanceRecord SendToMaintenance(DateOnly on, string description, string? vendor)
    {
        Rule.Ensure(Status is AssetStatus.Available or AssetStatus.InMaintenance or AssetStatus.Reserved, "asset_busy", "Return the asset before sending it to maintenance.");
        Rule.Ensure(_maintenance.All(m => m.CompletedOn is not null), "maintenance_open", "Asset already has an open maintenance record.");
        var record = new MaintenanceRecord(TenantId, on, description, vendor);
        _maintenance.Add(record);
        Status = AssetStatus.InMaintenance;
        return record;
    }

    public void CompleteMaintenance(DateOnly on, decimal? cost, string? resolution, AssetCondition condition, DateOnly? nextDue)
    {
        var open = _maintenance.FirstOrDefault(m => m.CompletedOn is null) ?? throw new DomainException("No open maintenance record.", "no_maintenance");
        open.Complete(on, cost, resolution);
        Condition = condition;
        NextMaintenanceDue = nextDue;
        Status = AssetStatus.Available;
    }

    public void Dispose(DateOnly on, DisposalMethod method, decimal? value)
    {
        Rule.Ensure(Status != AssetStatus.Assigned, "asset_assigned", "Assigned assets must be returned before disposal.");
        Rule.Ensure(Status != AssetStatus.Disposed, "already_disposed", "Asset is already disposed.");
        Status = AssetStatus.Disposed;
        DisposedOn = on;
        DisposalMethod = method;
        DisposalValue = value;
        Raise(new AssetDisposed(TenantId, Id, method));
    }

    public void ReportLost(DateOnly on)
    {
        if (Status == AssetStatus.Assigned) _assignments.Single(a => a.IsOpen).Close(on, AssetCondition.Damaged, null, "Reported lost");
        CurrentEmployeeId = null;
        Status = AssetStatus.Lost;
    }

    /// <summary>Book value as of a date using the category's depreciation settings.</summary>
    public decimal BookValue(DateOnly asOf, AssetCategory category)
    {
        if (PurchaseCost is null || PurchaseDate is null) return 0;
        if (category.DepreciationMethod == DepreciationMethod.None || category.UsefulLifeMonths <= 0) return PurchaseCost.Value;
        var months = Math.Max(0, (asOf.Year - PurchaseDate.Value.Year) * 12 + asOf.Month - PurchaseDate.Value.Month);
        var salvage = PurchaseCost.Value * category.SalvagePercent / 100m;
        if (category.DepreciationMethod == DepreciationMethod.StraightLine)
        {
            var monthly = (PurchaseCost.Value - salvage) / category.UsefulLifeMonths;
            return Math.Round(Math.Max(salvage, PurchaseCost.Value - monthly * months), 2);
        }
        var rate = 2m / category.UsefulLifeMonths; // double-declining monthly rate
        var value = PurchaseCost.Value;
        for (var i = 0; i < months && value > salvage; i++) value -= value * rate;
        return Math.Round(Math.Max(salvage, value), 2);
    }
}

public sealed record AssetRegistered(Guid TenantId, Guid AssetId, string Tag) : DomainEvent;
public sealed record AssetAssigned(Guid TenantId, Guid AssetId, Guid EmployeeId, DateOnly On) : DomainEvent, IIntegrationEvent;
public sealed record AssetReturned(Guid TenantId, Guid AssetId, Guid EmployeeId, DateOnly On, AssetCondition Condition) : DomainEvent, IIntegrationEvent;
public sealed record AssetDisposed(Guid TenantId, Guid AssetId, DisposalMethod Method) : DomainEvent;

/// <summary>Employee request for an asset of a category; fulfilled by assigning a specific asset after approval.</summary>
public sealed class AssetRequest : TenantEntity, IAggregateRoot, IWorkflowSubject
{
    private AssetRequest() { }
    public Guid EmployeeId { get; private set; }
    public Guid CategoryId { get; private set; }
    public string Justification { get; private set; } = default!;
    public DateOnly? NeededBy { get; private set; }
    public WorkflowStatus Status { get; private set; }
    public Guid? WorkflowInstanceId { get; private set; }
    public Guid? FulfilledAssetId { get; private set; }
    public DateTime? FulfilledAt { get; private set; }

    public string SubjectType => WorkflowSubjectTypes.AssetRequest;

    public static AssetRequest Create(Guid tenantId, Guid employeeId, Guid categoryId, string justification, DateOnly? neededBy) =>
        new() { TenantId = tenantId, EmployeeId = employeeId, CategoryId = categoryId, Justification = Guard.NotEmpty(justification, nameof(justification), 1000), NeededBy = neededBy, Status = WorkflowStatus.Submitted };

    public void Fulfil(Guid assetId, DateTime at)
    {
        Rule.Ensure(Status == WorkflowStatus.Approved, "not_approved", "Request must be approved before fulfilment.");
        Rule.Ensure(FulfilledAssetId is null, "already_fulfilled", "Request already fulfilled.");
        FulfilledAssetId = assetId;
        FulfilledAt = at;
    }

    public IReadOnlyDictionary<string, object?> GetWorkflowContext() => new Dictionary<string, object?> { ["categoryId"] = CategoryId.ToString(), ["employeeId"] = EmployeeId.ToString() };
    public void OnWorkflowStarted(Guid instanceId) { WorkflowInstanceId = instanceId; Status = WorkflowStatus.InProgress; }
    public void OnWorkflowApproved() { Status = WorkflowStatus.Approved; Raise(new AssetRequestApproved(TenantId, Id, EmployeeId, CategoryId)); }
    public void OnWorkflowRejected() => Status = WorkflowStatus.Rejected;
    public void OnWorkflowReturned() => Status = WorkflowStatus.Returned;
    public void OnWorkflowCancelled() => Status = WorkflowStatus.Cancelled;
}

public sealed record AssetRequestApproved(Guid TenantId, Guid RequestId, Guid EmployeeId, Guid CategoryId) : DomainEvent;
