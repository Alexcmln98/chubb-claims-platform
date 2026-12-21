import { inject, Service } from '@angular/core';
import { HttpClient, HttpHeaders, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import {
  AppNotification, ClaimDetail, ClaimStatus, ClaimSummary, Exposure, Handler, PagedResult, Policy,
  SubmitClaimRequest, User, Workload,
} from './models';

export interface ClaimQuery {
  status?: ClaimStatus | ''; scope?: 'mine' | 'unassigned' | 'all'; market?: string; search?: string;
  openOnly?: boolean; page?: number; pageSize?: number;
}

/** Thin typed wrapper over the REST API. One method per endpoint, no business logic. */
@Service()
export class ApiService {
  private http = inject(HttpClient);

  demoUsers(): Observable<User[]> { return this.http.get<User[]>('/api/auth/demo-users'); }
  myPolicies(): Observable<Policy[]> { return this.http.get<Policy[]>('/api/policies/mine'); }

  claims(q: ClaimQuery = {}): Observable<PagedResult<ClaimSummary>> {
    let params = new HttpParams();
    Object.entries(q).forEach(([k, v]) => { if (v !== undefined && v !== '' && v !== null) params = params.set(k, String(v)); });
    return this.http.get<PagedResult<ClaimSummary>>('/api/claims', { params });
  }
  claim(id: string): Observable<ClaimDetail> { return this.http.get<ClaimDetail>(`/api/claims/${id}`); }

  /** The idempotency key is generated once per form, so a double-click or retry can't create two claims. */
  submitClaim(req: SubmitClaimRequest, idempotencyKey: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>('/api/claims', req, { headers: new HttpHeaders({ 'Idempotency-Key': idempotencyKey }) });
  }
  respond(id: string, requestId: string, response: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`/api/claims/${id}/information-requests/${requestId}/response`, { response });
  }

  assign(id: string, handlerId: string | null = null): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`/api/claims/${id}/assign`, { handlerId });
  }
  requestInfo(id: string, question: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`/api/claims/${id}/information-requests`, { question });
  }
  setReserve(id: string, amount: number, reason: string): Observable<ClaimDetail> {
    return this.http.put<ClaimDetail>(`/api/claims/${id}/reserve`, { amount, reason });
  }
  approve(id: string, amount: number, note: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`/api/claims/${id}/approve`, { amount, note });
  }
  reject(id: string, reason: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`/api/claims/${id}/reject`, { reason });
  }
  settle(id: string, paymentReference: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`/api/claims/${id}/settle`, { paymentReference });
  }

  handlers(): Observable<Handler[]> { return this.http.get<Handler[]>('/api/staff/handlers'); }
  workload(market?: string): Observable<Workload> {
    return this.http.get<Workload>('/api/dashboard/workload', { params: market ? { market } : {} });
  }
  exposure(market?: string): Observable<Exposure> {
    return this.http.get<Exposure>('/api/dashboard/exposure', { params: market ? { market } : {} });
  }

  notifications(): Observable<AppNotification[]> { return this.http.get<AppNotification[]>('/api/notifications'); }
  readAllNotifications(): Observable<void> { return this.http.post<void>('/api/notifications/read-all', {}); }
}
