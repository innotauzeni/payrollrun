using Microsoft.AspNetCore.DataProtection;
using Payroll.Application.Abstractions;

namespace Payroll.Infrastructure.Services;

/// <summary>Encrypts with the application's key ring. Losing the key ring makes the stored values unreadable.</summary>
public sealed class SecretProtector : ISecretProtector
{
    private readonly IDataProtector _protector;
    public SecretProtector(IDataProtectionProvider provider) => _protector = provider.CreateProtector("Payroll.PersonalData.v1");

    public string Protect(string value) => _protector.Protect(value);
    public string Unprotect(string value) => _protector.Unprotect(value);
}
