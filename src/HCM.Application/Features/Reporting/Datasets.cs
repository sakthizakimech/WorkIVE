using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Security;

namespace HCM.Application.Features.Reporting;

public enum FieldType { String = 0, Number = 1, Money = 2, Date = 3, DateTime = 4, Boolean = 5 }

/// <summary>A reportable field: a whitelisted SQL expression. Users never supply SQL.</summary>
public sealed record DatasetField(string Name, string Label, FieldType Type, string Sql, string? MaskCategory = null, bool Groupable = true, string? Lookup = null);

/// <summary>
/// Semantic dataset over the relational model, written in T-SQL (translated by <see cref="PostgreSqlTranslator"/> on PostgreSQL). <see cref="FromSql"/> must alias the tenant-scoped root and include
/// <c>@TenantId</c> predicates; <see cref="EmployeeIdSql"/> enables row-level data-scope filtering.
/// </summary>
public sealed record DatasetDefinition(string Code, string Name, string Module, string Permission, string FromSql, string? EmployeeIdSql, IReadOnlyList<DatasetField> Fields,
    string? DefaultDateField = null)
{
    private readonly Dictionary<string, DatasetField> _byName = Fields.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
    /// <summary>Datasets with the employee columns (alias <c>e</c>) also offer every tenant dimension as <c>dim_CODE</c> and its parent value as <c>dimparent_CODE</c>.</summary>
    public bool HasEmployeeColumns => _byName.ContainsKey("employeeNumber");
    public DatasetField? Field(string name) => _byName.GetValueOrDefault(name) ?? (HasEmployeeColumns ? DatasetCatalog.DimensionField(name) : null);
}

public static class DatasetCatalog
{
    private const string EmployeeJoins = """
        LEFT JOIN Departments d ON d.Id = e.DepartmentId
        LEFT JOIN LegalEntities le ON le.Id = e.LegalEntityId
        LEFT JOIN Branches b ON b.Id = e.BranchId
        LEFT JOIN Grades g ON g.Id = e.GradeId
        LEFT JOIN Positions pos ON pos.Id = e.PositionId
        LEFT JOIN CostCenters cc ON cc.Id = e.CostCenterId
        LEFT JOIN Employees mgr ON mgr.Id = e.ManagerId
        LEFT JOIN Employees fmgr ON fmgr.Id = e.FunctionalManagerId
        LEFT JOIN Departments d2 ON d2.Id = d.ParentId
        LEFT JOIN Departments d3 ON d3.Id = d2.ParentId
        LEFT JOIN Departments d4 ON d4.Id = d3.ParentId
        LEFT JOIN Departments d5 ON d5.Id = d4.ParentId
        LEFT JOIN LegalEntities le2 ON le2.Id = le.ParentId
        LEFT JOIN LegalEntities le3 ON le3.Id = le2.ParentId
        LEFT JOIN LegalEntities le4 ON le4.Id = le3.ParentId
        """;

    /// <summary>The most specific region listing the employee's country, and the region above it.</summary>
    private const string RegionSql = "(SELECT MAX(JSON_VALUE(rg.Name, '$.en')) FROM Regions rg WHERE rg.TenantId = e.TenantId AND rg.IsDeleted = 0 AND rg.IsActive = 1 AND rg.CountryCodes LIKE CONCAT('%\"', e.CountryCode, '\"%'))";
    private const string RegionGroupSql = "(SELECT MAX(JSON_VALUE(rgp.Name, '$.en')) FROM Regions rg JOIN Regions rgp ON rgp.Id = rg.ParentId WHERE rg.TenantId = e.TenantId AND rg.IsDeleted = 0 AND rg.IsActive = 1 AND rg.CountryCodes LIKE CONCAT('%\"', e.CountryCode, '\"%'))";

    private static readonly System.Text.RegularExpressions.Regex DimensionFieldName = new("^(dim|dimparent)_([A-Za-z][A-Za-z0-9_]{0,29})$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>A tenant dimension as a report field: <c>dim_BU</c> is the employee's business unit, <c>dimparent_BU</c> the value above it (roll-up).</summary>
    public static DatasetField? DimensionField(string name)
    {
        var m = DimensionFieldName.Match(name);
        if (!m.Success) return null;
        var code = m.Groups[2].Value.ToUpperInvariant(); // letters, digits and '_' only: safe inside the literal
        var valueAlias = m.Groups[1].Value == "dim" ? "dv" : "dvp";
        var join = valueAlias == "dvp" ? " JOIN DimensionValues dvp ON dvp.Id = dv.ParentId" : "";
        var sql = $"(SELECT MAX(JSON_VALUE({valueAlias}.Name, '$.en')) FROM EmployeeDimensionValues edv JOIN DimensionValues dv ON dv.Id = edv.DimensionValueId{join} "
            + $"JOIN Dimensions dm ON dm.Id = edv.DimensionId WHERE edv.EmployeeId = e.Id AND edv.IsDeleted = 0 AND dm.Code = '{code}')";
        return new DatasetField(name, m.Groups[1].Value == "dim" ? code : $"{code} (parent)", FieldType.String, sql);
    }

    private static IEnumerable<DatasetField> EmployeeFields() =>
    [
        new("employeeNumber", "Employee #", FieldType.String, "e.EmployeeNumber"),
        new("employeeName", "Employee", FieldType.String, "e.DisplayName"),
        new("department", "Department", FieldType.String, "d.Name"),
        new("legalEntity", "Legal entity", FieldType.String, "le.Name"),
        new("branch", "Branch", FieldType.String, "b.Name"),
        new("grade", "Grade", FieldType.String, "g.Name"),
        new("position", "Position", FieldType.String, "JSON_VALUE(pos.Title, '$.en')"),
        new("costCenter", "Cost center", FieldType.String, "cc.Name"),
        new("jobTitle", "Job title", FieldType.String, "e.JobTitle"),
        new("manager", "Manager", FieldType.String, "mgr.DisplayName"),
        new("functionalManager", "Functional manager", FieldType.String, "fmgr.DisplayName"),
        new("parentDepartment", "Parent department", FieldType.String, "COALESCE(d2.Name, d.Name)"),
        new("topDepartment", "Top-level department", FieldType.String, "COALESCE(d5.Name, d4.Name, d3.Name, d2.Name, d.Name)"),
        new("parentLegalEntity", "Parent company", FieldType.String, "COALESCE(le2.Name, le.Name)"),
        new("groupCompany", "Group company", FieldType.String, "COALESCE(le4.Name, le3.Name, le2.Name, le.Name)"),
        new("region", "Region", FieldType.String, RegionSql),
        new("regionGroup", "Region group", FieldType.String, $"COALESCE({RegionGroupSql}, {RegionSql})"),
        new("country", "Work country", FieldType.String, "e.CountryCode", Lookup: "COUNTRY"),
        new("nationality", "Nationality", FieldType.String, "e.Nationality", Lookup: "COUNTRY"),
        new("gender", "Gender", FieldType.String, "e.Gender"),
        new("employmentStatus", "Employment status", FieldType.String, "e.Status"),
        new("employmentType", "Employment type", FieldType.String, "e.EmploymentType"),
        new("hireDate", "Hire date", FieldType.Date, "e.HireDate"),
    ];

    private static IReadOnlyList<DatasetField> With(params IEnumerable<DatasetField>[] parts) => parts.SelectMany(p => p).ToList();

    private const string SalaryGrossSql = """
        (SELECT SUM(sca.Amount) FROM SalaryRecords sr
           JOIN SalaryComponentAmounts sca ON sca.SalaryRecordId = sr.Id
           JOIN PayComponents pc ON pc.Code = sca.ComponentCode AND pc.TenantId = sr.TenantId AND pc.Type = 'Earning' AND pc.IsDeleted = 0
          WHERE sr.EmployeeId = e.Id AND sr.IsDeleted = 0 AND sr.EffectiveFrom <= CAST(GETUTCDATE() AS date) AND (sr.EffectiveTo IS NULL OR sr.EffectiveTo >= CAST(GETUTCDATE() AS date)))
        """;

    public static readonly IReadOnlyList<DatasetDefinition> All =
    [
        new("employees", "Employees", Modules.Employees, Permissions.Employees.View,
            $"FROM Employees e {EmployeeJoins} WHERE e.TenantId = @TenantId AND e.IsDeleted = 0", "e.Id",
            With(EmployeeFields(),
            [
                new("workEmail", "Work email", FieldType.String, "e.WorkEmail", Groupable: false),
                new("mobilePhone", "Mobile", FieldType.String, "e.MobilePhone", MaskedFields.PersonalContact, Groupable: false),
                new("dateOfBirth", "Date of birth", FieldType.Date, "e.DateOfBirth", MaskedFields.DateOfBirth),
                new("age", "Age", FieldType.Number, "DATEDIFF(year, e.DateOfBirth, GETUTCDATE())", MaskedFields.DateOfBirth),
                new("ageBand", "Age band", FieldType.String, "CASE WHEN e.DateOfBirth IS NULL THEN 'Unknown' WHEN DATEDIFF(year, e.DateOfBirth, GETUTCDATE()) < 25 THEN '<25' WHEN DATEDIFF(year, e.DateOfBirth, GETUTCDATE()) < 35 THEN '25-34' WHEN DATEDIFF(year, e.DateOfBirth, GETUTCDATE()) < 45 THEN '35-44' WHEN DATEDIFF(year, e.DateOfBirth, GETUTCDATE()) < 55 THEN '45-54' ELSE '55+' END"),
                new("yearsOfService", "Years of service", FieldType.Number, "CAST(DATEDIFF(day, e.HireDate, COALESCE(e.LastWorkingDate, CAST(GETUTCDATE() AS date))) / 365.25 AS decimal(9,2))"),
                new("tenureBand", "Tenure band", FieldType.String, "CASE WHEN DATEDIFF(month, e.HireDate, GETUTCDATE()) < 12 THEN '<1y' WHEN DATEDIFF(month, e.HireDate, GETUTCDATE()) < 36 THEN '1-3y' WHEN DATEDIFF(month, e.HireDate, GETUTCDATE()) < 60 THEN '3-5y' WHEN DATEDIFF(month, e.HireDate, GETUTCDATE()) < 120 THEN '5-10y' ELSE '10y+' END"),
                new("maritalStatus", "Marital status", FieldType.String, "e.MaritalStatus"),
                new("religion", "Religion", FieldType.String, "e.Religion"),
                new("probationEndDate", "Probation end", FieldType.Date, "e.ProbationEndDate"),
                new("confirmationDate", "Confirmation date", FieldType.Date, "e.ConfirmationDate"),
                new("noticeDate", "Notice date", FieldType.Date, "e.NoticeDate"),
                new("lastWorkingDate", "Last working date", FieldType.Date, "e.LastWorkingDate"),
                new("terminationType", "Separation type", FieldType.String, "e.TerminationType"),
                new("terminationReason", "Separation reason", FieldType.String, "e.TerminationReason", Groupable: false),
                new("hireYear", "Hire year", FieldType.Number, "YEAR(e.HireDate)"),
                new("hireMonth", "Hire month", FieldType.String, "FORMAT(e.HireDate, 'yyyy-MM')"),
                new("exitMonth", "Exit month", FieldType.String, "FORMAT(e.LastWorkingDate, 'yyyy-MM')"),
                new("monthlyGross", "Monthly gross", FieldType.Money, SalaryGrossSql, MaskedFields.Salary, Groupable: false),
                new("headcount", "Headcount", FieldType.Number, "1", Groupable: false),
                new("hasUser", "Has login", FieldType.Boolean, "CASE WHEN e.UserId IS NULL THEN 0 ELSE 1 END"),
            ]), "hireDate"),

        // One row per job record: filter "Effective from" on or before a date and "Effective until" on or after it to see the organisation as at that date.
        new("org_history", "Organisation history", Modules.Employees, Permissions.Employees.View,
            """
            FROM JobAssignments ja JOIN Employees e ON e.Id = ja.EmployeeId
            LEFT JOIN Departments d ON d.Id = ja.DepartmentId
            LEFT JOIN Departments d2 ON d2.Id = d.ParentId
            LEFT JOIN LegalEntities le ON le.Id = ja.LegalEntityId
            LEFT JOIN LegalEntities le2 ON le2.Id = le.ParentId
            LEFT JOIN Branches b ON b.Id = ja.BranchId
            LEFT JOIN Grades g ON g.Id = ja.GradeId
            LEFT JOIN Positions pos ON pos.Id = ja.PositionId
            LEFT JOIN CostCenters cc ON cc.Id = ja.CostCenterId
            LEFT JOIN Employees mgr ON mgr.Id = ja.ManagerId
            LEFT JOIN Employees fmgr ON fmgr.Id = ja.FunctionalManagerId
            WHERE ja.TenantId = @TenantId AND ja.IsDeleted = 0 AND e.IsDeleted = 0
            """, "ja.EmployeeId",
            [
                new("employeeNumber", "Employee #", FieldType.String, "e.EmployeeNumber"),
                new("employeeName", "Employee", FieldType.String, "e.DisplayName"),
                new("effectiveFrom", "Effective from", FieldType.Date, "ja.EffectiveFrom"),
                new("effectiveUntil", "Effective until", FieldType.Date, "COALESCE(ja.EffectiveTo, CAST('9999-12-31' AS date))"),
                new("reason", "Change reason", FieldType.String, "ja.Reason"),
                new("jobTitle", "Job title", FieldType.String, "ja.JobTitle"),
                new("department", "Department", FieldType.String, "d.Name"),
                new("parentDepartment", "Parent department", FieldType.String, "COALESCE(d2.Name, d.Name)"),
                new("legalEntity", "Legal entity", FieldType.String, "le.Name"),
                new("parentLegalEntity", "Parent company", FieldType.String, "COALESCE(le2.Name, le.Name)"),
                new("branch", "Branch", FieldType.String, "b.Name"),
                new("grade", "Grade", FieldType.String, "g.Name"),
                new("position", "Position", FieldType.String, "JSON_VALUE(pos.Title, '$.en')"),
                new("costCenter", "Cost center", FieldType.String, "cc.Name"),
                new("manager", "Manager", FieldType.String, "mgr.DisplayName"),
                new("functionalManager", "Functional manager", FieldType.String, "fmgr.DisplayName"),
                new("country", "Work country", FieldType.String, "le.CountryCode", Lookup: "COUNTRY"),
                new("headcount", "Headcount", FieldType.Number, "1", Groupable: false),
            ], "effectiveFrom"),

        new("leave_requests", "Leave requests", Modules.Leave, Permissions.Leave.RequestView,
            $"FROM LeaveRequests lr JOIN LeaveTypes lt ON lt.Id = lr.LeaveTypeId JOIN Employees e ON e.Id = lr.EmployeeId {EmployeeJoins} WHERE lr.TenantId = @TenantId AND lr.IsDeleted = 0",
            "lr.EmployeeId",
            With(EmployeeFields(),
            [
                new("leaveType", "Leave type", FieldType.String, "JSON_VALUE(lt.Name, '$.en')"),
                new("isPaid", "Paid leave", FieldType.Boolean, "lt.IsPaid"),
                new("startDate", "Start", FieldType.Date, "lr.StartDate"),
                new("endDate", "End", FieldType.Date, "lr.EndDate"),
                new("days", "Days", FieldType.Number, "lr.Days", Groupable: false),
                new("status", "Status", FieldType.String, "lr.Status"),
                new("submittedAt", "Submitted", FieldType.DateTime, "lr.SubmittedAt"),
                new("decidedAt", "Decided", FieldType.DateTime, "lr.DecidedAt"),
                new("approvalHours", "Approval time (h)", FieldType.Number, "DATEDIFF(hour, lr.SubmittedAt, lr.DecidedAt)", Groupable: false),
                new("reason", "Reason", FieldType.String, "lr.Reason", Groupable: false),
                new("month", "Month", FieldType.String, "FORMAT(lr.StartDate, 'yyyy-MM')"),
                new("year", "Year", FieldType.Number, "YEAR(lr.StartDate)"),
                new("requests", "Requests", FieldType.Number, "1", Groupable: false),
            ]), "startDate"),

        new("leave_ledger", "Leave ledger", Modules.Leave, Permissions.Leave.RequestView,
            $"FROM LeaveLedgerEntries ll JOIN LeaveTypes lt ON lt.Id = ll.LeaveTypeId JOIN Employees e ON e.Id = ll.EmployeeId {EmployeeJoins} WHERE ll.TenantId = @TenantId AND ll.IsDeleted = 0",
            "ll.EmployeeId",
            With(EmployeeFields(),
            [
                new("leaveType", "Leave type", FieldType.String, "JSON_VALUE(lt.Name, '$.en')"),
                new("year", "Year", FieldType.Number, "ll.Year"),
                new("entryType", "Entry type", FieldType.String, "ll.EntryType"),
                new("entryDate", "Entry date", FieldType.Date, "ll.EntryDate"),
                new("amount", "Days", FieldType.Number, "ll.Amount", Groupable: false),
                new("credit", "Credits", FieldType.Number, "CASE WHEN ll.Amount > 0 THEN ll.Amount ELSE 0 END", Groupable: false),
                new("debit", "Debits", FieldType.Number, "CASE WHEN ll.Amount < 0 THEN -ll.Amount ELSE 0 END", Groupable: false),
                new("expiresOn", "Expires on", FieldType.Date, "ll.ExpiresOn"),
                new("description", "Description", FieldType.String, "ll.Notes", Groupable: false),
            ]), "entryDate"),

        new("attendance", "Attendance", Modules.Attendance, Permissions.Attendance.View,
            $"FROM AttendanceRecords ar JOIN Employees e ON e.Id = ar.EmployeeId LEFT JOIN Shifts sh ON sh.Id = ar.ShiftId {EmployeeJoins} WHERE ar.TenantId = @TenantId AND ar.IsDeleted = 0",
            "ar.EmployeeId",
            With(EmployeeFields(),
            [
                new("workDate", "Date", FieldType.Date, "ar.WorkDate"),
                new("weekday", "Weekday", FieldType.String, "DATENAME(weekday, ar.WorkDate)"),
                new("month", "Month", FieldType.String, "FORMAT(ar.WorkDate, 'yyyy-MM')"),
                new("shift", "Shift", FieldType.String, "sh.Name"),
                new("status", "Status", FieldType.String, "ar.Status"),
                new("firstIn", "First in (UTC)", FieldType.DateTime, "ar.FirstInUtc", Groupable: false),
                new("lastOut", "Last out (UTC)", FieldType.DateTime, "ar.LastOutUtc", Groupable: false),
                new("workedHours", "Worked hours", FieldType.Number, "CAST(ar.WorkedMinutes / 60.0 AS decimal(9,2))", Groupable: false),
                new("lateMinutes", "Late minutes", FieldType.Number, "ar.LateMinutes", Groupable: false),
                new("earlyOutMinutes", "Early-out minutes", FieldType.Number, "ar.EarlyOutMinutes", Groupable: false),
                new("overtimeHours", "Overtime hours", FieldType.Number, "CAST(ar.OvertimeMinutes / 60.0 AS decimal(9,2))", Groupable: false),
                new("approvedOvertimeHours", "Approved OT hours", FieldType.Number, "CAST(ar.ApprovedOvertimeMinutes / 60.0 AS decimal(9,2))", Groupable: false),
                new("isLate", "Late", FieldType.Boolean, "CASE WHEN ar.LateMinutes > 0 THEN 1 ELSE 0 END"),
                new("lateCount", "Late days", FieldType.Number, "CASE WHEN ar.LateMinutes > 0 THEN 1 ELSE 0 END", Groupable: false),
                new("absentCount", "Absent days", FieldType.Number, "CASE WHEN ar.Status = 'Absent' THEN 1 ELSE 0 END", Groupable: false),
                new("presentCount", "Present days", FieldType.Number, "CASE WHEN ar.Status IN ('Present','Late','HalfDay') THEN 1 ELSE 0 END", Groupable: false),
                new("isRegularized", "Regularized", FieldType.Boolean, "ar.IsRegularized"),
                new("geofenceViolation", "Geofence violation", FieldType.Boolean, "ar.HasGeofenceViolation"),
                new("days", "Days", FieldType.Number, "1", Groupable: false),
            ]), "workDate"),

        new("payslips", "Payslips", Modules.Payroll, Permissions.Payroll.View,
            $"FROM Payslips p JOIN PayrollRuns r ON r.Id = p.PayrollRunId JOIN Employees e ON e.Id = p.EmployeeId {EmployeeJoins} WHERE p.TenantId = @TenantId AND p.IsDeleted = 0 AND r.RunStatus <> 'Cancelled'",
            "p.EmployeeId",
            With(EmployeeFields(),
            [
                new("year", "Year", FieldType.Number, "r.Year"),
                new("month", "Month", FieldType.Number, "r.Month"),
                new("period", "Period", FieldType.String, "CONCAT(r.Year, '-', RIGHT(CONCAT('0', CAST(r.Month AS varchar(2))), 2))"),
                new("runType", "Run type", FieldType.String, "r.RunType"),
                new("runStatus", "Run status", FieldType.String, "r.RunStatus"),
                new("payDate", "Pay date", FieldType.Date, "r.PayDate"),
                new("currency", "Currency", FieldType.String, "p.Currency"),
                new("paidDays", "Paid days", FieldType.Number, "p.PaidDays", Groupable: false),
                new("lopDays", "LOP days", FieldType.Number, "p.LopDays", Groupable: false),
                new("overtimeHours", "OT hours", FieldType.Number, "p.OvertimeHours", Groupable: false),
                new("gross", "Gross", FieldType.Money, "p.GrossEarnings", MaskedFields.Salary, false),
                new("deductions", "Deductions", FieldType.Money, "p.TotalDeductions", MaskedFields.Salary, false),
                new("employerContributions", "Employer contributions", FieldType.Money, "p.EmployerContributions", MaskedFields.Salary, false),
                new("employerCost", "Employer cost", FieldType.Money, "p.GrossEarnings + p.EmployerContributions", MaskedFields.Salary, false),
                new("net", "Net pay", FieldType.Money, "p.NetPay", MaskedFields.Salary, false),
                new("onHold", "On hold", FieldType.Boolean, "p.IsOnHold"),
                new("bankName", "Bank", FieldType.String, "p.BankName", MaskedFields.Bank),
                new("payslips", "Payslips", FieldType.Number, "1", Groupable: false),
            ]), "payDate"),

        new("payroll_lines", "Payroll components", Modules.Payroll, Permissions.Payroll.View,
            $"FROM PayslipLines pl JOIN Payslips p ON p.Id = pl.PayslipId JOIN PayrollRuns r ON r.Id = p.PayrollRunId JOIN Employees e ON e.Id = p.EmployeeId {EmployeeJoins} WHERE pl.TenantId = @TenantId AND pl.IsDeleted = 0 AND r.RunStatus <> 'Cancelled' AND p.IsOnHold = 0",
            "p.EmployeeId",
            With(EmployeeFields(),
            [
                new("year", "Year", FieldType.Number, "r.Year"),
                new("month", "Month", FieldType.Number, "r.Month"),
                new("period", "Period", FieldType.String, "CONCAT(r.Year, '-', RIGHT(CONCAT('0', CAST(r.Month AS varchar(2))), 2))"),
                new("runStatus", "Run status", FieldType.String, "r.RunStatus"),
                new("componentCode", "Component", FieldType.String, "pl.ComponentCode"),
                new("componentName", "Component name", FieldType.String, "pl.ComponentName"),
                new("componentType", "Type", FieldType.String, "pl.Type"),
                new("glAccount", "GL account", FieldType.String, "pl.GlAccount"),
                new("amount", "Amount", FieldType.Money, "pl.Amount", MaskedFields.Salary, false),
                new("currency", "Currency", FieldType.String, "p.Currency"),
            ]), null),

        new("salary_history", "Salary history", Modules.Employees, Permissions.Employees.SalaryView,
            $"FROM SalaryRecords sr JOIN Employees e ON e.Id = sr.EmployeeId {EmployeeJoins} WHERE sr.TenantId = @TenantId AND sr.IsDeleted = 0",
            "sr.EmployeeId",
            With(EmployeeFields(),
            [
                new("effectiveFrom", "Effective from", FieldType.Date, "sr.EffectiveFrom"),
                new("effectiveTo", "Effective to", FieldType.Date, "sr.EffectiveTo"),
                new("reason", "Reason", FieldType.String, "sr.Reason"),
                new("currency", "Currency", FieldType.String, "sr.Currency"),
                new("gross", "Monthly gross", FieldType.Money, "(SELECT SUM(sca.Amount) FROM SalaryComponentAmounts sca JOIN PayComponents pc ON pc.Code = sca.ComponentCode AND pc.TenantId = sr.TenantId AND pc.Type = 'Earning' AND pc.IsDeleted = 0 WHERE sca.SalaryRecordId = sr.Id)", MaskedFields.Salary, false),
                new("basic", "Basic", FieldType.Money, "(SELECT SUM(sca.Amount) FROM SalaryComponentAmounts sca WHERE sca.SalaryRecordId = sr.Id AND sca.ComponentCode = 'BASIC')", MaskedFields.Salary, false),
                new("isCurrent", "Current", FieldType.Boolean, "CASE WHEN sr.EffectiveTo IS NULL THEN 1 ELSE 0 END"),
            ]), "effectiveFrom"),

        new("job_history", "Job history", Modules.Employees, Permissions.Employees.View,
            $"FROM JobAssignments ja JOIN Employees e ON e.Id = ja.EmployeeId {EmployeeJoins} LEFT JOIN Departments jd ON jd.Id = ja.DepartmentId WHERE ja.TenantId = @TenantId AND ja.IsDeleted = 0",
            "ja.EmployeeId",
            With(EmployeeFields(),
            [
                new("effectiveFrom", "Effective from", FieldType.Date, "ja.EffectiveFrom"),
                new("effectiveTo", "Effective to", FieldType.Date, "ja.EffectiveTo"),
                new("changeReason", "Reason", FieldType.String, "ja.Reason"),
                new("assignmentTitle", "Title (at the time)", FieldType.String, "ja.JobTitle"),
                new("assignmentDepartment", "Department (at the time)", FieldType.String, "jd.Name"),
                new("changeYear", "Year", FieldType.Number, "YEAR(ja.EffectiveFrom)"),
                new("changes", "Changes", FieldType.Number, "1", Groupable: false),
            ]), "effectiveFrom"),

        new("contracts", "Contracts", Modules.Employees, Permissions.Employees.View,
            $"FROM EmploymentContracts ec JOIN Employees e ON e.Id = ec.EmployeeId {EmployeeJoins} WHERE ec.TenantId = @TenantId AND ec.IsDeleted = 0",
            "ec.EmployeeId",
            With(EmployeeFields(),
            [
                new("contractNumber", "Contract #", FieldType.String, "ec.ContractNumber", Groupable: false),
                new("contractType", "Contract type", FieldType.String, "ec.ContractType"),
                new("effectiveFrom", "From", FieldType.Date, "ec.EffectiveFrom"),
                new("effectiveTo", "To", FieldType.Date, "ec.EffectiveTo"),
                new("daysToEnd", "Days to end", FieldType.Number, "DATEDIFF(day, CAST(GETUTCDATE() AS date), ec.EffectiveTo)", Groupable: false),
                new("noticePeriodDays", "Notice (days)", FieldType.Number, "ec.NoticePeriodDays"),
                new("weeklyHours", "Weekly hours", FieldType.Number, "ec.WeeklyHours"),
            ]), "effectiveTo"),

        new("documents", "Employee documents", Modules.Employees, Permissions.Employees.View,
            $"FROM EmployeeDocuments doc JOIN Employees e ON e.Id = doc.EmployeeId {EmployeeJoins} WHERE doc.TenantId = @TenantId AND doc.IsDeleted = 0",
            "doc.EmployeeId",
            With(EmployeeFields(),
            [
                new("documentType", "Document", FieldType.String, "doc.DocumentType"),
                new("documentNumber", "Number", FieldType.String, "doc.Number", MaskedFields.NationalId, false),
                new("issuingCountry", "Issuing country", FieldType.String, "doc.IssuingCountry"),
                new("issueDate", "Issued", FieldType.Date, "doc.IssueDate"),
                new("expiryDate", "Expires", FieldType.Date, "doc.ExpiryDate"),
                new("daysToExpiry", "Days to expiry", FieldType.Number, "DATEDIFF(day, CAST(GETUTCDATE() AS date), doc.ExpiryDate)", Groupable: false),
                new("expiryStatus", "Expiry status", FieldType.String, "CASE WHEN doc.ExpiryDate IS NULL THEN 'No expiry' WHEN doc.ExpiryDate < CAST(GETUTCDATE() AS date) THEN 'Expired' WHEN doc.ExpiryDate <= DATEADD(day, 30, CAST(GETUTCDATE() AS date)) THEN 'Expiring 30d' WHEN doc.ExpiryDate <= DATEADD(day, 90, CAST(GETUTCDATE() AS date)) THEN 'Expiring 90d' ELSE 'Valid' END"),
                new("hasFile", "Has scan", FieldType.Boolean, "CASE WHEN doc.FileId IS NULL THEN 0 ELSE 1 END"),
            ]), "expiryDate"),

        new("dependents", "Dependents", Modules.Employees, Permissions.Employees.View,
            $"FROM Dependents dep JOIN Employees e ON e.Id = dep.EmployeeId {EmployeeJoins} WHERE dep.TenantId = @TenantId AND dep.IsDeleted = 0",
            "dep.EmployeeId",
            With(EmployeeFields(),
            [
                new("dependentName", "Dependent", FieldType.String, "dep.Name", Groupable: false),
                new("relation", "Relation", FieldType.String, "dep.Relation"),
                new("dependentDob", "Date of birth", FieldType.Date, "dep.DateOfBirth", MaskedFields.DateOfBirth),
                new("dependentAge", "Age", FieldType.Number, "DATEDIFF(year, dep.DateOfBirth, GETUTCDATE())"),
                new("isInsured", "Insured", FieldType.Boolean, "dep.IsInsured"),
                new("dependents", "Dependents", FieldType.Number, "1", Groupable: false),
            ])),

        new("assets", "Assets", Modules.Assets, Permissions.Assets.View,
            "FROM Assets a JOIN AssetCategories ac ON ac.Id = a.CategoryId LEFT JOIN Employees e ON e.Id = a.CurrentEmployeeId LEFT JOIN Branches b ON b.Id = a.BranchId LEFT JOIN LegalEntities le ON le.Id = a.LegalEntityId LEFT JOIN Departments d ON d.Id = e.DepartmentId WHERE a.TenantId = @TenantId AND a.IsDeleted = 0",
            null,
            [
                new("tag", "Tag", FieldType.String, "a.Tag", Groupable: false),
                new("assetName", "Asset", FieldType.String, "a.Name", Groupable: false),
                new("category", "Category", FieldType.String, "JSON_VALUE(ac.Name, '$.en')"),
                new("status", "Status", FieldType.String, "a.Status"),
                new("condition", "Condition", FieldType.String, "a.Condition"),
                new("serialNumber", "Serial #", FieldType.String, "a.SerialNumber", Groupable: false),
                new("manufacturer", "Manufacturer", FieldType.String, "a.Manufacturer"),
                new("model", "Model", FieldType.String, "a.Model"),
                new("vendor", "Vendor", FieldType.String, "a.Vendor"),
                new("purchaseDate", "Purchase date", FieldType.Date, "a.PurchaseDate"),
                new("purchaseYear", "Purchase year", FieldType.Number, "YEAR(a.PurchaseDate)"),
                new("purchaseCost", "Purchase cost", FieldType.Money, "a.PurchaseCost", Groupable: false),
                new("currency", "Currency", FieldType.String, "a.Currency"),
                new("warrantyExpiry", "Warranty expiry", FieldType.Date, "a.WarrantyExpiry"),
                new("daysToWarrantyExpiry", "Days to warranty end", FieldType.Number, "DATEDIFF(day, CAST(GETUTCDATE() AS date), a.WarrantyExpiry)", Groupable: false),
                new("nextMaintenanceDue", "Next maintenance", FieldType.Date, "a.NextMaintenanceDue"),
                new("assignedTo", "Assigned to", FieldType.String, "e.DisplayName"),
                new("assignedDepartment", "Assignee department", FieldType.String, "d.Name"),
                new("branch", "Branch", FieldType.String, "b.Name"),
                new("legalEntity", "Legal entity", FieldType.String, "le.Name"),
                new("ageMonths", "Age (months)", FieldType.Number, "DATEDIFF(month, a.PurchaseDate, GETUTCDATE())", Groupable: false),
                new("assets", "Assets", FieldType.Number, "1", Groupable: false),
            ], "purchaseDate"),

        new("asset_assignments", "Asset assignments", Modules.Assets, Permissions.Assets.View,
            $"FROM AssetAssignments aa JOIN Assets a ON a.Id = aa.AssetId JOIN AssetCategories ac ON ac.Id = a.CategoryId JOIN Employees e ON e.Id = aa.EmployeeId {EmployeeJoins} WHERE aa.TenantId = @TenantId AND aa.IsDeleted = 0",
            "aa.EmployeeId",
            With(EmployeeFields(),
            [
                new("tag", "Tag", FieldType.String, "a.Tag", Groupable: false),
                new("assetName", "Asset", FieldType.String, "a.Name", Groupable: false),
                new("category", "Category", FieldType.String, "JSON_VALUE(ac.Name, '$.en')"),
                new("assignedOn", "Assigned on", FieldType.Date, "aa.AssignedOn"),
                new("expectedReturnOn", "Expected return", FieldType.Date, "aa.ExpectedReturnOn"),
                new("returnedOn", "Returned on", FieldType.Date, "aa.ReturnedOn"),
                new("conditionOut", "Condition out", FieldType.String, "aa.ConditionOut"),
                new("conditionIn", "Condition in", FieldType.String, "aa.ConditionIn"),
                new("isOpen", "Currently held", FieldType.Boolean, "CASE WHEN aa.ReturnedOn IS NULL THEN 1 ELSE 0 END"),
                new("isOverdue", "Overdue", FieldType.Boolean, "CASE WHEN aa.ReturnedOn IS NULL AND aa.ExpectedReturnOn < CAST(GETUTCDATE() AS date) THEN 1 ELSE 0 END"),
                new("daysHeld", "Days held", FieldType.Number, "DATEDIFF(day, aa.AssignedOn, COALESCE(aa.ReturnedOn, CAST(GETUTCDATE() AS date)))", Groupable: false),
            ]), "assignedOn"),

        new("workflow_tasks", "Approval tasks", Modules.Workflow, Permissions.Workflow.ViewAll,
            "FROM WorkflowTasks wt JOIN WorkflowInstances wi ON wi.Id = wt.WorkflowInstanceId LEFT JOIN Users u ON u.Id = wt.AssigneeUserId WHERE wt.TenantId = @TenantId AND wt.IsDeleted = 0",
            null,
            [
                new("subjectType", "Request type", FieldType.String, "wi.SubjectType"),
                new("title", "Request", FieldType.String, "wi.SubjectTitle", Groupable: false),
                new("stepName", "Step", FieldType.String, "wt.StepName"),
                new("assignee", "Approver", FieldType.String, "u.DisplayName"),
                new("taskStatus", "Task status", FieldType.String, "wt.Status"),
                new("requestStatus", "Request status", FieldType.String, "wi.Status"),
                new("submittedAt", "Submitted", FieldType.DateTime, "wi.SubmittedAt"),
                new("dueAt", "Due", FieldType.DateTime, "wt.DueAt"),
                new("actedAt", "Acted", FieldType.DateTime, "wt.ActedAt"),
                new("turnaroundHours", "Turnaround (h)", FieldType.Number, "DATEDIFF(hour, wt.CreatedAt, wt.ActedAt)", Groupable: false),
                new("slaBreached", "SLA breached", FieldType.Boolean, "CASE WHEN wt.DueAt IS NOT NULL AND COALESCE(wt.ActedAt, GETUTCDATE()) > wt.DueAt THEN 1 ELSE 0 END"),
                new("month", "Month", FieldType.String, "FORMAT(wi.SubmittedAt, 'yyyy-MM')"),
                new("tasks", "Tasks", FieldType.Number, "1", Groupable: false),
            ], "submittedAt"),

        new("loans", "Loans & advances", Modules.Payroll, Permissions.Payroll.View,
            $"FROM Loans ln JOIN Employees e ON e.Id = ln.EmployeeId {EmployeeJoins} WHERE ln.TenantId = @TenantId AND ln.IsDeleted = 0",
            "ln.EmployeeId",
            With(EmployeeFields(),
            [
                new("loanType", "Loan type", FieldType.String, "ln.LoanType"),
                new("loanStatus", "Loan status", FieldType.String, "ln.LoanStatus"),
                new("principal", "Principal", FieldType.Money, "ln.Principal", MaskedFields.Salary, false),
                new("installments", "Installments", FieldType.Number, "ln.Installments", Groupable: false),
                new("installmentAmount", "Installment", FieldType.Money, "ln.InstallmentAmount", MaskedFields.Salary, false),
                new("repaid", "Repaid", FieldType.Money, "(SELECT COALESCE(SUM(rp.Amount), 0) FROM LoanRepayments rp WHERE rp.LoanId = ln.Id AND rp.IsDeleted = 0)", MaskedFields.Salary, false),
                new("outstanding", "Outstanding", FieldType.Money, "ln.Principal - (SELECT COALESCE(SUM(rp.Amount), 0) FROM LoanRepayments rp WHERE rp.LoanId = ln.Id AND rp.IsDeleted = 0)", MaskedFields.Salary, false),
                new("currency", "Currency", FieldType.String, "ln.Currency"),
                new("requestedOn", "Requested", FieldType.DateTime, "ln.CreatedAt"),
            ]), "requestedOn"),

        new("regularizations", "Attendance regularizations", Modules.Attendance, Permissions.Attendance.View,
            $"FROM RegularizationRequests rr JOIN Employees e ON e.Id = rr.EmployeeId {EmployeeJoins} WHERE rr.TenantId = @TenantId AND rr.IsDeleted = 0",
            "rr.EmployeeId",
            With(EmployeeFields(),
            [
                new("workDate", "Date", FieldType.Date, "rr.WorkDate"),
                new("status", "Status", FieldType.String, "rr.Status"),
                new("reason", "Reason", FieldType.String, "rr.Reason", Groupable: false),
                new("month", "Month", FieldType.String, "FORMAT(rr.WorkDate, 'yyyy-MM')"),
                new("requests", "Requests", FieldType.Number, "1", Groupable: false),
            ]), "workDate"),

        new("login_history", "Login history", Modules.Core, Permissions.Security.AuditView,
            "FROM LoginHistory lh WHERE lh.TenantId = @TenantId",
            null,
            [
                new("userName", "User", FieldType.String, "lh.UserName"),
                new("at", "Time (UTC)", FieldType.DateTime, "lh.At"),
                new("day", "Day", FieldType.Date, "CAST(lh.At AS date)"),
                new("ipAddress", "IP address", FieldType.String, "lh.IpAddress"),
                new("succeeded", "Succeeded", FieldType.Boolean, "lh.Succeeded"),
                new("failureReason", "Failure reason", FieldType.String, "lh.FailureReason"),
                new("method", "Method", FieldType.String, "lh.Method"),
                new("logins", "Logins", FieldType.Number, "1", Groupable: false),
            ], "at"),

        new("audit_logs", "Audit trail", Modules.Core, Permissions.Security.AuditView,
            "FROM AuditLogs al WHERE al.TenantId = @TenantId",
            null,
            [
                new("at", "Time (UTC)", FieldType.DateTime, "al.At"),
                new("day", "Day", FieldType.Date, "CAST(al.At AS date)"),
                new("entityType", "Entity", FieldType.String, "al.EntityType"),
                new("entityId", "Record id", FieldType.String, "al.EntityId", Groupable: false),
                new("action", "Action", FieldType.String, "al.Action"),
                new("userName", "User", FieldType.String, "al.UserName"),
                new("ipAddress", "IP address", FieldType.String, "al.IpAddress"),
                new("changes", "Changes", FieldType.Number, "1", Groupable: false),
            ], "at"),
    ];

    private static readonly Dictionary<string, DatasetDefinition> ByCode = All.ToDictionary(d => d.Code, StringComparer.OrdinalIgnoreCase);
    public static DatasetDefinition? Find(string code) => ByCode.GetValueOrDefault(code);
    public static DatasetDefinition Get(string code) => Find(code) ?? throw new NotFoundException("Dataset", code);
}
