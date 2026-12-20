using Claims.Api.Auth;
using Claims.Api.Contracts;
using Claims.Api.Data;
using Claims.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Claims.Api.Controllers;

[ApiController]
[Route("api/policies")]
[Authorize(Roles = Roles.Claimant)]
public class PoliciesController(ClaimsDbContext db) : ControllerBase
{
    /// <summary>The signed-in claimant's policies (to pick from when reporting an incident).</summary>
    [HttpGet("mine")]
    public async Task<IEnumerable<PolicyDto>> Mine(CancellationToken ct)
    {
        var id = User.UserId();
        var list = await db.Policies.Where(p => p.HolderUserId == id).OrderBy(p => p.PolicyNumber).ToListAsync(ct);
        return list.Select(p => new PolicyDto(p.Id, p.PolicyNumber, p.ProductType, p.Market, p.Currency,
            p.SumInsured, p.Excess, p.StartDate, p.EndDate, p.InsuredItem));
    }
}

[ApiController]
[Route("api/staff")]
[Authorize(Roles = Roles.Staff)]
public class StaffController(ClaimsDbContext db) : ControllerBase
{
    /// <summary>Handlers to assign to (managers: everyone; handlers: their market), with open-claim counts.</summary>
    [HttpGet("handlers")]
    public async Task<IEnumerable<HandlerDto>> Handlers(CancellationToken ct)
    {
        var me = await User.LoadUserAsync(db, ct);
        var staff = await db.Users.Where(u => u.Role != UserRole.Claimant)
            .Where(u => me.Role == UserRole.Manager || u.Market == me.Market).ToListAsync(ct);
        var openCounts = await db.Claims
            .Where(c => c.AssignedHandlerId != null && c.Status != ClaimStatus.Rejected && c.Status != ClaimStatus.Settled)
            .GroupBy(c => c.AssignedHandlerId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return staff.OrderBy(u => u.Market).ThenBy(u => u.DisplayName).Select(u => new HandlerDto(u.Id, u.DisplayName,
            u.Market, u.AuthorityLimit, openCounts.FirstOrDefault(x => x.Key == u.Id)?.Count ?? 0));
    }
}
[ApiController]
[Route("api/notifications")]
[Authorize]
public class NotificationsController(ClaimsDbContext db, TimeProvider clock) : ControllerBase
{
    /// <summary>Latest notifications for the signed-in user.</summary>
    [HttpGet]
    public async Task<IEnumerable<NotificationDto>> List([FromQuery] bool unreadOnly = false, CancellationToken ct = default)
    {
        var id = User.UserId();
        var q = db.Notifications.Where(n => n.UserId == id);
        if (unreadOnly) q = q.Where(n => n.ReadAt == null);
        var list = await q.OrderByDescending(n => n.CreatedAt).Take(50).ToListAsync(ct);
        return list.Select(n => new NotificationDto(n.Id, n.ClaimId, n.ClaimNumber, n.Message, n.CreatedAt, n.ReadAt != null));
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> ReadAll(CancellationToken ct)
    {
        var id = User.UserId();
        var now = clock.GetUtcNow().UtcDateTime;
        await db.Notifications.Where(n => n.UserId == id && n.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
        return NoContent();
    }
}