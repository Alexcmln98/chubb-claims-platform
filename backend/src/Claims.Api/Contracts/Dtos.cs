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
    IReadOnlyList<ActivityDto> Activity,
    IReadOnlyList<string> AllowedActions);

// ---------- Paging wrapper
public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

// ---------- Auth
public record LoginRequest([Required, EmailAddress] string Email, [Required] string Password);
public record UserDto(Guid Id, string Email, string DisplayName, UserRole Role, string? Market, decimal AuthorityLimit);
public record LoginResponse(string Token, DateTime ExpiresAt, UserDto User);

// ---------- Policies / staff
public record PolicyDto(Guid Id, string PolicyNumber, ClaimType ProductType, string Market, string Currency,
    decimal SumInsured, decimal Excess, DateTime StartDate, DateTime EndDate, string InsuredItem);

public record HandlerDto(Guid Id, string DisplayName, string? Market, decimal AuthorityLimit, int OpenClaims);

// ---------- Commands (what the client sends)
public record SubmitClaimRequest(
    [Required] Guid PolicyId,
    [Required] ClaimType Type,
    [Required] DateTime IncidentDate,
    [Required, MaxLength(200)] string IncidentLocation,
    [Required, MaxLength(4000)] string Description,
    [Range(0.01, 100_000_000)] decimal EstimatedLoss);

public record AssignRequest(Guid? HandlerId);           // null = assign to me ("pick up")
public record RequestInformationRequest([Required, MaxLength(2000)] string Question);
public record ProvideInformationRequest([Required, MaxLength(4000)] string Response);
public record SetReserveRequest([Range(0, 100_000_000)] decimal Amount, [MaxLength(500)] string? Reason);
public record ApproveRequest([Range(0.01, 100_000_000)] decimal Amount, [MaxLength(1000)] string? Note);
public record RejectRequest([Required, MaxLength(1000)] string Reason);
public record SettleRequest([Required, MaxLength(100)] string PaymentReference);
// ---------- Notifications
public record NotificationDto(Guid Id, Guid ClaimId, string ClaimNumber, string Message, DateTime CreatedAt, bool IsRead);

// ---------- Dashboards
public record MoneyByCurrency(string Currency, decimal Amount);

public record HandlerWorkloadDto(Guid HandlerId, string HandlerName, string? Market, int Open, int InReview,
    int AwaitingInformation, int ApprovedUnpaid, int OldestOpenDays, IReadOnlyList<MoneyByCurrency> Reserve,
    int ClosedLast30Days, double? AvgDaysToDecision);

public record AgeingBucketDto(string Bucket, int Count);

public record WorkloadDto(int Unassigned, int SlaBreaches, int OldestUnassignedDays,
    IReadOnlyDictionary<string, int> ByStatus, IReadOnlyList<AgeingBucketDto> Ageing,
    IReadOnlyList<HandlerWorkloadDto> Handlers);

public record ExposureLineDto(string Market, ClaimType Type, string Currency, int OpenClaims,
    decimal OutstandingReserve, decimal ApprovedUnpaid);

public record ExposureDto(DateTime AsAt, IReadOnlyList<MoneyByCurrency> TotalByCurrency,
    IReadOnlyList<ExposureLineDto> Lines, IReadOnlyList<ClaimSummaryDto> LargestOpen);