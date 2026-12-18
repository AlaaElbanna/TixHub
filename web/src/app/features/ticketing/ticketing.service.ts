import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';

export interface Reservation {
  orderId: string;
  expiresAt: string;
  serverTime: string;
  total: number;
  currency: string;
}

export interface Order {
  id: string;
  eventId: string;
  eventTitle: string;
  status: string;
  total: number;
  currency: string;
  createdAt: string;
  expiresAt: string;
  serverTime: string;
  payment: string | null;
  paymentReason: string | null;
  refundAmount: number | null;
  refundStatus: string | null;
  seats: { seatId: string; label: string; price: number }[];
}

export interface Ticket {
  id: string;
  orderId: string;
  eventId: string;
  eventTitle: string;
  seat: string;
  code: string;
}

/** Calls the Ticketing module of the API. */
@Injectable({ providedIn: 'root' })
export class TicketingService {
  private readonly http = inject(HttpClient);

  reserve(eventId: string, seatIds: string[]): Observable<Reservation> {
    return this.http.post<Reservation>(`/api/events/${eventId}/reservations`, { seatIds });
  }

  release(orderId: string): Observable<void> {
    return this.http.delete<void>(`/api/reservations/${orderId}`);
  }

  /** Answers 200 when the payment is settled and 202 while the gateway has not answered. */
  pay(orderId: string): Observable<{ status: string; reason: string | null }> {
    return this.http.post<{ status: string; reason: string | null }>(`/api/orders/${orderId}/payment`, {});
  }

  /** Cancels a confirmed order. Refused within 48 hours of the event. */
  cancel(orderId: string): Observable<{ status: string; refundAmount: number; refundStatus: string }> {
    return this.http.post<{ status: string; refundAmount: number; refundStatus: string }>(`/api/orders/${orderId}/cancellation`, {});
  }

  orders(): Observable<Order[]> {
    return this.http.get<{ orders: Order[] }>('/api/orders').pipe(map((r) => r.orders));
  }

  order(id: string): Observable<Order> {
    return this.http.get<Order>(`/api/orders/${id}`);
  }

  tickets(): Observable<Ticket[]> {
    return this.http.get<{ tickets: Ticket[] }>('/api/tickets').pipe(map((r) => r.tickets));
  }

  cancellationProgress(eventId: string): Observable<CancellationProgress> {
    return this.http.get<CancellationProgress>(`/api/my/events/${eventId}/cancellation`);
  }

  retryRefunds(eventId: string): Observable<{ retried: number }> {
    return this.http.post<{ retried: number }>(`/api/my/events/${eventId}/cancellation/retry`, {});
  }

  waitlist(eventId: string): Observable<WaitlistStatus> {
    return this.http.get<WaitlistStatus>(`/api/events/${eventId}/waitlist`);
  }

  joinWaitlist(eventId: string, seats: number, acceptFewer: boolean): Observable<WaitlistStatus> {
    return this.http.post<WaitlistStatus>(`/api/events/${eventId}/waitlist`, { seats, acceptFewer });
  }

  leaveWaitlist(eventId: string): Observable<void> {
    return this.http.delete<void>(`/api/events/${eventId}/waitlist`);
  }

  /** The PDF needs the access token too, so it is fetched as a file. */
  pdf(orderId: string): Observable<Blob> {
    return this.http.get(`/api/orders/${orderId}/tickets.pdf`, { responseType: "blob" });
  }

  /** The QR code needs the access token, which an img tag cannot send, so it is fetched as a file. */
  qr(ticketId: string): Observable<Blob> {
    return this.http.get(`/api/tickets/${ticketId}/qr`, { responseType: 'blob' });
  }
}

export interface CancellationProgress {
  status: string;
  total: number;
  refunded: number;
  pending: number;
  failed: number;
  failures: { orderId: string; amount: number; attempts: number; lastError: string | null }[];
}

export interface WaitlistStatus {
  status: string;
  seats: number;
  acceptFewer: boolean;
  position: number | null;
  offerOrderId: string | null;
  offerExpiresAt: string | null;
}
