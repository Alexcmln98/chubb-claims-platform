using Claims.Api.Auth;
using Claims.Api.Contracts;
using Claims.Api.Data;
using Claims.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Claims.Api.Controllers;

/// <summary>
/// Workload + exposure for claims staff. Computed on read from the claims table.
/// Trade-off: simple and always consistent; fine at demo volume. At scale this becomes a read model
/// fed by the same Kafka events, or SQL-side aggregation (SQLite can't SUM decimals in SQL,
/// so the sums happen in memory here).
/// </summary>
[ApiController]
[Route("api/dashboard")]
[Authorize(Roles = Roles.Staff)]
public class DashboardController(ClaimsDbContext db, TimeProvider clock) : ControllerBase
{
    private const int SlaUnassignedDays = 2;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>What a team lead needs to run the day: queue size, SLA breaches, ageing, who has what.</summary>
    [HttpGet("workload")]
    public async Task<WorkloadDto> Workload([FromQuery] string? market, CancellationToken ct)
    {
        var me = await User.LoadUserAsync(db, ct);
        var since = Now.AddDays(-30);

        // Open claims + anything closed in the last 30 days (for "closed" and "avg days" stats)
        var claims = await Scope(me, market)
            .Where(c => (c.Status != ClaimStatus.Rejected && c.Status != ClaimStatus.Settled) || c.ClosedAt >= since)
            .ToListAsync(ct);
        var open = claims.Where(c => c.IsOpen).ToList();
        var unassigned = open.Where(c => c.AssignedHandlerId is null).ToList();

        var ageing = new[] { ("0-7 days", 0, 7), ("8-14 days", 8, 14), ("15-30 days", 15, 30), ("30+ days", 31, int.MaxValue) }
            .Select(b => new AgeingBucketDto(b.Item1, open.Count(c => c.AgeDays(Now) >= b.Item2 && c.AgeDays(Now) <= b.Item3)))
            .ToList();

        var staff = await db.Users.Where(u => u.Role != UserRole.Claimant).ToListAsync(ct);
        var handlers = claims.Where(c => c.AssignedHandlerId is not null)
            .GroupBy(c => c.AssignedHandlerId!.Value)
            .Select(g =>
            {
                var u = staff.FirstOrDefault(s => s.Id == g.Key);
                var mine = g.Where(c => c.IsOpen).ToList();
                var decided = g.Where(c => c.DecidedAt >= since).ToList();
                return new HandlerWorkloadDto(g.Key, u?.DisplayName ?? "?", u?.Market,
                    mine.Count,
                    mine.Count(c => c.Status == ClaimStatus.InReview),
                    mine.Count(c => c.Status == ClaimStatus.AwaitingInformation),
                    mine.Count(c => c.Status == ClaimStatus.Approved),
                    mine.Count == 0 ? 0 : mine.Max(c => c.AgeDays(Now)),
                    SumByCurrency(mine),
                    g.Count(c => c.ClosedAt >= since),
                    decided.Count == 0 ? null : Math.Round(decided.Average(c => (c.DecidedAt!.Value - c.SubmittedAt).TotalDays), 1));
            })
            .OrderByDescending(h => h.Open).ToList();

        return new WorkloadDto(
            unassigned.Count,
            unassigned.Count(c => c.AgeDays(Now) > SlaUnassignedDays),
            unassigned.Count == 0 ? 0 : unassigned.Max(c => c.AgeDays(Now)),
            open.GroupBy(c => c.Status.ToString()).ToDictionary(g => g.Key, g => g.Count()),
            ageing, handlers);
    }

    /// <summary>
    /// Outstanding liability = sum of reserves on open claims (including approved-but-unpaid).
    /// Reported per currency - no FX conversion in this build.
    /// </summary>
    [HttpGet("exposure")]
    public async Task<ExposureDto> Exposure([FromQuery] string? market, CancellationToken ct)
    {
        var me = await User.LoadUserAsync(db, ct);
        var open = await Scope(me, market)
            .Where(c => c.Status != ClaimStatus.Rejected && c.Status != ClaimStatus.Settled)
            .ToListAsync(ct);

        var lines = open.GroupBy(c => new { c.Market, c.Type, c.Currency })
            .Select(g => new ExposureLineDto(g.Key.Market, g.Key.Type, g.Key.Currency, g.Count(),
                g.Sum(c => c.Reserve),
                g.Where(c => c.Status == ClaimStatus.Approved).Sum(c => c.ApprovedAmount ?? 0)))
            .OrderBy(l => l.Market).ThenBy(l => l.Type).ToList();

        var largest = open.OrderByDescending(c => c.Reserve).Take(5).Select(c => c.ToSummary(me, Now)).ToList();
        return new ExposureDto(Now, SumByCurrency(open), lines, largest);
    }

    /// <summary>Handlers see their market; managers see everything (optionally filtered).</summary>
    private IQueryable<Claim> Scope(AppUser me, string? market)
    {
        var q = db.Claims.AsNoTracking();
        if (me.Role == UserRole.Handler) return q.Where(c => c.Market == me.Market);
        return string.IsNullOrWhiteSpace(market) ? q : q.Where(c => c.Market == market);
    }

    private static List<MoneyByCurrency> SumByCurrency(IEnumerable<Claim> claims) =>
        claims.GroupBy(c => c.Currency).Select(g => new MoneyByCurrency(g.Key, g.Sum(c => c.Reserve)))
            .OrderBy(m => m.Currency).ToList();
}