using Claims.Api.Auth;
using Claims.Api.Contracts;
using Claims.Api.Data;
using Claims.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Claims.Api.Controllers;

/// <summary>
/// Claims queries + commands. Commands are synchronous REST: the user needs an immediate yes/no.
/// Side effects (notifications etc.) go out asynchronously via Kafka (Step 6).
/// </summary>
[ApiController]
[Route("api/claims")]
[Authorize]
public class ClaimsController(ClaimsDbContext db, TimeProvider clock) : ControllerBase
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ================================================================== Queries

    [HttpGet]
    public async Task<PagedResult<ClaimSummaryDto>> List(
        [FromQuery] ClaimStatus? status, [FromQuery] string? scope, [FromQuery] string? market,
        [FromQuery] string? search, [FromQuery] bool openOnly = false,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default)
    {
        var me = await User.LoadUserAsync(db, ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var q = VisibleTo(me).AsNoTracking();
        if (status is not null) q = q.Where(c => c.Status == status);
        if (openOnly) q = q.Where(c => c.Status != ClaimStatus.Rejected && c.Status != ClaimStatus.Settled);
        if (me.Role == UserRole.Manager && !string.IsNullOrWhiteSpace(market)) q = q.Where(c => c.Market == market);
        if (me.Role != UserRole.Claimant)
        {
            q = scope switch
            {
                "mine" => q.Where(c => c.AssignedHandlerId == me.Id),
                "unassigned" => q.Where(c => c.AssignedHandlerId == null),
                _ => q,
            };
        }
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(c => c.ClaimNumber.Contains(search) || c.ClaimantName.Contains(search));

        q = me.Role == UserRole.Claimant ? q.OrderByDescending(c => c.SubmittedAt) : q.OrderBy(c => c.SubmittedAt);

        var total = await q.CountAsync(ct);
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<ClaimSummaryDto>(items.Select(c => c.ToSummary(me, Now)).ToList(), total, page, pageSize);
    }

    [HttpGet("{id:guid}")]
    public async Task<ClaimDetailDto> Get(Guid id, CancellationToken ct)
    {
        var me = await User.LoadUserAsync(db, ct);
        return (await LoadClaimAsync(me, id, ct)).ToDetail(me);
    }

    // ================================================================== Claimant commands

    /// <summary>Report an incident. Send an Idempotency-Key header so a retry doesn't create a duplicate.</summary>
    [HttpPost]
    [Authorize(Roles = Roles.Claimant)]
    public async Task<ActionResult<ClaimDetailDto>> Submit(SubmitClaimRequest req,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        var me = await User.LoadUserAsync(db, ct);

        // Same key again? Return the claim we already created - don't make a second one.
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var existing = await db.Claims.Include(c => c.Activities).Include(c => c.InformationRequests)
                .AsSplitQuery()
                .FirstOrDefaultAsync(c => c.ClaimantId == me.Id && c.SubmissionKey == idempotencyKey, ct);
            if (existing is not null) return Ok(existing.ToDetail(me));
        }

        var policy = await db.Policies.FirstOrDefaultAsync(p => p.Id == req.PolicyId && p.HolderUserId == me.Id, ct)
                     ?? throw new KeyNotFoundException("Policy not found.");

        var claim = Claim.Submit(policy, me, req.Type, req.IncidentDate, req.IncidentLocation, req.Description,
            req.EstimatedLoss, Now, idempotencyKey);
        db.Claims.Add(claim);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = claim.Id }, claim.ToDetail(me));   // 201 Created
    }

    [HttpPost("{id:guid}/information-requests/{requestId:guid}/response")]
    [Authorize(Roles = Roles.Claimant)]
    public Task<ClaimDetailDto> ProvideInformation(Guid id, Guid requestId, ProvideInformationRequest req, CancellationToken ct) =>
        Act(id, ct, (c, me) => c.ProvideInformation(me, requestId, req.Response, Now));

    // ================================================================== Staff commands

    /// <summary>Pick up a claim (no handlerId) or, as a manager, assign it to a handler.</summary>
    [HttpPost("{id:guid}/assign")]
    [Authorize(Roles = Roles.Staff)]
    public async Task<ClaimDetailDto> Assign(Guid id, AssignRequest? req, CancellationToken ct)
    {
        var me = await User.LoadUserAsync(db, ct);
        var handler = req?.HandlerId is { } hid && hid != me.Id
            ? await db.Users.FirstOrDefaultAsync(u => u.Id == hid, ct) ?? throw new KeyNotFoundException("Handler not found.")
            : me;
        return await Act(id, ct, (c, actor) => c.Assign(handler, actor, Now), me);
    }

    [HttpPost("{id:guid}/information-requests")]
    [Authorize(Roles = Roles.Staff)]
    public Task<ClaimDetailDto> RequestInformation(Guid id, RequestInformationRequest req, CancellationToken ct) =>
        Act(id, ct, (c, me) => c.RequestInformation(me, req.Question, Now));

    [HttpPut("{id:guid}/reserve")]
    [Authorize(Roles = Roles.Staff)]
    public Task<ClaimDetailDto> SetReserve(Guid id, SetReserveRequest req, CancellationToken ct) =>
        Act(id, ct, (c, me) => c.SetReserve(me, req.Amount, req.Reason, Now));

    [HttpPost("{id:guid}/approve")]
    [Authorize(Roles = Roles.Staff)]
    public Task<ClaimDetailDto> Approve(Guid id, ApproveRequest req, CancellationToken ct) =>
        Act(id, ct, (c, me) => c.Approve(me, req.Amount, req.Note, Now));

    [HttpPost("{id:guid}/reject")]
    [Authorize(Roles = Roles.Staff)]
    public Task<ClaimDetailDto> Reject(Guid id, RejectRequest req, CancellationToken ct) =>
        Act(id, ct, (c, me) => c.Reject(me, req.Reason, Now));

    [HttpPost("{id:guid}/settle")]
    [Authorize(Roles = Roles.Staff)]
    public Task<ClaimDetailDto> Settle(Guid id, SettleRequest req, CancellationToken ct) =>
        Act(id, ct, (c, me) => c.Settle(me, req.PaymentReference, Now));

    // ================================================================== helpers

    /// <summary>The 4-line pattern every command shares: load user -> load claim -> domain method -> save.</summary>
    private async Task<ClaimDetailDto> Act(Guid id, CancellationToken ct, Action<Claim, AppUser> command, AppUser? me = null)
    {
        me ??= await User.LoadUserAsync(db, ct);
        var claim = await LoadClaimAsync(me, id, ct);
        command(claim, me);              // DomainException -> 422
        await db.SaveChangesAsync(ct);   // DbUpdateConcurrencyException -> 409
        return claim.ToDetail(me);       // return the fresh state so the UI re-renders from server truth
    }

    private IQueryable<Claim> VisibleTo(AppUser me) => me.Role switch
    {
        UserRole.Claimant => db.Claims.Where(c => c.ClaimantId == me.Id),
        UserRole.Handler => db.Claims.Where(c => c.Market == me.Market),
        _ => db.Claims,
    };

    private async Task<Claim> LoadClaimAsync(AppUser me, Guid id, CancellationToken ct) =>
        await VisibleTo(me).Include(c => c.Activities).Include(c => c.InformationRequests)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == id, ct)
        ?? throw new KeyNotFoundException("Claim not found.");
}