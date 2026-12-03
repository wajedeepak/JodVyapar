import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, tap } from 'rxjs';

import { environment } from '../../../environments/environment';
import { AuthService } from '../auth/auth.service';
import { MyProfile, MyVerification, UpdateProfileRequest } from './profile.models';

/** /api/v1/profile. Adding a role lives on AuthService.addRole, because it replaces the session. */
@Injectable({ providedIn: 'root' })
export class ProfileService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly baseUrl = `${environment.apiBaseUrl}/profile`;

  getMine(): Observable<MyProfile> {
    return this.http.get<MyProfile>(`${this.baseUrl}/me`);
  }

  getVerification(): Observable<MyVerification> {
    return this.http.get<MyVerification>(`${this.baseUrl}/me/documents`);
  }

  /** One file per call; the status becomes Pending. Returns the updated verification. */
  uploadDocument(file: File, documentType: string): Observable<MyVerification> {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('documentType', documentType);
    return this.http.post<MyVerification>(`${this.baseUrl}/me/documents`, form);
  }

  /** Pending or Rejected documents only. */
  deleteDocument(id: string): Observable<MyVerification> {
    return this.http.delete<MyVerification>(`${this.baseUrl}/me/documents/${encodeURIComponent(id)}`);
  }

  /** The user's own document file (private: never a public URL). */
  documentFile(id: string): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.baseUrl}/me/documents/${encodeURIComponent(id)}/file`, { observe: 'response', responseType: 'blob' });
  }

  /** Saves and refreshes the cached user (name, company) so the shell shows the change at once. */
  updateMine(request: UpdateProfileRequest): Observable<MyProfile> {
    return this.http.put<MyProfile>(`${this.baseUrl}/me`, request).pipe(
      tap((profile) =>
        this.auth.updateCachedUser({ fullName: profile.fullName, companyName: profile.company?.companyName ?? null }),
      ),
    );
  }
}
