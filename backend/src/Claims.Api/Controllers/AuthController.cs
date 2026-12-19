using Claims.Api.Auth;
using Claims.Api.Contracts;
using Claims.Api.Data;
using Claims.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Claims.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(ClaimsDbContext db, TokenService tokens) : ControllerBase
{
    /// <summary>Demo login. Seeded users all use password "Passw0rd!".</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest req, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == req.Email.ToLower(), ct);
        if (user is null ||
            new PasswordHasher<AppUser>().VerifyHashedPassword(user, user.PasswordHash, req.Password) == PasswordVerificationResult.Failed)
            return Unauthorized(new ProblemDetails { Title = "Invalid email or password", Status = 401 });

        var (token, expires) = tokens.Issue(user);
        return new LoginResponse(token, expires, ToDto(user));
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<UserDto> Me(CancellationToken ct) => ToDto(await User.LoadUserAsync(db, ct));

    /// <summary>Demo helper for the login screen.</summary>
    [HttpGet("demo-users")]
    [AllowAnonymous]
    public async Task<IEnumerable<UserDto>> DemoUsers(CancellationToken ct) =>
        (await db.Users.OrderBy(u => u.Role).ThenBy(u => u.DisplayName).ToListAsync(ct)).Select(ToDto);

    private static UserDto ToDto(AppUser u) => new(u.Id, u.Email, u.DisplayName, u.Role, u.Market, u.AuthorityLimit);
}