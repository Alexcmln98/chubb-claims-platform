namespace Claims.Domain;

/// <summary>
/// The Claim aggregate. ALL status changes go through methods on this class,
/// so the state machine lives in one place and is unit-testable without a database.
///
///   Submitted --assign--> InReview --request info--> AwaitingInformation
///                            ^                               |
///                            +------- claimant responds -----+
///   InReview --approve--> Approved --settle--> Settled
///   InReview / AwaitingInformation --reject--> Rejected
/// </summary>
public class Claim
{
    // ---- Identity
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string ClaimNumber { get; private set; } = "";
    /// <summary>Client-generated Idempotency-Key - a retried submit returns the same claim instead of a duplicate.</summary>
    public string? SubmissionKey { get; private set; }

    // ---- Who and what
    public Guid PolicyId { get; private set; }
    public string PolicyNumber { get; private set; } = "";
    public Guid ClaimantId { get; private set; }
    public string ClaimantName { get; private set; } = "";
    public ClaimType Type { get; private set; }
    public string Market { get; private set; } = "";
    public string Currency { get; private set; } = "";

    // ---- The incident
    public DateTime IncidentDate { get; private set; }
    public string IncidentLocation { get; private set; } = "";
    public string Description { get; private set; } = "";
    public decimal EstimatedLoss { get; private set; }
    public decimal SumInsured { get; private set; }   // snapshot of the policy at submission
    public decimal Excess { get; private set; }

    // ---- Workflow
    public ClaimStatus Status { get; private set; }
    public Guid? AssignedHandlerId { get; private set; }
    public string? AssignedHandlerName { get; private set; }

    // ---- Money
    /// <summary>Outstanding reserve = what we expect still to pay. Sum of reserves on open claims = liability exposure.</summary>
    public decimal Reserve { get; private set; }
    public decimal? ApprovedAmount { get; private set; }
    public decimal? PaidAmount { get; private set; }
    public string? DecisionReason { get; private set; }
    public string? PaymentReference { get; private set; }

    // ---- Timestamps
    public DateTime SubmittedAt { get; private set; }
    public DateTime? AssignedAt { get; private set; }
    public DateTime? DecidedAt { get; private set; }
    public DateTime? ClosedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    /// <summary>Optimistic concurrency token - two handlers picking up the same claim: second one gets 409.</summary>
    public int Version { get; private set; }

    // ---- Children
    public List<ClaimActivity> Activities { get; private set; } = new();
    public List<InformationRequest> InformationRequests { get; private set; } = new();

    // ---- Events waiting to be published (not saved as columns)
    private readonly List<ClaimEvent> _events = new();
    public IReadOnlyList<ClaimEvent> PendingEvents => _events;
    public void ClearEvents() => _events.Clear();

    public static readonly ClaimStatus[] OpenStatuses =
        { ClaimStatus.Submitted, ClaimStatus.InReview, ClaimStatus.AwaitingInformation, ClaimStatus.Approved };

    public bool IsOpen => OpenStatuses.Contains(Status);

    private Claim() { } // used by EF Core when loading from the database

        // ---------------------------------------------------------------- Submit
    public static Claim Submit(Policy policy, AppUser claimant, ClaimType type, DateTime incidentDate,
        string location, string description, decimal estimatedLoss, DateTime now, string? submissionKey = null)
    {
        // 1. Rules
        if (policy.HolderUserId != claimant.Id) throw new DomainException("You can only claim on your own policy.");
        if (policy.ProductType != type) throw new DomainException($"Policy {policy.PolicyNumber} does not cover {type} claims.");
        if (incidentDate.Date > now.Date) throw new DomainException("Incident date cannot be in the future.");
        if (incidentDate.Date < policy.StartDate.Date || incidentDate.Date > policy.EndDate.Date)
            throw new DomainException("Incident date is outside the policy period.");
        if (string.IsNullOrWhiteSpace(description)) throw new DomainException("Description is required.");
        if (estimatedLoss <= 0) throw new DomainException("Estimated loss must be greater than zero.");

        // 2. State
        var claim = new Claim
        {
            ClaimNumber = $"CLM-{policy.Market}-{now:yyMMdd}-{Random.Shared.Next(100000, 999999)}",
            SubmissionKey = submissionKey,
            PolicyId = policy.Id,
            PolicyNumber = policy.PolicyNumber,
            ClaimantId = claimant.Id,
            ClaimantName = claimant.DisplayName,
            Type = type,
            Market = policy.Market,
            Currency = policy.Currency,
            IncidentDate = incidentDate.Date,
            IncidentLocation = location.Trim(),
            Description = description.Trim(),
            EstimatedLoss = estimatedLoss,
            SumInsured = policy.SumInsured,
            Excess = policy.Excess,
            Status = ClaimStatus.Submitted,
            // Initial reserve: claimant's estimate, capped at sum insured. Handler refines it later.
            Reserve = Math.Min(estimatedLoss, policy.SumInsured),
            SubmittedAt = now,
            UpdatedAt = now,
        };

        // 3. Audit  + 4. Event
        claim.Log(now, claimant, "Claim submitted", $"Estimated loss {claim.Currency} {estimatedLoss:N2}");
        claim.Raise(ClaimEventTypes.Submitted, now, new() { ["estimatedLoss"] = estimatedLoss, ["type"] = type.ToString() });
        return claim;
    }

        // ---------------------------------------------------------------- Assign / pick up
    public void Assign(AppUser handler, AppUser actor, DateTime now)
    {
        if (handler.Role == UserRole.Claimant) throw new DomainException("Claims can only be assigned to staff.");
        if (actor.Role != UserRole.Manager && actor.Id != handler.Id)
            throw new DomainException("Only a manager can assign claims to someone else.");
        if (Status is not (ClaimStatus.Submitted or ClaimStatus.InReview or ClaimStatus.AwaitingInformation))
            throw new DomainException($"Cannot assign a claim that is {Status}.");
        if (AssignedHandlerId is not null && AssignedHandlerId != handler.Id && actor.Role != UserRole.Manager)
            throw new DomainException($"Claim is already assigned to {AssignedHandlerName}.");
        if (handler.Market != Market && actor.Role != UserRole.Manager)
            throw new DomainException($"Handler works in {handler.Market}, claim is in {Market}.");

        AssignedHandlerId = handler.Id;
        AssignedHandlerName = handler.DisplayName;
        AssignedAt ??= now;
        if (Status == ClaimStatus.Submitted) Status = ClaimStatus.InReview;
        Touch(now);
        Log(now, actor, "Assigned", $"Handler: {handler.DisplayName}");
        Raise(ClaimEventTypes.Assigned, now, new() { ["handlerName"] = handler.DisplayName });
    }

    // ---------------------------------------------------------------- Request more info
    public InformationRequest RequestInformation(AppUser actor, string question, DateTime now)
    {
        EnsureCanAct(actor);
        if (Status != ClaimStatus.InReview) throw new DomainException($"Cannot request information while {Status}.");
        if (string.IsNullOrWhiteSpace(question)) throw new DomainException("Question is required.");

        var req = new InformationRequest
        {
            ClaimId = Id, Question = question.Trim(), RequestedById = actor.Id, RequestedAt = now,
        };
        InformationRequests.Add(req);
        Status = ClaimStatus.AwaitingInformation;
        Touch(now);
        Log(now, actor, "Information requested", req.Question);
        Raise(ClaimEventTypes.InformationRequested, now, new() { ["requestId"] = req.Id, ["question"] = req.Question });
        return req;
    }

    // ---------------------------------------------------------------- Claimant responds
    public void ProvideInformation(AppUser claimant, Guid requestId, string response, DateTime now)
    {
        if (claimant.Id != ClaimantId) throw new DomainException("Only the claimant can respond.");
        if (Status != ClaimStatus.AwaitingInformation) throw new DomainException("No information is currently requested.");
        var req = InformationRequests.FirstOrDefault(r => r.Id == requestId)
                  ?? throw new DomainException("Information request not found.");
        if (!req.IsOpen) throw new DomainException("This request has already been answered.");
        if (string.IsNullOrWhiteSpace(response)) throw new DomainException("Response is required.");

        req.Response = response.Trim();
        req.RespondedAt = now;
        if (InformationRequests.All(r => !r.IsOpen)) Status = ClaimStatus.InReview;
        Touch(now);
        Log(now, claimant, "Information provided", req.Response);
        Raise(ClaimEventTypes.InformationProvided, now, new() { ["requestId"] = req.Id });
    }

        // ---------------------------------------------------------------- Reserve
    public void SetReserve(AppUser actor, decimal amount, string? reason, DateTime now)
    {
        EnsureCanAct(actor);
        if (!IsOpen || Status == ClaimStatus.Approved) throw new DomainException($"Cannot change reserve while {Status}.");
        if (amount < 0) throw new DomainException("Reserve cannot be negative.");
        if (amount > SumInsured) throw new DomainException($"Reserve cannot exceed sum insured ({Currency} {SumInsured:N2}).");

        var old = Reserve;
        Reserve = amount;
        Touch(now);
        Log(now, actor, "Reserve changed", $"{Currency} {old:N2} -> {amount:N2}. {reason}", isInternal: true);
        Raise(ClaimEventTypes.ReserveChanged, now, new() { ["old"] = old, ["new"] = amount });
    }

    // ---------------------------------------------------------------- Decide
    public void Approve(AppUser actor, decimal amount, string? note, DateTime now)
    {
        EnsureCanAct(actor);
        if (Status != ClaimStatus.InReview) throw new DomainException($"Cannot approve a claim that is {Status}.");
        if (amount <= 0) throw new DomainException("Approved amount must be greater than zero.");
        if (amount > SumInsured) throw new DomainException($"Approved amount exceeds sum insured ({Currency} {SumInsured:N2}).");
        if (actor.Role != UserRole.Manager && amount > actor.AuthorityLimit)
            throw new DomainException($"Amount exceeds your authority limit of {Currency} {actor.AuthorityLimit:N2}. Refer to a manager.");

        ApprovedAmount = amount;
        Reserve = amount;          // exposure now equals what we've committed to pay
        DecisionReason = note;
        DecidedAt = now;
        Status = ClaimStatus.Approved;
        Touch(now);
        Log(now, actor, "Claim approved", $"{Currency} {amount:N2}. {note}");
        Raise(ClaimEventTypes.Approved, now, new() { ["amount"] = amount });
    }

    public void Reject(AppUser actor, string reason, DateTime now)
    {
        EnsureCanAct(actor);
        if (Status is not (ClaimStatus.InReview or ClaimStatus.AwaitingInformation))
            throw new DomainException($"Cannot reject a claim that is {Status}.");
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException("A reason is required to reject a claim.");

        DecisionReason = reason.Trim();
        Reserve = 0;
        DecidedAt = now;
        ClosedAt = now;
        Status = ClaimStatus.Rejected;
        Touch(now);
        Log(now, actor, "Claim rejected", DecisionReason);
        Raise(ClaimEventTypes.Rejected, now, new() { ["reason"] = DecisionReason });
    }

        // ---------------------------------------------------------------- Settle
    public void Settle(AppUser actor, string paymentReference, DateTime now)
    {
        EnsureCanAct(actor);
        if (Status != ClaimStatus.Approved) throw new DomainException("Only approved claims can be settled.");
        if (string.IsNullOrWhiteSpace(paymentReference)) throw new DomainException("Payment reference is required.");

        PaidAmount = ApprovedAmount;
        PaymentReference = paymentReference.Trim();
        Reserve = 0;
        ClosedAt = now;
        Status = ClaimStatus.Settled;
        Touch(now);
        Log(now, actor, "Claim settled", $"Paid {Currency} {PaidAmount:N2}, ref {PaymentReference}");
        Raise(ClaimEventTypes.Settled, now, new() { ["amount"] = PaidAmount, ["paymentReference"] = PaymentReference });
    }

        // ---------------------------------------------------------------- helpers
    private void EnsureCanAct(AppUser actor)
    {
        if (actor.Role == UserRole.Claimant) throw new DomainException("Only claims staff can do this.");
        if (actor.Role == UserRole.Handler && AssignedHandlerId != actor.Id)
            throw new DomainException("Only the assigned handler (or a manager) can do this.");
    }

    private void Touch(DateTime now) { UpdatedAt = now; Version++; }

    private void Log(DateTime now, AppUser actor, string action, string? detail, bool isInternal = false) =>
        Activities.Add(new ClaimActivity
        {
            ClaimId = Id, At = now, ActorId = actor.Id, ActorName = actor.DisplayName,
            Action = action, Detail = detail, IsInternal = isInternal,
        });

    private void Raise(string type, DateTime now, Dictionary<string, object?> data)
    {
        data["currency"] = Currency;
        _events.Add(new ClaimEvent(Guid.NewGuid(), type, 1, Id, ClaimNumber, ClaimantId, AssignedHandlerId,
            Market, now, data));
    }
}