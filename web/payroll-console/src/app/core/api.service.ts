import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';

@Injectable({ providedIn: 'root' })
export class Api {
  private http = inject(HttpClient);

  get<T>(url: string, query: Record<string, string | number | null | undefined> = {}): Promise<T> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) if (value !== null && value !== undefined && value !== '') params = params.set(key, value);
    return firstValueFrom(this.http.get<T>(`/api/v1/${url}`, { params }));
  }

  post<T>(url: string, body: unknown): Promise<T> {
    // a bare text value must still be sent as JSON
    return typeof body === 'string'
      ? firstValueFrom(this.http.post<T>(`/api/v1/${url}`, JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } }))
      : firstValueFrom(this.http.post<T>(`/api/v1/${url}`, body));
  }

  /** Stringified here so a bare boolean body is still sent as JSON. */
  put<T>(url: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.put<T>(`/api/v1/${url}`, JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } }));
  }

  delete(url: string): Promise<unknown> { return firstValueFrom(this.http.delete(`/api/v1/${url}`)); }

  upload<T>(url: string, form: FormData): Promise<T> { return firstValueFrom(this.http.post<T>(`/api/v1/${url}`, form)); }

  /** Fetched with the sign-in token, then handed to the browser as a file. */
  async download(url: string, name: string): Promise<void> {
    const blob = await firstValueFrom(this.http.get(`/api/v1/${url}`, { responseType: 'blob' }));
    const link = document.createElement('a');
    link.href = URL.createObjectURL(blob);
    link.download = name;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 10_000);
  }
}
