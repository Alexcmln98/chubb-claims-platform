using System.ComponentModel.DataAnnotations;
using Claims.Domain;
namespace Claims.Api.Contracts;


// ---------- What a list row shows (small)
public record ClaimSummaryDto(
    Guid Id, string ClaimNumber, ClaimType Type, ClaimStatus Status, string Market, string Currency,
    string ClaimantName, string? AssignedHandlerName, DateTime IncidentDate, DateTime SubmittedAt,
    DateTime UpdatedAt, decimal EstimatedLoss, decimal? Reserve, int AgeDays, bool HasOpenInfoRequest);

// ---------- What the claim page shows (full)
public record ActivityDto(DateTime At, string ActorName, string Action, string? Detail);

public record InformationRequestDto(Guid Id, string Question, DateTime RequestedAt, string? Response, DateTime? RespondedAt);

public record ClaimDetailDto(
    Guid Id, string ClaimNumber, string PolicyNumber, ClaimType Type, ClaimStatus Status, string Market, string Currency,
    string ClaimantName, Guid? AssignedHandlerId, string? AssignedHandlerName,
    DateTime IncidentDate, string IncidentLocation, string Description,
    decimal EstimatedLoss, decimal SumInsured, decimal Excess,
    decimal? Reserve, decimal? ApprovedAmount, decimal? PaidAmount, string? DecisionReason, string? PaymentReference,
    DateTime SubmittedAt, DateTime? DecidedAt, DateTime? ClosedAt, DateTime UpdatedAt, int Version,
    IReadOnlyList<InformationRequestDto> InformationRequests,
    IReadOnlyList<ActivityDto> Activity);

// ---------- Paging wrapper
public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

// ---------- Auth
public record LoginRequest([Required, EmailAddress] string Email, [Required] string Password);
public record UserDto(Guid Id, string Email, string DisplayName, UserRole Role, string? Market, decimal AuthorityLimit);
public record LoginResponse(string Token, DateTime ExpiresAt, UserDto User);