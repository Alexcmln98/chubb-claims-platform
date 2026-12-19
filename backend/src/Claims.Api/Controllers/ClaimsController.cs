using Claims.Api.Contracts;
using Claims.Api.Data;
using Claims.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Claims.Api.Auth;
using Microsoft.AspNetCore.Authorization;


namespace Claims.Api.Controllers;

[ApiController]
[Route("api/claims")]
[Authorize]                                    // every endpoint here needs a valid token
public class ClaimsController(ClaimsDbContext db, TimeProvider clock) : ControllerBase
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    [HttpGet]
    public async Task<PagedResult<ClaimSummaryDto>> List(
        [FromQuery] ClaimStatus? status, [FromQuery] string? market, [FromQuery] string? search,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default)
    {
        var me = await User.LoadUserAsync(db, ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var q = VisibleTo(me).AsNoTracking();
        if (status is not null) q = q.Where(c => c.Status == status);
        if (me.Role == UserRole.Manager && !string.IsNullOrWhiteSpace(market)) q = q.Where(c => c.Market == market);
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(c => c.ClaimNumber.Contains(search) || c.ClaimantName.Contains(search));

        // Claimants: newest first. Staff queue: oldest first (protects SLA).
        q = me.Role == UserRole.Claimant ? q.OrderByDescending(c => c.SubmittedAt) : q.OrderBy(c => c.SubmittedAt);

        var total = await q.CountAsync(ct);
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<ClaimSummaryDto>(items.Select(c => c.ToSummary(me, Now)).ToList(), total, page, pageSize);
    }

    [HttpGet("{id:guid}")]
    public async Task<ClaimDetailDto> Get(Guid id, CancellationToken ct)
    {
        var me = await User.LoadUserAsync(db, ct);
        var claim = await VisibleTo(me).AsNoTracking()
            .Include(c => c.Activities).Include(c => c.InformationRequests).AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == id, ct)
            // 404 (not 403) for claims you can't see - don't reveal that the claim exists.
            ?? throw new KeyNotFoundException("Claim not found.");
        return claim.ToDetail(me);
    }

    /// <summary>Data scoping lives in the QUERY - you can't get rows you aren't allowed to see.</summary>
    private IQueryable<Claim> VisibleTo(AppUser me) => me.Role switch
    {
        UserRole.Claimant => db.Claims.Where(c => c.ClaimantId == me.Id),   // own claims only
        UserRole.Handler => db.Claims.Where(c => c.Market == me.Market),    // own market only
        _ => db.Claims,                                                      // manager: all markets
    };
}