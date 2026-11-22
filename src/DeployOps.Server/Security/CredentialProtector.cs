using Microsoft.AspNetCore.DataProtection;

namespace DeployOps.Server.Security;

public interface ICredentialProtector
{
    string Protect(string plainText);
    string Unprotect(string cipherText);
    string? ProtectNullable(string? plainText);
    string? UnprotectNullable(string? cipherText);
}

public sealed class CredentialProtector(IDataProtectionProvider provider) : ICredentialProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("DeployOps.Credentials.v1");

    public string Protect(string plainText)
    {
        ArgumentNullException.ThrowIfNull(plainText);
        return _protector.Protect(plainText);
    }

    public string Unprotect(string cipherText)
    {
        ArgumentNullException.ThrowIfNull(cipherText);
        return _protector.Unprotect(cipherText);
    }

    public string? ProtectNullable(string? plainText)
        => string.IsNullOrEmpty(plainText) ? null : Protect(plainText);

    public string? UnprotectNullable(string? cipherText)
        => string.IsNullOrEmpty(cipherText) ? null : Unprotect(cipherText);
}
