import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';

export interface GateEvent {
  id: string;
  title: string;
  startsAt: string;
  endsAt: string;
  state: string;
  venue: string;
}

export interface Admission {
  ticketId: string;
  seatLabel: string;
  eventTitle: string;
  admittedAt: string;
  gate: string;
}

export interface Attendance {
  validTickets: number;
  admitted: number;
  rejectedScans: number;
  gates: { gate: string; admitted: number }[];
  at: string;
}

/** F13: scanning tickets at the gate, and the organizer's live attendance. */
@Injectable({ providedIn: 'root' })
export class CheckInService {
  private readonly http = inject(HttpClient);

  gateEvents(): Observable<GateEvent[]> {
    return this.http.get<{ events: GateEvent[] }>('/api/my/gate-events').pipe(map((r) => r.events));
  }

  scan(eventId: string, code: string, gate: string): Observable<Admission> {
    return this.http.post<Admission>(`/api/events/${eventId}/check-ins`, { code, gate });
  }

  attendance(eventId: string): Observable<Attendance> {
    return this.http.get<Attendance>(`/api/my/events/${eventId}/attendance`);
  }
}
