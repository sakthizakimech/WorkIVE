namespace HCM.Application.Common.Settings;

[SettingKey("security.policy")]
public sealed class SecuritySettings
{
    public int PasswordMinLength { get; set; } = 10;
    public bool RequireUppercase { get; set; } = true;
    public bool RequireDigit { get; set; } = true;
    public bool RequireSymbol { get; set; } = true;
    public int PasswordExpiryDays { get; set; } = 0;
    public int PasswordHistory { get; set; } = 5;
    public int MaxFailedAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public bool RequireMfa { get; set; }
    public int AccessTokenMinutes { get; set; } = 30;
    public int RefreshTokenDays { get; set; } = 14;
    public int IdleTimeoutMinutes { get; set; } = 60;
    public int MaxConcurrentSessions { get; set; } = 5;
    public List<string> AllowedIpRanges { get; set; } = [];
}

[SettingKey("leave.general")]
public sealed class LeaveSettings
{
    public int LeaveYearStartMonth { get; set; } = 1;
    public bool AllowBackdatedRequests { get; set; } = true;
    public int MaxBackdatedDays { get; set; } = 30;
    public bool AllowCancellationOfApprovedLeave { get; set; } = true;
    public bool AllowPastLeaveCancellation { get; set; }
    public bool ShowTeamCalendarToEmployees { get; set; } = true;
}

[SettingKey("attendance.general")]
public sealed class AttendanceSettings
{
    public bool EnableMobilePunch { get; set; } = true;
    public bool EnableWebPunch { get; set; } = true;
    public bool EnforceGeofence { get; set; } = true;
    public bool RequireSelfie { get; set; }
    public int RegularizationMaxPastDays { get; set; } = 7;
    public int MaxRegularizationsPerMonth { get; set; } = 3;
    public int AutoCheckoutHour { get; set; } = -1;
    public bool LockOnPayrollLock { get; set; } = true;
    public int LatePenaltyThreshold { get; set; } = 3;
    /// <summary>Rule expression producing penalty LOP days from monthly late count (variable: lateCount).</summary>
    public string? LatePenaltyExpression { get; set; } = "lateCount >= 3 ? Floor(lateCount / 3) * 0.5 : 0";
}

[SettingKey("payroll.general")]
public sealed class PayrollSettings
{
    public string WorkingDaysBasis { get; set; } = "calendar"; // calendar | working | fixed30
    public int FixedDaysPerMonth { get; set; } = 30;
    public int PayDay { get; set; } = 28;
    public int RoundingDecimals { get; set; } = 2;
    public bool DeductUnpaidLeave { get; set; } = true;
    public bool DeductAbsences { get; set; } = true;
    public bool IncludeLatePenalties { get; set; } = true;
    public decimal OvertimeHourlyDivisor { get; set; } = 240m; // monthly basic / divisor = hourly rate
    public string OvertimeBaseComponent { get; set; } = "BASIC";
    public string BankFileFormat { get; set; } = "auto"; // auto (the country's usual format) | generic | wps-sif | neft | bacs | nacha | saudi-wps | giro
    public int FinancialYearStartMonth { get; set; } = 1;
}

[SettingKey("assets.general")]
public sealed class AssetSettings
{
    public bool EnforceClearanceBeforeSettlement { get; set; } = true;
    public bool RequireHandoverSignature { get; set; } = true;
    public int WarrantyAlertDays { get; set; } = 30;
    public string TagPattern { get; set; } = "AST-{SEQ:6}";
}

[SettingKey("employees.general")]
public sealed class EmployeeSettings
{
    public int DocumentExpiryAlertDays { get; set; } = 30;
    public List<int> DocumentExpiryReminderDays { get; set; } = [60, 30, 7];
    public int ProbationAlertDays { get; set; } = 14;
    public bool RequireApprovalForProfileChanges { get; set; } = true;
    public bool RequireApprovalForBankChanges { get; set; } = true;
    public bool AutoCreateUserOnHire { get; set; } = true;
    /// <summary>Refuse a hire, transfer or promotion into a position that already has its budgeted headcount.</summary>
    public bool EnforcePositionHeadcount { get; set; }
    public List<string> DefaultOnboardingTasks { get; set; } = ["Sign employment contract", "Collect ID documents", "Create email account", "Assign laptop", "Orientation session"];
    public List<string> DefaultOffboardingTasks { get; set; } = ["Return company assets", "Revoke system access", "Exit interview", "Knowledge handover", "Final settlement"];
}

[SettingKey("localization.general")]
public sealed class LocalizationSettings
{
    public List<string> EnabledLanguages { get; set; } = ["en", "ar"];
    public string DefaultLanguage { get; set; } = "en";
    public string DateFormat { get; set; } = "dd/MM/yyyy";
    public string TimeFormat { get; set; } = "HH:mm";
    public int FirstDayOfWeek { get; set; } = 1;
}

[SettingKey("notifications.general")]
public sealed class NotificationSettings
{
    public bool Email { get; set; } = true;
    public bool Sms { get; set; }
    public bool Push { get; set; } = true;
    public bool WhatsApp { get; set; }
    public bool InApp { get; set; } = true;
    public bool DailyDigest { get; set; }
}

[SettingKey("features.toggles")]
public sealed class FeatureToggleSettings
{
    public Dictionary<string, bool> Toggles { get; set; } = new()
    {
        ["ess.selfServiceProfileEdit"] = true,
        ["attendance.selfie"] = false,
        ["payroll.payslipPassword"] = false,
        ["dashboards.realtime"] = true
    };
}

[SettingKey("privacy.retention")]
public sealed class PrivacySettings
{
    public int TerminatedEmployeeRetentionYears { get; set; } = 7;
    public int AuditLogRetentionDays { get; set; } = 730;
    public int LoginHistoryRetentionDays { get; set; } = 365;
    public string PrivacyPolicyVersion { get; set; } = "1.0";
    public bool RequireConsentOnLogin { get; set; } = true;
}
