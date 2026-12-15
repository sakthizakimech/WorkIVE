using HCM.Application.Features.Payroll;
using HCM.Application.Features.Platform;
using HCM.Application.Features.Security;
using HCM.Domain.Payroll;

namespace HCM.Application.Tests;

public class ValidatorTests
{
    [Theory]
    [InlineData("user@example.com", "secret", true)]
    [InlineData("not-an-email", "secret", false)]
    [InlineData("user@example.com", "", false)]
    public void Login_requires_email_and_password(string email, string password, bool valid) =>
        Assert.Equal(valid, new LoginValidator().Validate(new LoginCommand("demo", email, password, null, null)).IsValid);

    [Theory]
    [InlineData(2026, 1, true)]
    [InlineData(2026, 13, false)]
    [InlineData(1999, 6, false)]
    public void Payroll_run_period_must_be_valid(int year, int month, bool valid) =>
        Assert.Equal(valid, new CreatePayrollRunValidator().Validate(new CreatePayrollRunCommand(Guid.NewGuid(), year, month, PayrollRunType.Regular, null, null, null, null)).IsValid);

    [Fact]
    public void Payroll_run_needs_both_period_dates_or_neither()
    {
        var v = new CreatePayrollRunValidator();
        Assert.False(v.Validate(new CreatePayrollRunCommand(Guid.NewGuid(), 2026, 3, PayrollRunType.OffCycle, null, new(2026, 3, 1), null, null)).IsValid);
        Assert.True(v.Validate(new CreatePayrollRunCommand(Guid.NewGuid(), 2026, 3, PayrollRunType.OffCycle, null, new(2026, 3, 1), new(2026, 3, 15), null)).IsValid);
    }

    [Theory]
    [InlineData(5000, 12, true)]
    [InlineData(0, 12, false)]
    [InlineData(5000, 0, false)]
    [InlineData(5000, 121, false)]
    public void Loan_amount_and_installments_are_bounded(decimal principal, int installments, bool valid) =>
        Assert.Equal(valid, new RequestLoanValidator().Validate(new RequestLoanCommand(null, "Personal", principal, installments, 2026, 4, null)).IsValid);

    [Fact]
    public void Suspending_a_tenant_requires_a_reason_and_trial_extension_requires_days()
    {
        var v = new PlatformTenantActionValidator();
        Assert.False(v.Validate(new PlatformTenantActionCommand(Guid.NewGuid(), TenantAdminAction.Suspend, null, null)).IsValid);
        Assert.True(v.Validate(new PlatformTenantActionCommand(Guid.NewGuid(), TenantAdminAction.Suspend, "Unpaid invoices", null)).IsValid);
        Assert.False(v.Validate(new PlatformTenantActionCommand(Guid.NewGuid(), TenantAdminAction.ExtendTrial, null, null)).IsValid);
        Assert.False(v.Validate(new PlatformTenantActionCommand(Guid.NewGuid(), TenantAdminAction.ExtendTrial, null, 120)).IsValid);
        Assert.True(v.Validate(new PlatformTenantActionCommand(Guid.NewGuid(), TenantAdminAction.ExtendTrial, null, 14)).IsValid);
        Assert.True(v.Validate(new PlatformTenantActionCommand(Guid.NewGuid(), TenantAdminAction.Reactivate, null, null)).IsValid);
    }
}
