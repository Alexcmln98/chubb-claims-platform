using System.Security.Claims;
using System.Text;
using Claims.Api.Data;
using Claims.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Claims.Api.Auth;

/// <summary>Bound from appsettings "Jwt" section.</summary>
public class JwtOptions
{
    public string Issuer { get; set; } = "";
    public string Audience { get; set; } = "";
    public string SigningKey { get; set; } = "";   // demo only - production: Key Vault / Entra ID
    public int ExpiryMinutes { get; set; } = 480;

    public SymmetricSecurityKey Key => new(Encoding.UTF8.GetBytes(SigningKey));
}

/// <summary>Role names as constants, so [Authorize(Roles = ...)] can't contain typos.</summary>
public static class Roles
{
    public const string Claimant = nameof(UserRole.Claimant);
    public const string Handler = nameof(UserRole.Handler);
    public const string Manager = nameof(UserRole.Manager);
    public const string Staff = Handler + "," + Manager;   // "Handler,Manager" = either one
}

public class TokenService(JwtOptions options, TimeProvider clock)
{
    public (string Token, DateTime ExpiresAt) Issue(AppUser user)
    {
        var expires = clock.GetUtcNow().UtcDateTime.AddMinutes(options.ExpiryMinutes);
        var claims = new List<System.Security.Claims.Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new("name", user.DisplayName),
            new("role", user.Role.ToString()),
        };
        if (user.Market is not null) claims.Add(new("market", user.Market));

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            Expires = expires,
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(options.Key, SecurityAlgorithms.HmacSha256),
        });
        return (token, expires);
    }
}

public static class CurrentUserExtensions
{
    public static Guid UserId(this ClaimsPrincipal principal) =>
        Guid.Parse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? throw new UnauthorizedAccessException());

    /// <summary>The token says WHO you are; the database says what you may do (limits can change after login).</summary>
    public static async Task<AppUser> LoadUserAsync(this ClaimsPrincipal principal, ClaimsDbContext db, CancellationToken ct) =>
        await db.Users.FirstOrDefaultAsync(u => u.Id == principal.UserId(), ct)
        ?? throw new UnauthorizedAccessException();
}