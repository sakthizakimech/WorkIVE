using System.Text.Json;
using HCM.Domain.Common;

namespace HCM.Application.Features.Reporting;

public sealed record StandardReport(string Code, LocalizedText Name, string Category, string DatasetCode, ReportSpec Spec, string Description);

/// <summary>Catalog of built-in reports seeded as system <c>ReportDefinition</c>s. Tenants run them as-is or "Save as" to customise.</summary>
public static class StandardReports
{
    private static JsonElement J(object value) => JsonSerializer.SerializeToElement(value);

    /// <summary>Column DSL: "field" or "field:sum" / ":avg" / ":count" / ":countdistinct" / ":min" / ":max".</summary>
    private static IReadOnlyList<ReportColumn> C(string columns) => columns.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(c =>
    {
        var parts = c.Split(':');
        var agg = parts.Length > 1 ? Enum.Parse<Aggregate>(parts[1], true) : Aggregate.None;
        return new ReportColumn(parts[0], null, agg);
    }).ToList();

    private static IReadOnlyList<string> G(string fields) => fields.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    private static ReportFilter F(string field, FilterOp op, object? value = null, object? value2 = null) =>
        new(field, op, value is null ? null : J(value), value2 is null ? null : J(value2));
    private static ReportSort S(string field, bool desc = false) => new(field, desc);
    private static ChartSpec Chart(string type, string x, params string[] y) => new(type, x, y, null);
    private static ReportParameter P(string name, string label, FieldType type, object? def = null) => new(name, label, type, def is null ? null : J(def));

    private static StandardReport R(string code, string en, string ar, string category, string dataset, string description, ReportSpec spec) =>
        new(code, LocalizedText.Of(en, ar), category, dataset, spec, description);

    public static readonly IReadOnlyList<StandardReport> All =
    [
        // ---------------- Workforce (employees) ----------------
        R("emp.directory", "Employee directory", "دليل الموظفين", "Workforce", "employees", "All active employees with job and contact details.",
            new(C("employeeNumber,employeeName,department,jobTitle,manager,workEmail,branch,legalEntity,hireDate"), [F("employmentStatus", FilterOp.Neq, "Terminated")], Sort: [S("employeeName")])),
        R("emp.headcount.department", "Headcount by department", "عدد الموظفين حسب القسم", "Workforce", "employees", "Active headcount per department.",
            new(C("department,headcount:sum"), [F("employmentStatus", FilterOp.Neq, "Terminated")], G("department"), [S("headcount", true)], Chart: Chart("bar", "department", "headcount_sum"))),
        R("emp.headcount.entity", "Headcount by legal entity", "عدد الموظفين حسب الكيان القانوني", "Workforce", "employees", "Active headcount per legal entity and country.",
            new(C("legalEntity,country,headcount:sum"), [F("employmentStatus", FilterOp.Neq, "Terminated")], G("legalEntity,country"), Chart: Chart("bar", "legalEntity", "headcount_sum"))),
        R("emp.headcount.branch", "Headcount by branch", "عدد الموظفين حسب الفرع", "Workforce", "employees", "Active headcount per branch.",
            new(C("branch,headcount:sum"), [F("employmentStatus", FilterOp.Neq, "Terminated")], G("branch"), Chart: Chart("bar", "branch", "headcount_sum"))),
        R("emp.headcount.grade", "Headcount by grade", "عدد الموظفين حسب الدرجة", "Workforce", "employees", "Active headcount per grade.",
            new(C("grade,headcount:sum"), [F("employmentStatus", FilterOp.Neq, "Terminated")], G("grade"), Chart: Chart("bar", "grade", "headcount_sum"))),
        R("emp.gender", "Gender diversity", "التنوع بين الجنسين", "Diversity", "employees", "Gender split by department.",
            new(C("department,gender,headcount:sum"), [F("employmentStatus", FilterOp.Neq, "Terminated")], G("department,gender"), Pivot: new("department", "gender", "headcount", Aggregate.Sum))),
        R("emp.nationality", "Nationality mix", "توزيع الجنسيات", "Diversity", "employees", "Headcount by nationality.",
            new(C("nationality,headcount:sum"), [F("employmentStatus", FilterOp.Neq, "Terminated")], G("nationality"), [S("headcount", true)], Chart: Chart("pie", "nationality", "headcount_sum"))),
        R("emp.age", "Age profile", "الفئات العمرية", "Diversity", "employees", "Headcount by age band.",
            new(C("ageBand,headcount:sum"), [F("employmentStatus", FilterOp.Neq, "Terminated")], G("ageBand"), [S("ageBand")], Chart: Chart("bar", "ageBand", "headcount_sum"))),
        R("emp.tenure", "Tenure distribution", "توزيع مدة الخدمة", "Workforce", "employees", "Headcount by length of service.",
            new(C("tenureBand,headcount:sum"), [F("employmentStatus", FilterOp.Neq, "Terminated")], G("tenureBand"), Chart: Chart("bar", "tenureBand", "headcount_sum"))),
        R("emp.type", "Employment type mix", "أنواع التوظيف", "Workforce", "employees", "Headcount by employment type.",
            new(C("employmentType,headcount:sum"), [F("employmentStatus", FilterOp.Neq, "Terminated")], G("employmentType"), Chart: Chart("donut", "employmentType", "headcount_sum"))),
        R("emp.new.joiners", "New joiners", "الموظفون الجدد", "Movement", "employees", "Employees hired in the selected period.",
            new(C("employeeNumber,employeeName,department,jobTitle,hireDate,legalEntity"), [F("hireDate", FilterOp.Between, "@from", "@to")], Sort: [S("hireDate", true)],
                Parameters: [P("from", "From", FieldType.Date, $"{DateTime.UtcNow.Year}-01-01"), P("to", "To", FieldType.Date, $"{DateTime.UtcNow.Year}-12-31")])),
        R("emp.joiners.trend", "Hiring trend", "اتجاه التوظيف", "Movement", "employees", "Hires per month.",
            new(C("hireMonth,headcount:sum"), [F("hireDate", FilterOp.InLastDays, 365)], G("hireMonth"), [S("hireMonth")], Chart: Chart("line", "hireMonth", "headcount_sum"))),
        R("emp.leavers", "Leavers", "الموظفون المغادرون", "Movement", "employees", "Separated employees with reason.",
            new(C("employeeNumber,employeeName,department,jobTitle,hireDate,lastWorkingDate,terminationType,terminationReason,yearsOfService"), [F("lastWorkingDate", FilterOp.NotNull)], Sort: [S("lastWorkingDate", true)])),
        R("emp.attrition.trend", "Attrition trend", "اتجاه دوران الموظفين", "Movement", "employees", "Leavers per month by separation type.",
            new(C("exitMonth,terminationType,headcount:sum"), [F("lastWorkingDate", FilterOp.InLastDays, 365)], G("exitMonth,terminationType"), [S("exitMonth")], Pivot: new("exitMonth", "terminationType", "headcount", Aggregate.Sum))),
        R("emp.attrition.department", "Attrition by department", "دوران الموظفين حسب القسم", "Movement", "employees", "Leavers per department in the last 12 months.",
            new(C("department,headcount:sum"), [F("lastWorkingDate", FilterOp.InLastDays, 365)], G("department"), [S("headcount", true)], Chart: Chart("bar", "department", "headcount_sum"))),
        R("emp.notice", "Employees serving notice", "الموظفون في فترة الإشعار", "Movement", "employees", "Employees with a future last working date.",
            new(C("employeeNumber,employeeName,department,noticeDate,lastWorkingDate,terminationType"), [F("employmentStatus", FilterOp.Eq, "NoticePeriod")], Sort: [S("lastWorkingDate")])),
        R("emp.probation", "Probation due", "انتهاء فترة التجربة", "Lifecycle", "employees", "Employees whose probation ends in the next 30 days.",
            new(C("employeeNumber,employeeName,department,manager,hireDate,probationEndDate"), [F("probationEndDate", FilterOp.InNextDays, 30), F("confirmationDate", FilterOp.IsNull)], Sort: [S("probationEndDate")])),
        R("emp.anniversaries", "Work anniversaries this month", "ذكرى التوظيف هذا الشهر", "Engagement", "employees", "Employees celebrating a work anniversary this month.",
            new(C("employeeName,department,hireDate,yearsOfService"), [F("employmentStatus", FilterOp.Neq, "Terminated"), F("hireMonth", FilterOp.Contains, $"-{DateTime.UtcNow.Month:00}")], Sort: [S("hireDate")])),
        R("emp.span.of.control", "Span of control", "نطاق الإشراف", "Workforce", "employees", "Direct reports per manager.",
            new(C("manager,headcount:sum"), [F("manager", FilterOp.NotNull), F("employmentStatus", FilterOp.Neq, "Terminated")], G("manager"), [S("headcount", true)])),
        R("emp.no.login", "Employees without login", "موظفون بدون حساب دخول", "Workforce", "employees", "Active employees who do not yet have a user account.",
            new(C("employeeNumber,employeeName,department,workEmail"), [F("hasUser", FilterOp.Eq, false), F("employmentStatus", FilterOp.Neq, "Terminated")])),
        R("emp.salary.department", "Salary cost by department", "تكلفة الرواتب حسب القسم", "Compensation", "employees", "Current monthly gross per department.",
            new(C("department,monthlyGross:sum,monthlyGross:avg,headcount:sum"), [F("employmentStatus", FilterOp.Neq, "Terminated")], G("department"), [S("monthlyGross", true)])),
        R("emp.salary.grade", "Salary by grade", "الرواتب حسب الدرجة", "Compensation", "employees", "Min, average and max monthly gross per grade.",
            new(C("grade,monthlyGross:min,monthlyGross:avg,monthlyGross:max,headcount:sum"), [F("employmentStatus", FilterOp.Neq, "Terminated")], G("grade"))),
        R("emp.salary.register", "Salary register", "سجل الرواتب", "Compensation", "employees", "Current monthly gross of every active employee.",
            new(C("employeeNumber,employeeName,department,grade,jobTitle,monthlyGross"), [F("employmentStatus", FilterOp.Neq, "Terminated")], Sort: [S("employeeName")])),

        // ---------------- Lifecycle history ----------------
        R("job.changes", "Transfers & promotions", "التنقلات والترقيات", "Lifecycle", "job_history", "Job changes in the selected year.",
            new(C("employeeName,changeReason,assignmentTitle,assignmentDepartment,effectiveFrom"), [F("changeReason", FilterOp.In, new[] { "Transfer", "Promotion", "Demotion" }), F("changeYear", FilterOp.Eq, "@year")],
                Sort: [S("effectiveFrom", true)], Parameters: [P("year", "Year", FieldType.Number, DateTime.UtcNow.Year)])),
        R("job.promotions.department", "Promotions by department", "الترقيات حسب القسم", "Lifecycle", "job_history", "Promotion count per department per year.",
            new(C("department,changeYear,changes:sum"), [F("changeReason", FilterOp.Eq, "Promotion")], G("department,changeYear"), Pivot: new("department", "changeYear", "changes", Aggregate.Sum))),
        R("salary.changes", "Salary revisions", "تعديلات الرواتب", "Compensation", "salary_history", "Salary changes with reason and amount.",
            new(C("employeeName,department,effectiveFrom,reason,currency,gross"), [F("effectiveFrom", FilterOp.InLastDays, 365)], Sort: [S("effectiveFrom", true)])),
        R("contracts.expiring", "Contracts expiring", "العقود المنتهية", "Compliance", "contracts", "Fixed-term contracts ending in the next 90 days.",
            new(C("employeeName,department,contractNumber,contractType,effectiveFrom,effectiveTo,daysToEnd"), [F("effectiveTo", FilterOp.InNextDays, 90)], Sort: [S("effectiveTo")])),
        R("contracts.type", "Contracts by type", "العقود حسب النوع", "Compliance", "contracts", "Count of current contracts by type and entity.",
            new(C("legalEntity,contractType,employeeNumber:count"), [F("effectiveTo", FilterOp.IsNull)], G("legalEntity,contractType"))),
        R("docs.expiring", "Documents expiring", "المستندات المنتهية", "Compliance", "documents", "Passports, visas, IDs expiring in the next 60 days.",
            new(C("employeeName,department,documentType,documentNumber,expiryDate,daysToExpiry"), [F("expiryDate", FilterOp.InNextDays, 60)], Sort: [S("expiryDate")])),
        R("docs.expired", "Expired documents", "المستندات منتهية الصلاحية", "Compliance", "documents", "Documents already past expiry for active employees.",
            new(C("employeeName,department,documentType,expiryDate"), [F("expiryStatus", FilterOp.Eq, "Expired"), F("employmentStatus", FilterOp.Neq, "Terminated")], Sort: [S("expiryDate")])),
        R("docs.status", "Document compliance summary", "ملخص امتثال المستندات", "Compliance", "documents", "Documents by type and expiry status.",
            new(C("documentType,expiryStatus,documentType:count"), null, G("documentType,expiryStatus"), Pivot: new("documentType", "expiryStatus", "documentType", Aggregate.Sum))),
        R("dependents.list", "Dependents & insurance", "المعالون والتأمين", "Benefits", "dependents", "Dependents with insurance status.",
            new(C("employeeName,dependentName,relation,dependentAge,isInsured"), Sort: [S("employeeName")])),
        R("dependents.summary", "Insured dependents by entity", "المعالون المؤمن عليهم", "Benefits", "dependents", "Insured dependent count per legal entity and relation.",
            new(C("legalEntity,relation,dependents:sum"), [F("isInsured", FilterOp.Eq, true)], G("legalEntity,relation"))),

        // ---------------- Leave ----------------
        R("leave.requests", "Leave requests", "طلبات الإجازة", "Leave", "leave_requests", "All leave requests in the selected period.",
            new(C("employeeName,department,leaveType,startDate,endDate,days,status,submittedAt"), [F("startDate", FilterOp.Between, "@from", "@to")], Sort: [S("startDate", true)],
                Parameters: [P("from", "From", FieldType.Date, $"{DateTime.UtcNow.Year}-01-01"), P("to", "To", FieldType.Date, $"{DateTime.UtcNow.Year}-12-31")])),
        R("leave.by.type", "Leave taken by type", "الإجازات حسب النوع", "Leave", "leave_requests", "Approved leave days per type this year.",
            new(C("leaveType,days:sum,requests:sum"), [F("status", FilterOp.Eq, "Approved"), F("year", FilterOp.Eq, DateTime.UtcNow.Year)], G("leaveType"), [S("days", true)], Chart: Chart("pie", "leaveType", "days_sum"))),
        R("leave.by.department", "Leave days by department", "أيام الإجازة حسب القسم", "Leave", "leave_requests", "Approved leave days per department and type.",
            new(C("department,leaveType,days:sum"), [F("status", FilterOp.Eq, "Approved"), F("year", FilterOp.Eq, DateTime.UtcNow.Year)], G("department,leaveType"), Pivot: new("department", "leaveType", "days", Aggregate.Sum))),
        R("leave.trend", "Monthly leave trend", "اتجاه الإجازات الشهري", "Leave", "leave_requests", "Approved leave days per month.",
            new(C("month,days:sum"), [F("status", FilterOp.Eq, "Approved"), F("startDate", FilterOp.InLastDays, 365)], G("month"), [S("month")], Chart: Chart("line", "month", "days_sum"))),
        R("leave.pending", "Pending leave approvals", "إجازات بانتظار الموافقة", "Leave", "leave_requests", "Requests awaiting a decision.",
            new(C("employeeName,department,manager,leaveType,startDate,days,submittedAt"), [F("status", FilterOp.In, new[] { "Submitted", "InProgress" })], Sort: [S("submittedAt")])),
        R("leave.unpaid", "Unpaid leave", "الإجازات غير المدفوعة", "Leave", "leave_requests", "Approved unpaid leave impacting payroll.",
            new(C("employeeName,department,leaveType,startDate,endDate,days"), [F("isPaid", FilterOp.Eq, false), F("status", FilterOp.Eq, "Approved")], Sort: [S("startDate", true)])),
        R("leave.sick.frequency", "Sick leave frequency", "تكرار الإجازات المرضية", "Leave", "leave_requests", "Employees with the most sick-leave occurrences (Bradford indicator input).",
            new(C("employeeName,department,requests:sum,days:sum"), [F("leaveType", FilterOp.Contains, "Sick"), F("status", FilterOp.Eq, "Approved"), F("startDate", FilterOp.InLastDays, 365)],
                G("employeeName,department"), [S("requests", true)], Calculated: [new("bradford", "Bradford factor", "requests_sum * requests_sum * days_sum")])),
        R("leave.approval.time", "Leave approval turnaround", "زمن اعتماد الإجازات", "Leave", "leave_requests", "Average hours to decide per department.",
            new(C("department,approvalHours:avg,requests:sum"), [F("decidedAt", FilterOp.NotNull)], G("department"))),
        R("leave.balances", "Leave balances", "أرصدة الإجازات", "Leave", "leave_ledger", "Current-year balance per employee and leave type.",
            new(C("employeeName,department,leaveType,credit:sum,debit:sum,amount:sum"), [F("year", FilterOp.Eq, "@year")], G("employeeName,department,leaveType"), [S("employeeName")],
                Parameters: [P("year", "Year", FieldType.Number, DateTime.UtcNow.Year)])),
        R("leave.liability", "Leave liability (days)", "التزام الإجازات (أيام)", "Leave", "leave_ledger", "Outstanding leave days per legal entity and type.",
            new(C("legalEntity,leaveType,amount:sum"), [F("year", FilterOp.Eq, DateTime.UtcNow.Year)], G("legalEntity,leaveType"), Pivot: new("legalEntity", "leaveType", "amount", Aggregate.Sum))),
        R("leave.ledger", "Leave ledger detail", "تفاصيل سجل الإجازات", "Leave", "leave_ledger", "All ledger movements for audit.",
            new(C("employeeName,leaveType,entryDate,entryType,amount,description"), [F("year", FilterOp.Eq, DateTime.UtcNow.Year)], Sort: [S("entryDate", true)])),
        R("leave.carryforward.expiry", "Carry-forward expiring", "الرصيد المرحل المنتهي", "Leave", "leave_ledger", "Carried-forward days expiring in the next 60 days.",
            new(C("employeeName,leaveType,amount,expiresOn"), [F("entryType", FilterOp.Eq, "CarryForward"), F("expiresOn", FilterOp.InNextDays, 60)], Sort: [S("expiresOn")])),

        // ---------------- Attendance ----------------
        R("att.daily", "Daily attendance", "الحضور اليومي", "Attendance", "attendance", "Attendance status for a selected day.",
            new(C("employeeName,department,shift,status,firstIn,lastOut,workedHours,lateMinutes"), [F("workDate", FilterOp.Eq, "@date")], Sort: [S("employeeName")],
                Parameters: [P("date", "Date", FieldType.Date, DateTime.UtcNow.ToString("yyyy-MM-dd"))])),
        R("att.monthly.summary", "Monthly attendance summary", "ملخص الحضور الشهري", "Attendance", "attendance", "Present, absent, late days and hours per employee.",
            new(C("employeeName,department,presentCount:sum,absentCount:sum,lateCount:sum,workedHours:sum,overtimeHours:sum"), [F("month", FilterOp.Eq, "@month")], G("employeeName,department"), [S("employeeName")],
                Parameters: [P("month", "Month (yyyy-MM)", FieldType.String, DateTime.UtcNow.ToString("yyyy-MM"))])),
        R("att.late", "Late arrivals", "التأخر في الحضور", "Attendance", "attendance", "Late arrivals in the last 30 days.",
            new(C("employeeName,department,workDate,shift,lateMinutes"), [F("isLate", FilterOp.Eq, true), F("workDate", FilterOp.InLastDays, 30)], Sort: [S("lateMinutes", true)])),
        R("att.late.ranking", "Lateness ranking", "ترتيب التأخير", "Attendance", "attendance", "Employees with most late days in the last 90 days.",
            new(C("employeeName,department,lateCount:sum,lateMinutes:sum"), [F("workDate", FilterOp.InLastDays, 90)], G("employeeName,department"), [S("lateCount", true)], Limit: 100)),
        R("att.absent", "Absenteeism", "الغياب", "Attendance", "attendance", "Unexplained absences in the last 30 days.",
            new(C("employeeName,department,workDate,weekday"), [F("status", FilterOp.Eq, "Absent"), F("workDate", FilterOp.InLastDays, 30)], Sort: [S("workDate", true)])),
        R("att.absent.department", "Absence rate by department", "معدل الغياب حسب القسم", "Attendance", "attendance", "Absent vs scheduled days per department this month.",
            new(C("department,absentCount:sum,days:sum"), [F("workDate", FilterOp.ThisMonth)], G("department"), Calculated: [new("absenceRate", "Absence rate %", "if(days_sum = 0, 0, absentCount_sum * 100.0 / days_sum)")])),
        R("att.overtime", "Overtime report", "تقرير العمل الإضافي", "Attendance", "attendance", "Worked vs approved overtime per employee this month.",
            new(C("employeeName,department,overtimeHours:sum,approvedOvertimeHours:sum"), [F("workDate", FilterOp.ThisMonth), F("overtimeHours", FilterOp.Gt, 0)], G("employeeName,department"), [S("overtimeHours", true)])),
        R("att.overtime.department", "Overtime by department", "العمل الإضافي حسب القسم", "Attendance", "attendance", "Approved overtime hours per department per month.",
            new(C("department,month,approvedOvertimeHours:sum"), [F("workDate", FilterOp.InLastDays, 180)], G("department,month"), Pivot: new("department", "month", "approvedOvertimeHours", Aggregate.Sum))),
        R("att.geofence", "Geofence violations", "مخالفات النطاق الجغرافي", "Attendance", "attendance", "Punches outside permitted locations.",
            new(C("employeeName,department,branch,workDate,firstIn"), [F("geofenceViolation", FilterOp.Eq, true), F("workDate", FilterOp.InLastDays, 30)], Sort: [S("workDate", true)])),
        R("att.weekday.pattern", "Absence by weekday", "الغياب حسب اليوم", "Attendance", "attendance", "Absences per weekday (pattern detection).",
            new(C("weekday,absentCount:sum"), [F("workDate", FilterOp.InLastDays, 180)], G("weekday"), Chart: Chart("bar", "weekday", "absentCount_sum"))),
        R("att.regularizations", "Regularization requests", "طلبات تسوية الحضور", "Attendance", "regularizations", "Attendance corrections and their status.",
            new(C("employeeName,department,workDate,status,reason"), [F("workDate", FilterOp.InLastDays, 60)], Sort: [S("workDate", true)])),

        // ---------------- Payroll ----------------
        R("pay.register", "Payroll register", "سجل الرواتب الشهري", "Payroll", "payslips", "Gross, deductions and net per employee for a period.",
            new(C("employeeNumber,employeeName,department,paidDays,lopDays,gross,deductions,net,currency"), [F("year", FilterOp.Eq, "@year"), F("month", FilterOp.Eq, "@month")], Sort: [S("employeeNumber")],
                Parameters: [P("year", "Year", FieldType.Number, DateTime.UtcNow.Year), P("month", "Month", FieldType.Number, DateTime.UtcNow.Month)])),
        R("pay.cost.trend", "Payroll cost trend", "اتجاه تكلفة الرواتب", "Payroll", "payslips", "Monthly gross, net and employer cost.",
            new(C("period,gross:sum,net:sum,employerCost:sum"), [F("runStatus", FilterOp.In, new[] { "Locked", "Published" })], G("period"), [S("period")], Chart: Chart("line", "period", "gross_sum", "net_sum", "employerCost_sum"))),
        R("pay.cost.department", "Payroll cost by department", "تكلفة الرواتب حسب القسم", "Payroll", "payslips", "Employer cost per department for the year.",
            new(C("department,employerCost:sum,payslips:sum"), [F("year", FilterOp.Eq, DateTime.UtcNow.Year), F("runStatus", FilterOp.In, new[] { "Locked", "Published" })], G("department"), [S("employerCost", true)])),
        R("pay.cost.entity", "Payroll cost by entity", "تكلفة الرواتب حسب الكيان", "Payroll", "payslips", "Employer cost per legal entity and currency per month.",
            new(C("legalEntity,currency,period,employerCost:sum"), [F("year", FilterOp.Eq, DateTime.UtcNow.Year)], G("legalEntity,currency,period"), [S("period")])),
        R("pay.components", "Component summary", "ملخص مكونات الراتب", "Payroll", "payroll_lines", "Totals per pay component for a period.",
            new(C("componentType,componentCode,componentName,amount:sum,employeeNumber:countdistinct"), [F("year", FilterOp.Eq, "@year"), F("month", FilterOp.Eq, "@month")],
                G("componentType,componentCode,componentName"), [S("componentType")], Parameters: [P("year", "Year", FieldType.Number, DateTime.UtcNow.Year), P("month", "Month", FieldType.Number, DateTime.UtcNow.Month)])),
        R("pay.statutory", "Statutory contributions", "الاشتراكات القانونية", "Payroll", "payroll_lines", "Pension/PF/ESI/GPSSA/TDS per month.",
            new(C("period,componentCode,amount:sum"), [F("componentCode", FilterOp.In, new[] { "PF_EE", "PF_ER", "ESI_EE", "ESI_ER", "PT", "TDS", "GPSSA_EE", "GPSSA_ER" })], G("period,componentCode"),
                Pivot: new("period", "componentCode", "amount", Aggregate.Sum))),
        R("pay.overtime.cost", "Overtime cost", "تكلفة العمل الإضافي", "Payroll", "payroll_lines", "Overtime pay per department per month.",
            new(C("department,period,amount:sum"), [F("componentCode", FilterOp.Eq, "OT")], G("department,period"), Pivot: new("department", "period", "amount", Aggregate.Sum))),
        R("pay.ytd", "Year-to-date earnings", "الدخل منذ بداية السنة", "Payroll", "payslips", "YTD gross, deductions and net per employee.",
            new(C("employeeNumber,employeeName,gross:sum,deductions:sum,net:sum"), [F("year", FilterOp.Eq, "@year"), F("runStatus", FilterOp.In, new[] { "Locked", "Published" })], G("employeeNumber,employeeName"),
                [S("employeeName")], Parameters: [P("year", "Year", FieldType.Number, DateTime.UtcNow.Year)])),
        R("pay.lop", "Loss of pay", "الخصم بسبب الغياب", "Payroll", "payslips", "Employees with LOP days in the period.",
            new(C("employeeName,department,period,lopDays,paidDays"), [F("lopDays", FilterOp.Gt, 0), F("year", FilterOp.Eq, DateTime.UtcNow.Year)], Sort: [S("lopDays", true)])),
        R("pay.held", "Held payslips", "قسائم الرواتب المعلقة", "Payroll", "payslips", "Payslips on hold.",
            new(C("employeeName,department,period,net"), [F("onHold", FilterOp.Eq, true)], Sort: [S("period", true)])),
        R("pay.bank.summary", "Salary transfer by bank", "تحويلات الرواتب حسب البنك", "Payroll", "payslips", "Net pay per bank for a period.",
            new(C("bankName,net:sum,payslips:sum"), [F("year", FilterOp.Eq, "@year"), F("month", FilterOp.Eq, "@month"), F("onHold", FilterOp.Eq, false)], G("bankName"),
                Parameters: [P("year", "Year", FieldType.Number, DateTime.UtcNow.Year), P("month", "Month", FieldType.Number, DateTime.UtcNow.Month)])),
        R("pay.loans", "Loans outstanding", "القروض القائمة", "Payroll", "loans", "Active loans with balance.",
            new(C("employeeName,department,loanType,principal,installmentAmount,repaid,outstanding,currency"), [F("loanStatus", FilterOp.Eq, "Active")], Sort: [S("outstanding", true)])),
        R("pay.loans.summary", "Loan book summary", "ملخص محفظة القروض", "Payroll", "loans", "Principal and outstanding per loan type.",
            new(C("loanType,loanStatus,principal:sum,outstanding:sum"), null, G("loanType,loanStatus"))),

        // ---------------- Assets ----------------
        R("asset.register", "Asset register", "سجل الأصول", "Assets", "assets", "All assets with status and holder.",
            new(C("tag,assetName,category,status,condition,serialNumber,assignedTo,branch,purchaseDate,purchaseCost"), [F("status", FilterOp.Neq, "Disposed")], Sort: [S("tag")])),
        R("asset.by.category", "Assets by category & status", "الأصول حسب الفئة والحالة", "Assets", "assets", "Count per category and status.",
            new(C("category,status,assets:sum"), [F("status", FilterOp.Neq, "Disposed")], G("category,status"), Pivot: new("category", "status", "assets", Aggregate.Sum))),
        R("asset.value", "Asset value by category", "قيمة الأصول حسب الفئة", "Assets", "assets", "Purchase value per category and currency.",
            new(C("category,currency,purchaseCost:sum,assets:sum"), [F("status", FilterOp.Neq, "Disposed")], G("category,currency"))),
        R("asset.warranty", "Warranty expiring", "انتهاء الضمان", "Assets", "assets", "Assets whose warranty ends in the next 60 days.",
            new(C("tag,assetName,category,vendor,warrantyExpiry,daysToWarrantyExpiry,assignedTo"), [F("warrantyExpiry", FilterOp.InNextDays, 60)], Sort: [S("warrantyExpiry")])),
        R("asset.maintenance.due", "Maintenance due", "الصيانة المستحقة", "Assets", "assets", "Assets due for maintenance in the next 30 days.",
            new(C("tag,assetName,category,nextMaintenanceDue,assignedTo,branch"), [F("nextMaintenanceDue", FilterOp.InNextDays, 30)], Sort: [S("nextMaintenanceDue")])),
        R("asset.holdings", "Assets held by employees", "الأصول لدى الموظفين", "Assets", "asset_assignments", "Open assignments per employee.",
            new(C("employeeName,department,tag,assetName,category,assignedOn,expectedReturnOn,daysHeld"), [F("isOpen", FilterOp.Eq, true)], Sort: [S("employeeName")])),
        R("asset.overdue", "Overdue asset returns", "الأصول المتأخر إرجاعها", "Assets", "asset_assignments", "Assignments past their expected return date.",
            new(C("employeeName,department,tag,assetName,expectedReturnOn"), [F("isOverdue", FilterOp.Eq, true)], Sort: [S("expectedReturnOn")])),
        R("asset.leaver.clearance", "Leaver asset clearance", "تسوية أصول المغادرين", "Assets", "asset_assignments", "Assets still held by employees serving notice or separated.",
            new(C("employeeName,department,employmentStatus,tag,assetName,assignedOn"), [F("isOpen", FilterOp.Eq, true), F("employmentStatus", FilterOp.In, new[] { "NoticePeriod", "Terminated" })])),

        // ---------------- Workflow & security ----------------
        R("wf.pending", "Pending approvals", "الموافقات المعلقة", "Workflow", "workflow_tasks", "Open approval tasks by approver.",
            new(C("assignee,subjectType,title,stepName,submittedAt,dueAt,slaBreached"), [F("taskStatus", FilterOp.Eq, "Pending")], Sort: [S("submittedAt")])),
        R("wf.sla", "SLA compliance", "الالتزام باتفاقية مستوى الخدمة", "Workflow", "workflow_tasks", "Tasks and SLA breaches per request type.",
            new(C("subjectType,tasks:sum,slaBreached:sum,turnaroundHours:avg"), [F("submittedAt", FilterOp.InLastDays, 90)], G("subjectType"),
                Calculated: [new("breachRate", "Breach rate %", "if(tasks_sum = 0, 0, slaBreached_sum * 100.0 / tasks_sum)")])),
        R("wf.approver.load", "Approver workload", "عبء المعتمدين", "Workflow", "workflow_tasks", "Tasks handled and average turnaround per approver.",
            new(C("assignee,tasks:sum,turnaroundHours:avg"), [F("submittedAt", FilterOp.InLastDays, 90)], G("assignee"), [S("tasks", true)])),
        R("wf.volume", "Request volume trend", "حجم الطلبات", "Workflow", "workflow_tasks", "Requests submitted per month and type.",
            new(C("month,subjectType,tasks:sum"), [F("submittedAt", FilterOp.InLastDays, 365)], G("month,subjectType"), Pivot: new("month", "subjectType", "tasks", Aggregate.Sum))),
        R("sec.logins", "Login activity", "نشاط تسجيل الدخول", "Security", "login_history", "Logins per day, success vs failure.",
            new(C("day,succeeded,logins:sum"), [F("at", FilterOp.InLastDays, 30)], G("day,succeeded"), Pivot: new("day", "succeeded", "logins", Aggregate.Sum))),
        R("sec.failed.logins", "Failed logins", "محاولات الدخول الفاشلة", "Security", "login_history", "Failed login attempts with IP.",
            new(C("userName,at,ipAddress,failureReason"), [F("succeeded", FilterOp.Eq, false), F("at", FilterOp.InLastDays, 30)], Sort: [S("at", true)])),
        R("sec.audit", "Audit trail", "سجل التدقيق", "Security", "audit_logs", "Data changes by user and entity.",
            new(C("at,userName,entityType,entityId,action,ipAddress"), [F("at", FilterOp.InLastDays, 30)], Sort: [S("at", true)])),
        R("sec.audit.summary", "Changes by entity", "التغييرات حسب الكيان", "Security", "audit_logs", "Change counts per entity type and action.",
            new(C("entityType,action,changes:sum"), [F("at", FilterOp.InLastDays, 30)], G("entityType,action"), Pivot: new("entityType", "action", "changes", Aggregate.Sum))),
    ];
}
