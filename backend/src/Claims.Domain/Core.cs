namespace Claims.Domain;

public enum ClaimType { Motor, Property }

public enum ClaimStatus
{
    Submitted,            // claimant has lodged it, nobody owns it yet
    InReview,             // a handler has picked it up
    AwaitingInformation,  // handler is waiting on the claimant
    Approved,             // decision made, payment pending
    Rejected,             // closed - declined
    Settled               // closed - paid
}

public enum UserRole { Claimant, Handler, Manager }

/// <summary>Raised when a business rule is broken. The API turns it into HTTP 422.</summary>
public class DomainException(string message) : Exception(message);

public static class Markets
{
    // Six APAC markets, each settles in its own currency.
    public static readonly IReadOnlyDictionary<string, string> CurrencyByMarket = new Dictionary<string, string>
    {
        ["MY"] = "MYR", ["SG"] = "SGD", ["HK"] = "HKD",
        ["TH"] = "THB", ["ID"] = "IDR", ["PH"] = "PHP",
    };
}

public class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    /// <summary>Market the staff member works in (null for claimants).</summary>
    public string? Market { get; set; }
    /// <summary>Max amount a handler may approve alone. Above this, a manager must approve.</summary>
    public decimal AuthorityLimit { get; set; }
}

public class Policy
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string PolicyNumber { get; set; } = "";
    public Guid HolderUserId { get; set; }           // who owns this policy
    public ClaimType ProductType { get; set; }       // motor or property cover
    public string Market { get; set; } = "";
    public string Currency { get; set; } = "";
    public decimal SumInsured { get; set; }          // max we will ever pay
    public decimal Excess { get; set; }              // customer pays this part first
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string InsuredItem { get; set; } = "";    // e.g. "Perodua Myvi WXY 1234"
}

public class ClaimActivity
{
    public long Id { get; set; }
    public Guid ClaimId { get; set; }
    public DateTime At { get; set; }
    public Guid ActorId { get; set; }
    public string ActorName { get; set; } = "";
    public string Action { get; set; } = "";     // e.g. "Claim approved"
    public string? Detail { get; set; }          // e.g. "MYR 3,200.00"
    /// <summary>Internal notes (e.g. reserve changes) are hidden from the claimant.</summary>
    public bool IsInternal { get; set; }
}

public class InformationRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClaimId { get; set; }
    public string Question { get; set; } = "";
    public Guid RequestedById { get; set; }
    public DateTime RequestedAt { get; set; }
    public string? Response { get; set; }
    public DateTime? RespondedAt { get; set; }
    public bool IsOpen => RespondedAt is null;   // computed, not stored
}

/// <summary>
/// "Something happened to a claim." Collected on the Claim, saved with it,
/// then published to Kafka (topic: claims.events) in Step 6.
/// </summary>
public sealed record ClaimEvent(
    Guid EventId,          // unique - lets consumers ignore duplicates
    string Type,           // e.g. "ClaimApproved"
    int SchemaVersion,     // lets the message format evolve safely
    Guid ClaimId,
    string ClaimNumber,
    Guid ClaimantId,
    Guid? HandlerId,
    string Market,
    DateTime OccurredAt,
    Dictionary<string, object?> Data);   // event-specific details (amount, reason...)

public static class ClaimEventTypes
{
    public const string Submitted = "ClaimSubmitted";
    public const string Assigned = "ClaimAssigned";
    public const string InformationRequested = "InformationRequested";
    public const string InformationProvided = "InformationProvided";
    public const string ReserveChanged = "ReserveChanged";
    public const string Approved = "ClaimApproved";
    public const string Rejected = "ClaimRejected";
    public const string Settled = "ClaimSettled";
}