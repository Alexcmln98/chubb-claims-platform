using Claims.Api.Contracts;
using Claims.Api.Data;
using Claims.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Claims.Api.Controllers;

[ApiController]
[Route("api/claims")]
public class ClaimsController(ClaimsDbContext db, TimeProvider clock) : ControllerBase
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>List claims (paged). Staff queue = oldest first.</summary>
    [HttpGet]
    public async Task<PagedResult<ClaimSummaryDto>> List(
        [FromQuery] ClaimStatus? status, [FromQuery] string? market, [FromQuery] string? search,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);   // never let a client ask for 1,000,000 rows

        IQueryable<Claim> q = db.Claims.AsNoTracking();
        if (status is not null) q = q.Where(c => c.Status == status);
        if (!string.IsNullOrWhiteSpace(market)) q = q.Where(c => c.Market == market);
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(c => c.ClaimNumber.Contains(search) || c.ClaimantName.Contains(search));

        q = q.OrderBy(c => c.SubmittedAt);   // FIFO: oldest claims first protects the SLA

        var total = await q.CountAsync(ct);
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<ClaimSummaryDto>(items.Select(c => c.ToSummary(Now)).ToList(), total, page, pageSize);
    }

    /// <summary>One claim with its information requests and timeline.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ClaimDetailDto> Get(Guid id, CancellationToken ct)
    {
        var claim = await db.Claims.AsNoTracking()
            .Include(c => c.Activities)
            .Include(c => c.InformationRequests)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new KeyNotFoundException("Claim not found.");
        return claim.ToDetail();
    }
}