import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface Sales {
  eventId: string;
  title: string;
  currency: string;
  ticketsSold: number;
  revenue: number;
  asOf: string;
  categories: { categoryId: string; name: string; sold: number; revenue: number }[];
  days: { date: string; sold: number; revenue: number }[];
}

/** Calls the Reporting module of the API. */
@Injectable({ providedIn: 'root' })
export class SalesService {
  private readonly http = inject(HttpClient);

  sales(eventId: string): Observable<Sales> {
    return this.http.get<Sales>(`/api/my/events/${eventId}/sales`);
  }
}
