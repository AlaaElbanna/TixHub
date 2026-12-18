import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';

export interface UserSummary {
  id: string;
  email: string;
  fullName: string;
  roles: string[];
}

/** Calls the admin endpoints of the Identity module. Used by this screen only. */
@Injectable({ providedIn: 'root' })
export class AdminUsersService {
  private readonly http = inject(HttpClient);

  search(email: string): Observable<UserSummary[]> {
    return this.http
      .get<{ users: UserSummary[] }>('/api/admin/users', { params: { email } })
      .pipe(map((response) => response.users));
  }

  grantRole(userId: string, role: string): Observable<void> {
    return this.http.post<void>(`/api/admin/users/${userId}/roles`, { role });
  }
}
