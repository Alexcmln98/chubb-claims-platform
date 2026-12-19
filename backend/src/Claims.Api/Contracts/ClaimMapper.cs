using Claims.Domain;

namespace Claims.Api.Contracts;

/// <summary>Turns domain objects into DTOs. Staff-only data is stripped for claimants HERE, on the server.</summary>
public static class ClaimMapper
{
    public static int AgeDays(this Claim c, DateTime now) => (int)((c.ClosedAt ?? now) - c.SubmittedAt).TotalDays;

    public static ClaimSummaryDto ToSummary(this Claim c, AppUser viewer, DateTime now) => new(
        c.Id, c.ClaimNumber, c.Type, c.Status, c.Market, c.Currency, c.ClaimantName, c.AssignedHandlerName,
        c.IncidentDate, c.SubmittedAt, c.UpdatedAt, c.EstimatedLoss,
        viewer.Role == UserRole.Claimant ? null : c.Reserve,
        c.AgeDays(now), c.Status == ClaimStatus.AwaitingInformation);

    public static ClaimDetailDto ToDetail(this Claim c, AppUser viewer)
    {
        var staff = viewer.Role != UserRole.Claimant;
        return new ClaimDetailDto(
            c.Id, c.ClaimNumber, c.PolicyNumber, c.Type, c.Status, c.Market, c.Currency, c.ClaimantName,
            c.AssignedHandlerId, c.AssignedHandlerName, c.IncidentDate, c.IncidentLocation, c.Description,
            c.EstimatedLoss, c.SumInsured, c.Excess,
            staff ? c.Reserve : null, c.ApprovedAmount, c.PaidAmount, c.DecisionReason, c.PaymentReference,
            c.SubmittedAt, c.DecidedAt, c.ClosedAt, c.UpdatedAt, c.Version,
            c.InformationRequests.OrderBy(r => r.RequestedAt)
                .Select(r => new InformationRequestDto(r.Id, r.Question, r.RequestedAt, r.Response, r.RespondedAt)).ToList(),
            c.Activities.Where(a => staff || !a.IsInternal)
                .OrderByDescending(a => a.At).ThenByDescending(a => a.Id)
                .Select(a => new ActivityDto(a.At, a.ActorName, a.Action, a.Detail)).ToList(),
            AllowedActions(c, viewer));
    }

    /// <summary>
    /// Which buttons this user should see. A HINT for the UI only - the domain still
    /// re-checks every command, so a hacked UI can't bypass the rules.
    /// </summary>
    public static IReadOnlyList<string> AllowedActions(Claim c, AppUser u)
    {
        var actions = new List<string>();
        if (u.Role == UserRole.Claimant)
        {
            if (u.Id == c.ClaimantId && c.Status == ClaimStatus.AwaitingInformation) actions.Add("respond");
            return actions;
        }

        var isManager = u.Role == UserRole.Manager;
        var isOwner = c.AssignedHandlerId == u.Id;
        if (c.Status == ClaimStatus.Submitted && c.AssignedHandlerId is null && (isManager || u.Market == c.Market))
            actions.Add("pickup");
        if (isManager && c.Status is ClaimStatus.Submitted or ClaimStatus.InReview or ClaimStatus.AwaitingInformation)
            actions.Add("assign");
        if (!(isOwner || isManager)) return actions;

        switch (c.Status)
        {
            case ClaimStatus.InReview:            actions.AddRange(["requestInfo", "setReserve", "approve", "reject"]); break;
            case ClaimStatus.AwaitingInformation: actions.AddRange(["setReserve", "reject"]); break;
            case ClaimStatus.Approved:            actions.Add("settle"); break;
        }
        return actions;
    }
}