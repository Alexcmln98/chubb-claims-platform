using Claims.Domain;

namespace Claims.Api.Contracts;

/// <summary>Turns domain objects into DTOs. The only place that knows both shapes.</summary>
public static class ClaimMapper
{
    public static int AgeDays(this Claim c, DateTime now) => (int)((c.ClosedAt ?? now) - c.SubmittedAt).TotalDays;

    public static ClaimSummaryDto ToSummary(this Claim c, DateTime now) => new(
        c.Id, c.ClaimNumber, c.Type, c.Status, c.Market, c.Currency, c.ClaimantName, c.AssignedHandlerName,
        c.IncidentDate, c.SubmittedAt, c.UpdatedAt, c.EstimatedLoss, c.Reserve,
        c.AgeDays(now), c.Status == ClaimStatus.AwaitingInformation);

    public static ClaimDetailDto ToDetail(this Claim c) => new(
        c.Id, c.ClaimNumber, c.PolicyNumber, c.Type, c.Status, c.Market, c.Currency, c.ClaimantName,
        c.AssignedHandlerId, c.AssignedHandlerName, c.IncidentDate, c.IncidentLocation, c.Description,
        c.EstimatedLoss, c.SumInsured, c.Excess,
        c.Reserve, c.ApprovedAmount, c.PaidAmount, c.DecisionReason, c.PaymentReference,
        c.SubmittedAt, c.DecidedAt, c.ClosedAt, c.UpdatedAt, c.Version,
        c.InformationRequests.OrderBy(r => r.RequestedAt)
            .Select(r => new InformationRequestDto(r.Id, r.Question, r.RequestedAt, r.Response, r.RespondedAt)).ToList(),
        c.Activities.OrderByDescending(a => a.At).ThenByDescending(a => a.Id)
            .Select(a => new ActivityDto(a.At, a.ActorName, a.Action, a.Detail)).ToList());
}