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
            c.Activities.Where(a => staff || !a.IsInternal)          // claimants don't see internal notes
                .OrderByDescending(a => a.At).ThenByDescending(a => a.Id)
                .Select(a => new ActivityDto(a.At, a.ActorName, a.Action, a.Detail)).ToList());
    }
}