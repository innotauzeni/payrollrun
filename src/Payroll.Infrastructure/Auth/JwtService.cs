using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Payroll.Application.Security;
using Payroll.Domain.Entities;

namespace Payroll.Infrastructure.Auth;

/// <summary>
/// The token only says who the user is. Company, permissions and active state are read from the database on each request,
/// so taking access away works immediately.
/// </summary>
public sealed class JwtService
{
    private readonly IConfiguration _config;

    public JwtService(IConfiguration config) => _config = config;

    public string Issuer => _config["Jwt:Issuer"] ?? "payroll";
    public string Audience => _config["Jwt:Audience"] ?? "payroll-users";

    public SymmetricSecurityKey SigningKey
    {
        get
        {
            var key = _config["Jwt:Key"];
            if (string.IsNullOrWhiteSpace(key) || Encoding.UTF8.GetByteCount(key) < 32)
                throw new InvalidOperationException("Set Jwt:Key to at least 32 random characters (user secrets or the Jwt__Key environment variable).");
            return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
        }
    }

    public (string Token, DateTime ExpiresAt) CreateAccessToken(ApplicationUser user)
    {
        var expires = DateTime.UtcNow.AddMinutes(_config.GetValue("Jwt:AccessTokenMinutes", 30));
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Name, user.Email ?? ""),
            new Claim(ClaimNames.SecurityStamp, user.SecurityStamp ?? ""),
        };
        var token = new JwtSecurityToken(Issuer, Audience, claims, DateTime.UtcNow, expires, new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }

    public static string NewRefreshToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
