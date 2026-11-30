using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

public sealed class GeneralSettingsService : IGeneralSettingsService
{
    private readonly PayrollDbContext _db;
    private readonly ICallerScope _scope;
    private readonly ICompanyContext _company;
    private readonly IAuditService _audit;

    public GeneralSettingsService(PayrollDbContext db, ICallerScope scope, ICompanyContext company, IAuditService audit)
    {
        _db = db; _scope = scope; _company = company; _audit = audit;
    }

    /// <summary>The level being worked on: the company (own or chosen by the operator), or the platform default (null).</summary>
    private Guid? Level()
    {
        if (_scope.ClientId is { } own) return own;
        if (!_scope.IsUnrestricted) throw AppException.Forbidden("No company.");
        try { return _company.Require(); }
        catch (AppException ex) when (ex.Status == 400) { return null; }
    }

    private static GeneralSettingsDto ToDto(GeneralSetting? s) => new(s?.SystemName, s?.PrimaryColor, s?.SidebarBackground, s?.SidebarText,
        s?.SidebarActiveBackground, s?.SidebarActiveText, s?.TopbarBackground, s?.TopbarText, s?.PayslipMessage);

    public static async Task<GeneralSettingsDto> ResolveAsync(PayrollDbContext db, Guid? company, CancellationToken ct)
    {
        var rows = await db.GeneralSettings.AsNoTracking().Where(s => s.ClientId == null || s.ClientId == company).ToListAsync(ct);
        var platform = ToDto(rows.FirstOrDefault(s => s.ClientId == null));
        var own = ToDto(company == null ? null : rows.FirstOrDefault(s => s.ClientId == company));
        return new GeneralSettingsDto(own.SystemName ?? platform.SystemName, own.PrimaryColor ?? platform.PrimaryColor,
            own.SidebarBackground ?? platform.SidebarBackground, own.SidebarText ?? platform.SidebarText,
            own.SidebarActiveBackground ?? platform.SidebarActiveBackground, own.SidebarActiveText ?? platform.SidebarActiveText,
            own.TopbarBackground ?? platform.TopbarBackground, own.TopbarText ?? platform.TopbarText, own.PayslipMessage ?? platform.PayslipMessage);
    }

    public Task<GeneralSettingsDto> EffectiveAsync(CancellationToken ct) => ResolveAsync(_db, Level(), ct);

    public async Task<GeneralSettingsDto> OwnAsync(CancellationToken ct)
    {
        var level = Level();
        return ToDto(await _db.GeneralSettings.AsNoTracking().FirstOrDefaultAsync(s => s.ClientId == level, ct));
    }

    public async Task<GeneralSettingsDto> SaveAsync(GeneralSettingsDto r, CancellationToken ct)
    {
        var level = Level();
        var row = await _db.GeneralSettings.FirstOrDefaultAsync(s => s.ClientId == level, ct);
        if (row == null) _db.GeneralSettings.Add(row = new GeneralSetting { ClientId = level });
        row.SystemName = Guard.Optional(r.SystemName, "System name", 60);
        // only this exact form is accepted, because the values are written into the page's styles
        row.PrimaryColor = Colour(r.PrimaryColor, "main colour");
        row.SidebarBackground = Colour(r.SidebarBackground, "sidebar background");
        row.SidebarText = Colour(r.SidebarText, "sidebar text");
        row.SidebarActiveBackground = Colour(r.SidebarActiveBackground, "selected menu background");
        row.SidebarActiveText = Colour(r.SidebarActiveText, "selected menu text");
        row.TopbarBackground = Colour(r.TopbarBackground, "top bar background");
        row.TopbarText = Colour(r.TopbarText, "top bar text");
        row.PayslipMessage = Guard.Optional(r.PayslipMessage, "Payslip message", 500);
        row.UpdatedAt = DateTime.UtcNow;
        _audit.Add("settings.general-saved", level == null ? "Platform default" : row.SystemName, level);
        await _db.SaveChangesAsync(ct);
        return ToDto(row);
    }

    private static string? Colour(string? value, string what)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        return Regex.IsMatch(v, @"^#[0-9a-fA-F]{6}\z") ? v.ToLowerInvariant() : throw new AppException($"Choose the {what} as a colour such as #0f766e.");
    }
}
