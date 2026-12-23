using HCM.Application.Features.Assets;
using HCM.Application.Features.Attendance;
using HCM.Application.Features.Configuration;
using HCM.Application.Features.Dashboards;
using HCM.Application.Features.Employees;
using HCM.Application.Features.Files;
using HCM.Application.Features.Integration;
using HCM.Application.Features.Leave;
using HCM.Application.Features.Notifications;
using HCM.Application.Features.Organization;
using HCM.Application.Features.Payroll;
using HCM.Application.Features.Platform;
using HCM.Application.Features.Privacy;
using HCM.Application.Features.Reporting;
using HCM.Application.Features.Requests;
using HCM.Application.Features.Security;
using HCM.Application.Features.Tenancy;
using HCM.Application.Features.Workflow;

namespace HCM.API.Endpoints;

/// <summary>REST surface of the platform (all under /api/v1). Each line binds one route to one application request.</summary>
public static class Routes
{
    public static void MapApi(this IEndpointRouteBuilder root)
    {
        var api = root.MapGroup("/api/v1").RequireAuthorization();
        api.MapAuth();
        Me(api.MapGroup("/me").WithTags("Self-service"));
        Employees(api.MapGroup("/employees").WithTags("Employees"));
        Organization(api.MapGroup("/organization").WithTags("Organization"));
        Leave(api.MapGroup("/leave").WithTags("Leave"));
        Attendance(api.MapGroup("/attendance").WithTags("Attendance"));
        Payroll(api.MapGroup("/payroll").WithTags("Payroll"));
        Assets(api.MapGroup("/assets").WithTags("Assets"));
        Workflow(api.MapGroup("/workflow").WithTags("Workflow"));
        Requests(api.MapGroup("/services").WithTags("Service desk"));
        Reports(api.MapGroup("/reports").WithTags("Reports"));
        Dashboards(api.MapGroup("/dashboards").WithTags("Dashboards"));
        Notifications(api.MapGroup("/notifications").WithTags("Notifications"));
        Files(api.MapGroup("/files").WithTags("Files"));
        Configuration(api.MapGroup("/config").WithTags("Configuration"));
        Security(api.MapGroup("/security").WithTags("Security"));
        Tenant(api.MapGroup("/tenant").WithTags("Tenant"));
        Privacy(api.MapGroup("/privacy").WithTags("Privacy"));
        Integrations(api.MapGroup("/integrations").WithTags("Integrations"));
        Platform(api.MapGroup("/platform").WithTags("Platform"));
        Public(api.MapGroup("/public").WithTags("Public"));
    }

    private static void Me(RouteGroupBuilder g)
    {
        g.Get<GetMeQuery>("/");
        g.Get<ListMyCompaniesQuery>("/companies");
        g.Get<GetMyAttendanceQuery>("/attendance");
        g.Get<GetTodayStatusQuery>("/attendance/today");
        g.Post<PunchCommand>("/attendance/punch");
        g.Post<SyncOfflinePunchesCommand>("/attendance/punch/sync");
        g.Post<RequestRegularizationCommand>("/attendance/regularizations");
        g.Get<GetMyRosterQuery>("/roster");
        g.Get<ListSwapColleaguesQuery>("/roster/colleagues");
        g.Get<ListMySwapsQuery>("/roster/swaps");
        g.Post<RequestSwapCommand>("/roster/swaps");
        g.Post<AnswerSwapCommand>("/roster/swaps/{swapId:guid}/answer");
        g.Post<CancelSwapCommand>("/roster/swaps/{swapId:guid}/cancel");
        g.Get<GetMyTimesheetQuery>("/timesheets/{weekStart}");
        g.Put<SaveTimesheetCommand>("/timesheets/{weekStart}");
        g.Get<GetMyLeaveRequestsQuery>("/leave");
        g.Get<GetMyHolidaysQuery>("/holidays/{year:int}");
        g.Get<GetMyPayslipsQuery>("/payslips");
        g.Get<GetMyLoansQuery>("/loans");
        g.Get<GetMyTaxProfileQuery>("/tax-profile");
        g.Get<GetMyYearEndStatementsQuery>("/year-end");
        g.Get<GetMyYearEndStatementPdfQuery>("/year-end/{taxYear:int}/pdf");
        g.Put<SaveMyTaxProfileCommand>("/tax-profile");
        g.Get<GetMyAssetsQuery>("/assets");
        g.Get<GetMyRequestsQuery>("/requests");
        g.Get<GetMyLoginHistoryQuery>("/login-history");
        g.Get<GetMyConsentStatusQuery>("/consents");
        g.Post<GrantConsentCommand>("/consents/{purpose}");
        g.Delete<WithdrawConsentCommand>("/consents/{purpose}");
        g.Get<GetMyExportJobsQuery>("/exports");
        g.Get<ListMyDelegationsQuery>("/delegations");
        g.Post<CreateDelegationCommand>("/delegations");
        g.Delete<RevokeDelegationCommand>("/delegations/{id:guid}");
    }

    private static void Employees(RouteGroupBuilder g)
    {
        g.Get<ListEmployeesQuery>("/");
        g.Get<ListEmployeesCursorQuery>("/feed");
        g.Get<SearchEmployeesQuery>("/search");
        g.Get<GetExpiringDocumentsQuery>("/documents/expiring");
        g.Post<HireEmployeeCommand>("/");
        g.Get<GetEmployeeQuery>("/{id:guid}");
        g.Delete<DeleteEmployeeCommand>("/{employeeId:guid}");
        g.Put<UpdatePersonalInfoCommand>("/{employeeId:guid}/personal");
        g.Put<SetEmployeePhotoCommand>("/{employeeId:guid}/photo");
        g.Post<ChangeJobCommand>("/{employeeId:guid}/job");
        g.Post<ApplyScheduledJobChangesCommand>("/scheduled-job-changes/apply");
        g.Post<RevokeLeaverAccessCommand>("/leavers/revoke-access");
        g.Put<CorrectEmployeeDimensionsCommand>("/{employeeId:guid}/dimensions");
        g.Post<ChangeSalaryCommand>("/{employeeId:guid}/salary");
        g.Post<AddContractCommand>("/{employeeId:guid}/contracts");
        g.Post<AddDependentCommand>("/{employeeId:guid}/dependents");
        g.Delete<RemoveDependentCommand>("/{employeeId:guid}/dependents/{dependentId:guid}");
        g.Post<SaveEmployeeDocumentCommand>("/{employeeId:guid}/documents");
        g.Delete<RemoveEmployeeDocumentCommand>("/{employeeId:guid}/documents/{documentId:guid}");
        g.Post<AddBankAccountCommand>("/{employeeId:guid}/bank-accounts");
        g.Post<ManageBankAccountCommand>("/{employeeId:guid}/bank-accounts/{accountId:guid}");
        g.Post<ProbationDecisionCommand>("/{employeeId:guid}/probation");
        g.Post<InitiateSeparationCommand>("/{employeeId:guid}/separation");
        g.Post<TransferToCompanyCommand>("/{employeeId:guid}/company-transfer");
        g.Get<ListCompanyTransfersQuery>("/{employeeId:guid}/company-transfers");
        g.Get<ListSecondaryAssignmentsQuery>("/secondary-assignments");
        g.Get<GetFteByCompanyQuery>("/fte-by-company");
        g.Post<AddSecondaryAssignmentCommand>("/{employeeId:guid}/secondary-assignments");
        g.Put<UpdateSecondaryAssignmentCommand>("/{employeeId:guid}/secondary-assignments/{assignmentId:guid}");
        g.Post<EndSecondaryAssignmentCommand>("/{employeeId:guid}/secondary-assignments/{assignmentId:guid}/end");
        g.Delete<DeleteSecondaryAssignmentCommand>("/{employeeId:guid}/secondary-assignments/{assignmentId:guid}");
        g.Post<RehireEmployeeCommand>("/{employeeId:guid}/rehire");
        g.Delete<WithdrawSeparationCommand>("/{employeeId:guid}/separation");
        g.Post<CompleteSeparationCommand>("/{employeeId:guid}/separation/complete");
        g.Get<EstimateEndOfServiceQuery>("/{employeeId:guid}/end-of-service");
        g.Post<AddChecklistItemCommand>("/{employeeId:guid}/checklist");
        g.Put<CompleteChecklistItemCommand>("/{employeeId:guid}/checklist/{itemId:guid}");
    }

    private static void Organization(RouteGroupBuilder g)
    {
        g.Get<ListLegalEntitiesQuery>("/legal-entities");
        g.Post<SaveLegalEntityCommand>("/legal-entities");
        g.Get<ListBranchesQuery>("/branches");
        g.Post<SaveBranchCommand>("/branches");
        g.Get<ListDepartmentsQuery>("/departments");
        g.Post<SaveDepartmentCommand>("/departments");
        g.Get<ListTeamsQuery>("/teams");
        g.Post<SaveTeamCommand>("/teams");
        g.Get<ListCostCentersQuery>("/cost-centers");
        g.Post<SaveCostCenterCommand>("/cost-centers");
        g.Get<ListGradesQuery>("/grades");
        g.Post<SaveGradeCommand>("/grades");
        g.Get<ListPositionsQuery>("/positions");
        g.Post<SavePositionCommand>("/positions");
        g.Get<ListDimensionsQuery>("/dimensions");
        g.Post<SaveDimensionCommand>("/dimensions");
        g.Get<ListDimensionValuesQuery>("/dimensions/values");
        g.Post<SaveDimensionValueCommand>("/dimensions/values");
        g.Get<ListRegionsQuery>("/regions");
        g.Post<SaveRegionCommand>("/regions");
        g.Delete<DeleteDimensionItemCommand>("/dimension-items/{type}/{id:guid}");
        g.Delete<DeleteOrgUnitCommand>("/{type}/{id:guid}");
        g.Get<GetOrgChartQuery>("/chart");
        g.Get<ListCountriesQuery>("/countries");
        g.Post<SaveCountryCommand>("/countries");
        g.Get<ListCustomFieldsQuery>("/custom-fields/{entityType}");
        g.Post<SaveCustomFieldCommand>("/custom-fields");
        g.Delete<DeleteCustomFieldCommand>("/custom-fields/{id:guid}");
    }

    private static void Leave(RouteGroupBuilder g)
    {
        g.Get<ListLeaveTypesQuery>("/types");
        g.Post<SaveLeaveTypeCommand>("/types");
        g.Get<ListLeavePoliciesQuery>("/policies");
        g.Post<SaveLeavePolicyCommand>("/policies");
        g.Get<ListHolidayCalendarsQuery>("/holiday-calendars");
        g.Post<SaveHolidayCalendarCommand>("/holiday-calendars");
        g.Get<ListLeaveRequestsQuery>("/requests");
        g.Post<ApplyLeaveCommand>("/requests");
        g.Get<PreviewLeaveDaysQuery>("/requests/preview");
        g.Get<GetLeaveRequestQuery>("/requests/{id:guid}");
        g.Post<CancelLeaveCommand>("/requests/{leaveRequestId:guid}/cancel");
        g.Get<GetTeamCalendarQuery>("/calendar");
        g.Get<GetLeaveBalancesQuery>("/balances");
        g.Get<GetLeaveLedgerQuery>("/ledger");
        g.Post<AdjustLeaveBalanceCommand>("/balances/adjust");
        g.Post<EncashLeaveCommand>("/encashments");
        g.Post<RunLeaveAccrualCommand>("/jobs/accrual");
        g.Post<RunYearEndCarryForwardCommand>("/jobs/carry-forward");
        g.Post<ExpireCarryForwardCommand>("/jobs/carry-forward-expiry");
    }

    private static void Attendance(RouteGroupBuilder g)
    {
        g.Get<GetAttendanceRegisterQuery>("/register");
        g.Get<GetAttendanceSummaryQuery>("/summary");
        g.Get<GetDailyAttendanceSummaryQuery>("/day-summary");
        g.Put<EditAttendanceCommand>("/records");
        g.Post<ApproveOvertimeCommand>("/records/{recordId:guid}/overtime");
        g.Post<ProcessDailyAttendanceCommand>("/process");
        g.Get<ListShiftsQuery>("/shifts");
        g.Post<SaveShiftCommand>("/shifts");
        g.Get<ListOvertimeRulesQuery>("/overtime-rules");
        g.Post<SaveOvertimeRuleCommand>("/overtime-rules");
        g.Get<GetRosterQuery>("/roster");
        g.Post<AssignRosterCommand>("/roster");
        g.Get<GetRosterBoardQuery>("/roster/board");
        g.Post<SetRosterDaysCommand>("/roster/days");
        g.Post<ApplyRosterPatternCommand>("/roster/pattern");
        g.Post<CopyRosterCommand>("/roster/copy");
        g.Post<PublishRosterCommand>("/roster/publish");
        g.Post<DiscardRosterDraftsCommand>("/roster/discard");
        g.Get<ExportRosterQuery>("/roster/export");
        g.Post<ImportRosterCommand>("/roster/import");
        g.Get<ListSwapsToApproveQuery>("/roster/swaps");
        g.Post<DecideSwapCommand>("/roster/swaps/{swapId:guid}/decision");
        g.Get<ListRosterPatternsQuery>("/roster-patterns");
        g.Post<SaveRosterPatternCommand>("/roster-patterns");
        g.Get<ListRosterTemplatesQuery>("/roster-templates");
        g.Post<InstallRosterTemplateCommand>("/roster-templates/{code}");
        g.Get<ListDutyPostsQuery>("/duty-posts");
        g.Post<SaveDutyPostCommand>("/duty-posts");
        g.Get<ListStaffingRulesQuery>("/staffing-rules");
        g.Post<SaveStaffingRuleCommand>("/staffing-rules");
        g.Get<ListTeamTimesheetsQuery>("/timesheets");
        g.Post<ApproveTimesheetCommand>("/timesheets/{timesheetId:guid}/decision");
        g.Post<RegisterDeviceCommand>("/devices");
        g.Post<ImportDevicePunchesCommand>("/devices/punches");
        g.Post<ImportPunchFileCommand>("/devices/punch-files");
    }

    private static void Payroll(RouteGroupBuilder g)
    {
        g.Get<ListPayComponentsQuery>("/components");
        g.Post<SavePayComponentCommand>("/components");
        g.Delete<DeletePayComponentCommand>("/components/{id:guid}");
        g.Post<TestFormulaQuery>("/components/test-formula");
        g.Get<ListSalaryStructuresQuery>("/structures");
        g.Post<SaveSalaryStructureCommand>("/structures");
        g.Get<PreviewSalaryStructureQuery>("/structures/{structureId:guid}/preview");
        g.Get<ListPayrollAdjustmentsQuery>("/adjustments");
        g.Post<CreatePayrollAdjustmentCommand>("/adjustments");
        g.Post<ImportPayrollAdjustmentsCommand>("/adjustments/import");
        g.Delete<DeletePayrollAdjustmentCommand>("/adjustments/{id:guid}");
        g.Get<GetSalaryArrearsQuery>("/arrears/{employeeId:guid}");
        g.Post<CreateSalaryArrearsCommand>("/arrears/{employeeId:guid}");
        g.Get<ListCostAllocationsQuery>("/cost-allocations/{employeeId:guid}");
        g.Post<SetCostAllocationCommand>("/cost-allocations/{employeeId:guid}");
        g.Get<ListStatutoryRuleSetsQuery>("/statutory-rules");
        g.Get<ResolveStatutoryParametersQuery>("/statutory-rules/resolve");
        g.Post<SaveStatutoryRuleSetCommand>("/statutory-rules");
        g.Delete<DeleteStatutoryRuleSetCommand>("/statutory-rules/{id:guid}");
        g.Get<ListGratuityRulesQuery>("/gratuity-rules");
        g.Post<SaveGratuityRuleCommand>("/gratuity-rules");
        g.Delete<DeleteGratuityRuleCommand>("/gratuity-rules/{id:guid}");
        g.Get<ListGratuityOpeningsQuery>("/gratuity-openings");
        g.Post<SaveGratuityOpeningCommand>("/gratuity-openings");
        g.Post<ImportGratuityOpeningsCommand>("/gratuity-openings/import");
        g.Delete<DeleteGratuityOpeningCommand>("/gratuity-openings/{id:guid}");
        g.Post<PayGratuityAdvanceCommand>("/gratuity-advances");
        g.Get<GetSettlementStatementPdfQuery>("/runs/{runId:guid}/settlement/{employeeId:guid}/pdf");
        g.Post<RunProvisionsCommand>("/provisions/run");
        g.Get<GetProvisionsQuery>("/provisions");
        g.Get<ExportProvisionsQuery>("/provisions/export");
        g.Get<GetRechargeReportQuery>("/recharges");
        g.Get<ExportRechargeReportQuery>("/recharges/export");
        g.Get<ListGlAccountMappingsQuery>("/gl-mappings");
        g.Post<SaveGlAccountMappingCommand>("/gl-mappings");
        g.Delete<DeleteGlAccountMappingCommand>("/gl-mappings/{id:guid}");
        g.Get<ListLoansQuery>("/loans");
        g.Post<RequestLoanCommand>("/loans");
        g.Get<ListTaxProfilesQuery>("/tax-profiles");
        g.Get<GetTaxProfileQuery>("/tax-profiles/{employeeId:guid}");
        g.Put<SaveTaxProfileCommand>("/tax-profiles/{employeeId:guid}");
        g.Get<GetStatutoryDetailsQuery>("/statutory-details/{employeeId:guid}");
        g.Put<SaveStatutoryDetailsCommand>("/statutory-details/{employeeId:guid}");
        g.Post<ReviewTaxDeclarationCommand>("/tax-profiles/declarations/{profileId:guid}/review");
        g.Get<ListPayrollRunsQuery>("/runs");
        g.Post<CreatePayrollRunCommand>("/runs");
        g.Get<GetPayrollRunQuery>("/runs/{id:guid}");
        g.Post<CalculatePayrollRunCommand>("/runs/{runId:guid}/calculate");
        g.Get<GetRunPayslipsQuery>("/runs/{runId:guid}/payslips");
        g.Get<GetPayrollVarianceQuery>("/runs/{runId:guid}/variance");
        g.Post<HoldPayslipCommand>("/runs/{runId:guid}/hold/{employeeId:guid}");
        g.Post<SubmitPayrollRunCommand>("/runs/{runId:guid}/submit");
        g.Post<ReopenPayrollRunCommand>("/runs/{runId:guid}/reopen");
        g.Post<CancelPayrollRunCommand>("/runs/{runId:guid}/cancel");
        g.Post<LockPayrollRunCommand>("/runs/{runId:guid}/lock");
        g.Post<PublishPayrollRunCommand>("/runs/{runId:guid}/publish");
        g.Get<ExportBankFileQuery>("/runs/{runId:guid}/bank-file");
        g.Get<ExportPayrollRegisterQuery>("/runs/{runId:guid}/register");
        g.Get<ExportPayrollJournalQuery>("/runs/{runId:guid}/journal");
        g.Get<ListStatutoryReturnsQuery>("/runs/{runId:guid}/returns");
        g.Get<ExportStatutoryReturnQuery>("/runs/{runId:guid}/returns/{kind}");
        g.Get<ListYearEndStatementsQuery>("/year-end");
        g.Get<ExportYearEndSummaryQuery>("/year-end/summary");
        g.Get<GetYearEndStatementPdfQuery>("/year-end/{employeeId:guid}/{taxYear:int}/pdf");
        g.Get<GetPayslipQuery>("/payslips/{payslipId:guid}");
        g.Get<GetPayslipPdfQuery>("/payslips/{payslipId:guid}/pdf");
    }

    private static void Assets(RouteGroupBuilder g)
    {
        g.Get<ListAssetsQuery>("/");
        g.Post<RegisterAssetCommand>("/");
        g.Post<ImportAssetsCommand>("/import");
        g.Get<LookupAssetByCodeQuery>("/lookup/{code}");
        g.Get<GetAssetQuery>("/{id:guid}");
        g.Put<UpdateAssetCommand>("/{id:guid}");
        g.Post<AssignAssetCommand>("/{assetId:guid}/assign");
        g.Post<ReturnAssetCommand>("/{assetId:guid}/return");
        g.Post<AssetMaintenanceCommand>("/{assetId:guid}/maintenance");
        g.Post<DisposeAssetCommand>("/{assetId:guid}/dispose");
        g.Post<ReportAssetLostCommand>("/{assetId:guid}/lost");
        g.Get<ListAssetCategoriesQuery>("/categories");
        g.Post<SaveAssetCategoryCommand>("/categories");
        g.Get<ListAssetRequestsQuery>("/requests");
        g.Post<CreateAssetRequestCommand>("/requests");
    }

    private static void Workflow(RouteGroupBuilder g)
    {
        g.Get<GetApprovalInboxQuery>("/inbox");
        g.Get<GetInboxCountQuery>("/inbox/count");
        g.Post<BulkDecideCommand>("/inbox/bulk");
        g.Get<GetWorkflowInstanceQuery>("/instances");
        g.Get<GetWorkflowInstanceQuery>("/instances/{instanceId:guid}");
        g.Post<DecideWorkflowCommand>("/instances/{instanceId:guid}/decision");
        g.Post<DelegateTaskCommand>("/instances/{instanceId:guid}/delegate");
        g.Post<AddWorkflowCommentCommand>("/instances/{instanceId:guid}/comments");
        g.Get<ListWorkflowDefinitionsQuery>("/definitions");
        g.Post<SaveWorkflowDefinitionCommand>("/definitions");
        g.Get<GetWorkflowDefinitionQuery>("/definitions/{id:guid}");
        g.Delete<DeleteWorkflowDefinitionCommand>("/definitions/{id:guid}");
        g.Post<PreviewWorkflowQuery>("/definitions/{definitionId:guid}/preview");
    }

    private static void Requests(RouteGroupBuilder g)
    {
        g.Get<ListRequestTypesQuery>("/types");
        g.Post<SaveRequestTypeCommand>("/types");
        g.Delete<DeleteRequestTypeCommand>("/types/{id:guid}");
        g.Get<ListServiceRequestsQuery>("/requests");
        g.Post<SubmitServiceRequestCommand>("/requests");
        g.Get<GetServiceRequestQuery>("/requests/{id:guid}");
        g.Post<ResolveServiceRequestCommand>("/requests/{id:guid}/resolve");
        g.Get<ListLetterTemplatesQuery>("/letter-templates");
        g.Get<ListLetterRequestsQuery>("/letters");
        g.Post<RequestLetterCommand>("/letters");
        g.Post<RegenerateLetterCommand>("/letters/{id:guid}/regenerate");
    }

    private static void Reports(RouteGroupBuilder g)
    {
        g.Get<ListReportsQuery>("/");
        g.Post<SaveReportCommand>("/");
        g.Get<ListDatasetsQuery>("/datasets");
        g.Post<PreviewReportQuery>("/preview");
        g.Get<GetReportQuery>("/{id:guid}");
        g.Delete<DeleteReportCommand>("/{id:guid}");
        g.Post<RunReportQuery>("/{id:guid}/run");
        g.Post<ExportReportQuery>("/{id:guid}/export");
        g.Post<QueueReportExportCommand>("/{id:guid}/export-jobs");
        g.Post<SaveReportAsCommand>("/{sourceId:guid}/copy");
        g.Put<SetReportVisibilityCommand>("/{id:guid}/visibility");
        g.Get<ListReportSubscriptionsQuery>("/subscriptions");
        g.Post<CreateReportSubscriptionCommand>("/subscriptions");
        g.Put<ToggleReportSubscriptionCommand>("/subscriptions/{id:guid}");
    }

    private static void Dashboards(RouteGroupBuilder g)
    {
        g.Get<ListMyDashboardsQuery>("/");
        g.Get<ListManagedDashboardsQuery>("/managed");
        g.Get<ListWidgetSourcesQuery>("/sources");
        g.Post<GetWidgetDataQuery>("/widget-data");
        g.Get<GetDashboardQuery>("/{codeOrId}");
        g.Put<SaveMyDashboardCommand>("/{code}/mine");
        g.Delete<ResetMyDashboardCommand>("/{code}/mine");
        g.Put<PublishDashboardCommand>("/{code}/published");
        g.Delete<DeleteDashboardCommand>("/{id:guid}");
    }

    private static void Notifications(RouteGroupBuilder g)
    {
        g.Get<ListMyNotificationsQuery>("/");
        g.Post<MarkNotificationsReadCommand>("/read");
        g.Post<RegisterPushSubscriptionCommand>("/push-subscriptions");
        g.Delete<RemovePushSubscriptionCommand>("/push-subscriptions");
        g.Get<GetAnnouncementFeedQuery>("/announcements/feed");
        g.Get<ListAnnouncementsQuery>("/announcements");
        g.Post<SaveAnnouncementCommand>("/announcements");
        g.Delete<DeleteAnnouncementCommand>("/announcements/{id:guid}");
    }

    private static void Files(RouteGroupBuilder g)
    {
        g.Post<UploadFileCommand>("/").DisableAntiforgery();
        g.Get<DownloadFileQuery>("/{fileId:guid}");
        g.Delete<DeleteFileCommand>("/{fileId:guid}");
    }

    private static void Configuration(RouteGroupBuilder g)
    {
        g.Get<ListSettingDefinitionsQuery>("/settings/definitions");
        g.Get<GetSettingValuesQuery>("/settings/{key}");
        g.Get<GetEffectiveSettingQuery>("/settings/{key}/effective");
        g.Post<SaveSettingValueCommand>("/settings");
        g.Delete<DeleteSettingValueCommand>("/settings/values/{id:guid}");
        g.Get<ListMenuItemsQuery>("/menu");
        g.Put<SaveMenuItemCommand>("/menu/{key}");
        g.Delete<ResetMenuItemCommand>("/menu/{key}");
        g.Put<ReorderMenuCommand>("/menu");
        g.Get<ListFormLayoutsQuery>("/forms/{entityType}");
        g.Get<GetFormLayoutQuery>("/forms/{entityType}/effective");
        g.Put<SaveFormLayoutCommand>("/forms/{entityType}");
        g.Delete<ResetFormLayoutCommand>("/forms/layouts/{id:guid}");
        g.Get<GetListViewsQuery>("/views/{entityType}");
        g.Post<SaveListViewCommand>("/views");
        g.Delete<DeleteListViewCommand>("/views/{id:guid}");
        g.Get<ListLookupTypesQuery>("/lookups");
        g.Get<GetLookupOptionsQuery>("/lookups/{code}");
        g.Put<SaveLookupTypeCommand>("/lookups/{code}");
        g.Get<ListNumberSequencesQuery>("/sequences");
        g.Put<SaveNumberSequenceCommand>("/sequences/{code}");
        g.Get<ListBusinessRulesQuery>("/rules");
        g.Post<SaveBusinessRuleCommand>("/rules");
        g.Post<TestExpressionQuery>("/rules/test");
        g.Get<ListNotificationTemplatesQuery>("/notification-templates");
        g.Put<SaveNotificationTemplateCommand>("/notification-templates");
        g.Get<ListDocumentTemplatesQuery>("/document-templates");
        g.Post<SaveDocumentTemplateCommand>("/document-templates");
        g.Post<PreviewTemplateQuery>("/templates/preview");
        g.Put<SaveTranslationOverridesCommand>("/translations/{language}");
        g.Put<UpdateBrandingCommand>("/branding");
        g.Get<ExportConfigurationQuery>("/package");
        g.Post<ImportConfigurationCommand>("/package");
    }

    private static void Security(RouteGroupBuilder g)
    {
        g.Get<ListUsersQuery>("/users");
        g.Post<CreateUserCommand>("/users");
        g.Get<GetUserQuery>("/users/{userId:guid}");
        g.Put<UpdateUserCommand>("/users/{userId:guid}");
        g.Delete<DeleteUserCommand>("/users/{userId:guid}");
        g.Post<UserAdminActionCommand>("/users/{userId:guid}/actions/{action}");
        g.Get<ListUserGroupsQuery>("/groups");
        g.Post<SaveUserGroupCommand>("/groups");
        g.Get<GetUserGroupQuery>("/groups/{id:guid}");
        g.Delete<DeleteUserGroupCommand>("/groups/{id:guid}");
        g.Post<SetGroupMembersCommand>("/groups/{groupId:guid}/members");
        g.Get<GetPermissionCatalogQuery>("/permissions");
        g.Get<ListLoginHistoryQuery>("/login-history");
        g.Get<ListApiKeysQuery>("/api-keys");
        g.Post<CreateApiKeyCommand>("/api-keys");
        g.Delete<RevokeApiKeyCommand>("/api-keys/{id:guid}");
    }

    private static void Tenant(RouteGroupBuilder g)
    {
        g.Get<GetTenantProfileQuery>("/profile");
        g.Put<UpdateTenantProfileCommand>("/profile");
        g.Get<GetOnboardingStatusQuery>("/onboarding");
        g.Post<CompleteOnboardingStepCommand>("/onboarding/{step:int}");
        g.Get<GetSubscriptionQuery>("/subscription");
        g.Post<StartCheckoutCommand>("/subscription/checkout");
        g.Post<ChangePlanCommand>("/subscription/plan");
        g.Post<CancelSubscriptionCommand>("/subscription/cancel");
        g.Get<ListInvoicesQuery>("/invoices");
        g.Get<GetInvoicePdfQuery>("/invoices/{invoiceId:guid}/pdf");
        g.Post<CreateRazorpayOrderCommand>("/invoices/{invoiceId:guid}/razorpay/order");
        g.Post<VerifyRazorpayPaymentCommand>("/invoices/{invoiceId:guid}/razorpay/verify");
    }

    private static void Privacy(RouteGroupBuilder g)
    {
        g.Get<ListDataSubjectRequestsQuery>("/requests");
        g.Post<CreateDataSubjectRequestCommand>("/requests");
        g.Post<ProcessDataSubjectRequestCommand>("/requests/{id:guid}/decision");
    }

    private static void Integrations(RouteGroupBuilder g)
    {
        g.Get<ListWebhookEventsQuery>("/webhooks/events");
        g.Get<ListWebhooksQuery>("/webhooks");
        g.Post<SaveWebhookCommand>("/webhooks");
        g.Delete<DeleteWebhookCommand>("/webhooks/{id:guid}");
        g.Post<RotateWebhookSecretCommand>("/webhooks/{id:guid}/rotate-secret");
        g.Post<TestWebhookCommand>("/webhooks/{id:guid}/test");
        g.Get<ListWebhookDeliveriesQuery>("/webhooks/{subscriptionId:guid}/deliveries");
    }

    private static void Platform(RouteGroupBuilder g)
    {
        g.Get<GetPlatformMetricsQuery>("/metrics");
        g.Get<ListPlatformTenantsQuery>("/tenants");
        g.Get<GetPlatformTenantQuery>("/tenants/{tenantId:guid}");
        g.Post<PlatformTenantActionCommand>("/tenants/{tenantId:guid}/actions/{action}");
        g.Get<ListPlansQuery>("/plans");
        g.Post<SavePlanCommand>("/plans");
    }

    private static void Public(RouteGroupBuilder g)
    {
        g.Get<ListPublicPlansQuery>("/plans");
        g.Get<CheckSubdomainQuery>("/subdomains/{subdomain}");
        g.Post<SignUpTenantCommand>("/signup").RequireRateLimiting(RateLimits.Sensitive);
        g.Get<GetPublicTenantInfoQuery>("/tenants/{subdomain}");
        g.Get<GetTranslationOverridesQuery>("/translations/{language}");
        g.Get<DownloadPublicFileQuery>("/files/{fileId:guid}");
        // Web Push: browsers need the VAPID public key to subscribe (it is public by design).
        // Read by index.html before the app starts, so the browser resolves tenant subdomains exactly as the server does.
        g.MapGet("/app-config.js", (IConfiguration configuration) =>
        {
            var baseDomains = (configuration["App:BaseDomains"] ?? "localhost")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var json = System.Text.Json.JsonSerializer.Serialize(new { baseDomains });
            return Results.Text($"window.__HCM_CONFIG__={json};", "text/javascript; charset=utf-8");
        }).AllowAnonymous().ExcludeFromDescription();
        // Browser errors, logged with the server's so they show up in the same place (Railway logs, OpenTelemetry).
        g.MapPost("/client-errors", (ClientErrorReport report, HttpContext http, ILoggerFactory loggers) =>
        {
            static string? Cut(string? v, int max) => v is null ? null : v.Length <= max ? v : v[..max];
            loggers.CreateLogger("HCM.ClientErrors").LogWarning("Browser error {ClientMessage} at {ClientUrl} ({ClientSource}) build {ClientBuild} agent {UserAgent}\n{ClientStack}",
                Cut(report.Message, 500), Cut(report.Url, 300), Cut(report.Source, 60), Cut(report.Build, 40), Cut(http.Request.Headers.UserAgent.ToString(), 200), Cut(report.Stack, 4000));
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting(RateLimits.ClientErrors).ExcludeFromDescription();
        g.MapGet("/push-key", (IConfiguration configuration) => Results.Ok(new { publicKey = configuration["Push:VapidPublicKey"] }))
            .AllowAnonymous().WithName("GetPushPublicKey");
    }
}

public sealed record ClientErrorReport(string Message, string? Stack, string? Url, string? Source, string? Build);
