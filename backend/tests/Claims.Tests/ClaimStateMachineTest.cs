using Claims.Domain;
using Xunit;

namespace Claims.Tests;

/// <summary>Pure domain tests - no database, no HTTP. The state machine is the heart of the system.</summary>
public class ClaimStateMachineTests
{
    // A fixed "today" - tests give the same result on any day, on any machine.
    private static readonly DateTime Now = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly AppUser _claimant = new() { DisplayName = "Aisyah", Role = UserRole.Claimant };
    private readonly AppUser _other = new() { DisplayName = "Other", Role = UserRole.Claimant };
    private readonly AppUser _raj = new() { DisplayName = "Raj", Role = UserRole.Handler, Market = "MY", AuthorityLimit = 20_000 };
    private readonly AppUser _mei = new() { DisplayName = "Mei", Role = UserRole.Handler, Market = "MY", AuthorityLimit = 20_000 };
    private readonly AppUser _jason = new() { DisplayName = "Jason", Role = UserRole.Handler, Market = "SG", AuthorityLimit = 20_000 };
    private readonly AppUser _manager = new() { DisplayName = "Priya", Role = UserRole.Manager, AuthorityLimit = 1_000_000 };
    private readonly Policy _policy;

    public ClaimStateMachineTests()
    {
        _policy = new Policy
        {
            PolicyNumber = "MY-MOT-1", HolderUserId = _claimant.Id, ProductType = ClaimType.Motor, Market = "MY",
            Currency = "MYR", SumInsured = 60_000, Excess = 500, StartDate = Now.AddMonths(-6), EndDate = Now.AddMonths(6),
        };
    }

    // Helpers so each test starts from the state it needs in one line.
    private Claim NewClaim(decimal estimate = 5_000) =>
        Claim.Submit(_policy, _claimant, ClaimType.Motor, Now.AddDays(-1), "Klang", "Rear-ended", estimate, Now);

    private Claim InReview() { var c = NewClaim(); c.Assign(_raj, _raj, Now); return c; }

        [Fact]
    public void Submit_sets_initial_state_reserve_and_raises_event()
    {
        var c = NewClaim(70_000);                                   // Act: claim more than the cover
        Assert.Equal(ClaimStatus.Submitted, c.Status);
        Assert.Equal(60_000, c.Reserve);                            // capped at sum insured
        Assert.Equal("MYR", c.Currency);
        Assert.Equal(ClaimEventTypes.Submitted, Assert.Single(c.PendingEvents).Type);
    }

    [Theory]
    [InlineData(2, "future")]            // incident 2 days from now
    [InlineData(-400, "policy period")]  // incident before the policy started
    public void Submit_rejects_bad_incident_dates(int daysFromNow, string expected)
    {
        var ex = Assert.Throws<DomainException>(() =>
            Claim.Submit(_policy, _claimant, ClaimType.Motor, Now.AddDays(daysFromNow), "x", "d", 100, Now));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void Submit_rejects_someone_elses_policy() =>
        Assert.Throws<DomainException>(() => Claim.Submit(_policy, _other, ClaimType.Motor, Now, "x", "d", 100, Now));

            [Fact]
    public void Pickup_moves_to_review_and_prevents_a_second_handler_taking_it()
    {
        var c = NewClaim();
        c.Assign(_raj, _raj, Now);
        Assert.Equal(ClaimStatus.InReview, c.Status);
        Assert.Throws<DomainException>(() => c.Assign(_mei, _mei, Now));   // Mei can't steal it
    }

    [Fact]
    public void Handler_cannot_pick_up_another_markets_claim() =>
        Assert.Throws<DomainException>(() => NewClaim().Assign(_jason, _jason, Now));   // SG handler, MY claim

    [Fact]
    public void Manager_can_reassign()
    {
        var c = InReview();
        c.Assign(_mei, _manager, Now);
        Assert.Equal(_mei.Id, c.AssignedHandlerId);
    }

        [Fact]
    public void Information_loop_round_trips()
    {
        var c = InReview();
        var req = c.RequestInformation(_raj, "Photos please", Now);
        Assert.Equal(ClaimStatus.AwaitingInformation, c.Status);
        Assert.Throws<DomainException>(() => c.Approve(_raj, 100, null, Now));   // can't approve while waiting

        c.ProvideInformation(_claimant, req.Id, "Attached", Now);
        Assert.Equal(ClaimStatus.InReview, c.Status);
        Assert.False(req.IsOpen);
    }

    [Fact]
    public void Only_the_assigned_handler_or_a_manager_can_act()
    {
        var c = InReview();                                                       // assigned to Raj
        Assert.Throws<DomainException>(() => c.SetReserve(_mei, 100, null, Now)); // Mei isn't the owner
        c.SetReserve(_manager, 100, null, Now);                                   // manager override is fine
        Assert.Equal(100, c.Reserve);
    }

        [Fact]
    public void Approval_above_authority_limit_needs_a_manager()
    {
        var c = InReview();
        var ex = Assert.Throws<DomainException>(() => c.Approve(_raj, 25_000, null, Now));
        Assert.Contains("authority", ex.Message);
        c.Approve(_manager, 25_000, null, Now);
        Assert.Equal(ClaimStatus.Approved, c.Status);
        Assert.Equal(25_000, c.Reserve);   // reserve = committed amount until paid
    }

    [Fact]
    public void Settlement_clears_exposure_and_closes()
    {
        var c = InReview();
        c.Approve(_raj, 4_000, null, Now);
        c.Settle(_raj, "PAY-1", Now);
        Assert.Equal(ClaimStatus.Settled, c.Status);
        Assert.Equal(0, c.Reserve);
        Assert.Equal(4_000, c.PaidAmount);
        Assert.False(c.IsOpen);
    }

    [Fact]
    public void Rejection_requires_reason_and_releases_reserve()
    {
        var c = InReview();
        Assert.Throws<DomainException>(() => c.Reject(_raj, " ", Now));   // blank reason
        c.Reject(_raj, "Excluded driver", Now);
        Assert.Equal(ClaimStatus.Rejected, c.Status);
        Assert.Equal(0, c.Reserve);
    }

    [Fact]
    public void Cannot_settle_unapproved_or_reject_approved()
    {
        var c = InReview();
        Assert.Throws<DomainException>(() => c.Settle(_raj, "PAY", Now));          // no payment before approval
        c.Approve(_raj, 1_000, null, Now);
        Assert.Throws<DomainException>(() => c.Reject(_raj, "changed my mind", Now)); // no U-turn after approval
    }

        [Fact]
    public void Reserve_changes_are_internal_activity()
    {
        var c = InReview();
        c.SetReserve(_raj, 3_000, "quote", Now);
        Assert.Single(c.Activities, a => a.IsInternal);   // exactly one internal entry
    }

    [Fact]
    public void Every_change_bumps_version_for_optimistic_concurrency()
    {
        var c = NewClaim();
        var v = c.Version;
        c.Assign(_raj, _raj, Now);
        Assert.Equal(v + 1, c.Version);
    }
}