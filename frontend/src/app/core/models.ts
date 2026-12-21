// API contract - mirrors backend/src/Claims.Api/Contracts/Dtos.cs.
// Source of truth is the backend's OpenAPI doc (/swagger/v1/swagger.json). Next step: generate
// these with openapi-typescript in CI so the two can't drift (see docs/ARCHITECTURE.md).

export type ClaimType = 'Motor' | 'Property';
export type ClaimStatus = 'Submitted' | 'InReview' | 'AwaitingInformation' | 'Approved' | 'Rejected' | 'Settled';
export type UserRole = 'Claimant' | 'Handler' | 'Manager';
export type ClaimAction = 'respond' | 'pickup' | 'assign' | 'requestInfo' | 'setReserve' | 'approve' | 'reject' | 'settle';

export interface User {
  id: string; email: string; displayName: string; role: UserRole; market: string | null; authorityLimit: number;
}
export interface LoginResponse { token: string; expiresAt: string; user: User; }

export interface Policy {
  id: string; policyNumber: string; productType: ClaimType; market: string; currency: string;
  sumInsured: number; excess: number; startDate: string; endDate: string; insuredItem: string;
}

export interface SubmitClaimRequest {
  policyId: string; type: ClaimType; incidentDate: string; incidentLocation: string;
  description: string; estimatedLoss: number;
}

export interface ClaimSummary {
  id: string; claimNumber: string; type: ClaimType; status: ClaimStatus; market: string; currency: string;
  claimantName: string; assignedHandlerName: string | null; incidentDate: string; submittedAt: string;
  updatedAt: string; estimatedLoss: number; reserve: number | null; ageDays: number; hasOpenInfoRequest: boolean;
}

export interface Activity { at: string; actorName: string; action: string; detail: string | null; }
export interface InformationRequest {
  id: string; question: string; requestedAt: string; response: string | null; respondedAt: string | null;
}

export interface ClaimDetail {
  id: string; claimNumber: string; policyNumber: string; type: ClaimType; status: ClaimStatus;
  market: string; currency: string; claimantName: string; assignedHandlerId: string | null;
  assignedHandlerName: string | null; incidentDate: string; incidentLocation: string; description: string;
  estimatedLoss: number; sumInsured: number; excess: number;
  reserve: number | null; approvedAmount: number | null; paidAmount: number | null;
  decisionReason: string | null; paymentReference: string | null;
  submittedAt: string; decidedAt: string | null; closedAt: string | null; updatedAt: string; version: number;
  informationRequests: InformationRequest[]; activity: Activity[]; allowedActions: ClaimAction[];
}

export interface PagedResult<T> { items: T[]; total: number; page: number; pageSize: number; }
export interface Handler { id: string; displayName: string; market: string | null; authorityLimit: number; openClaims: number; }

export interface MoneyByCurrency { currency: string; amount: number; }
export interface HandlerWorkload {
  handlerId: string; handlerName: string; market: string | null; open: number; inReview: number;
  awaitingInformation: number; approvedUnpaid: number; oldestOpenDays: number; reserve: MoneyByCurrency[];
  closedLast30Days: number; avgDaysToDecision: number | null;
}
export interface Workload {
  unassigned: number; slaBreaches: number; oldestUnassignedDays: number;
  byStatus: Record<string, number>; ageing: { bucket: string; count: number }[]; handlers: HandlerWorkload[];
}
export interface ExposureLine {
  market: string; type: ClaimType; currency: string; openClaims: number; outstandingReserve: number; approvedUnpaid: number;
}
export interface Exposure { asAt: string; totalByCurrency: MoneyByCurrency[]; lines: ExposureLine[]; largestOpen: ClaimSummary[]; }

export interface AppNotification { id: string; claimId: string; claimNumber: string; message: string; createdAt: string; isRead: boolean; }

/** RFC 7807 shape returned by the API on every error. */
export interface ProblemDetails { title?: string; status?: number; detail?: string; errors?: Record<string, string[]>; }

export const STATUS_LABEL: Record<ClaimStatus, string> = {
  Submitted: 'Submitted', InReview: 'In review', AwaitingInformation: 'Awaiting information',
  Approved: 'Approved', Rejected: 'Rejected', Settled: 'Settled',
};
