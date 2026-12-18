import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import {
  EventDetails, EventDetailsInput, EventFilter, EventPageResult, GateStaffMember, MyEvent, MyEventSummary,
  SeatMap, SectionLayout, TicketCategoriesInput, Venue, VenueInput, VenueSummary,
} from './catalog.models';

/** Calls the Catalog module of the API. */
@Injectable({ providedIn: 'root' })
export class CatalogService {
  private readonly http = inject(HttpClient);

  events(filter: EventFilter, page: number): Observable<EventPageResult> {
    let params = new HttpParams().set('page', page).set('pageSize', 20);
    for (const [key, value] of Object.entries(filter)) {
      if (value) {
        params = params.set(key, value);
      }
    }
    return this.http.get<EventPageResult>('/api/events', { params });
  }

  event(id: string): Observable<EventDetails> {
    return this.http.get<EventDetails>(`/api/events/${id}`);
  }

  seatMap(id: string): Observable<SeatMap> {
    return this.http.get<SeatMap>(`/api/events/${id}/seat-map`);
  }

  myVenues(): Observable<VenueSummary[]> {
    return this.http.get<{ venues: VenueSummary[] }>('/api/venues').pipe(map((r) => r.venues));
  }

  venue(id: string): Observable<Venue> {
    return this.http.get<Venue>(`/api/venues/${id}`);
  }

  createVenue(venue: VenueInput): Observable<{ venueId: string }> {
    return this.http.post<{ venueId: string }>('/api/venues', venue);
  }

  saveLayout(venueId: string, version: number, sections: SectionLayout[]): Observable<{ version: number; seatCount: number }> {
    return this.http.put<{ version: number; seatCount: number }>(`/api/venues/${venueId}/layout`, { version, sections });
  }

  myEvents(): Observable<MyEventSummary[]> {
    return this.http.get<{ events: MyEventSummary[] }>('/api/my/events').pipe(map((r) => r.events));
  }

  myEvent(id: string): Observable<MyEvent> {
    return this.http.get<MyEvent>(`/api/my/events/${id}`);
  }

  createEvent(venueId: string, details: EventDetailsInput): Observable<{ eventId: string }> {
    return this.http.post<{ eventId: string }>('/api/events', { venueId, ...details });
  }

  updateEvent(id: string, details: EventDetailsInput): Observable<void> {
    return this.http.put<void>(`/api/events/${id}`, details);
  }

  setCategories(id: string, input: TicketCategoriesInput): Observable<void> {
    return this.http.put<void>(`/api/events/${id}/ticket-categories`, input);
  }

  publish(id: string, salesOpenAt: string): Observable<void> {
    return this.http.post<void>(`/api/events/${id}/publish`, { salesOpenAt });
  }

  changeSalesOpening(id: string, salesOpenAt: string): Observable<void> {
    return this.http.put<void>(`/api/events/${id}/sales-opening`, { salesOpenAt });
  }

  cancel(id: string): Observable<void> {
    return this.http.post<void>(`/api/events/${id}/cancel`, {});
  }

  gateStaff(id: string): Observable<GateStaffMember[]> {
    return this.http.get<{ gateStaff: GateStaffMember[] }>(`/api/events/${id}/gate-staff`).pipe(map((r) => r.gateStaff));
  }

  assignGateStaff(id: string, email: string): Observable<void> {
    return this.http.post<void>(`/api/events/${id}/gate-staff`, { email });
  }

  removeGateStaff(id: string, userId: string): Observable<void> {
    return this.http.delete<void>(`/api/events/${id}/gate-staff/${userId}`);
  }
}
