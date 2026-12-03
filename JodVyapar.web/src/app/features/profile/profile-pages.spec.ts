import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { FormGroup } from '@angular/forms';
import { MatDialog } from '@angular/material/dialog';
import { Router, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { vi } from 'vitest';

import { environment } from '../../../environments/environment';
import { MyProfile } from '../../core/profile/profile.models';
import { storeTestSession, TEST_USER_ID } from '../../testing/session';
import { EditProfilePage } from './edit-profile-page';

const api = environment.apiBaseUrl;

const myProfile: MyProfile = {
  id: TEST_USER_ID,
  fullName: 'Asha Patel',
  email: 'asha@example.com',
  roles: ['Seller'],
  isEmailVerified: true,
  memberSince: '2026-01-10T00:00:00Z',
  company: {
    companyName: 'Patel Textiles',
    stateId: 's1',
    stateName: 'Maharashtra',
    cityId: 'c1',
    cityName: 'Pune',
    mobile: '9876543210',
    gstin: null,
    about: null,
    isMobileVerified: false,
    isGstinVerified: false,
    businessType: null,
    documentVerificationStatus: 'None',
  },
};

function configure() {
  localStorage.clear();
  storeTestSession(['Seller']);
  TestBed.configureTestingModule({
    providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
  });
}

describe('EditProfilePage', () => {
  beforeEach(configure);
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  function setup() {
    const fixture = TestBed.createComponent(EditProfilePage);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(`${api}/profile/me`).flush(myProfile);
    fixture.detectChanges();
    http.expectOne(`${api}/reference/states`).flush([{ id: 's1', name: 'Maharashtra', code: 'MH', isUnionTerritory: false }]);
    http.expectOne((r) => r.url === `${api}/reference/cities`).flush([{ id: 'c1', stateId: 's1', name: 'Pune' }]);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const page = fixture.componentInstance;
    const form = (page as unknown as { form: FormGroup }).form;
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const submit = () => {
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      fixture.detectChanges();
    };
    return { fixture, el, http, page, form, navigate, submit };
  }

  it('prefills the form, keeping the saved city', () => {
    const { form } = setup();
    expect(form.getRawValue()).toEqual({
      fullName: 'Asha Patel',
      mobile: '9876543210',
      companyName: 'Patel Textiles',
      stateId: 's1',
      cityId: 'c1',
      gstin: '',
      businessType: '',
      about: '',
    });
    expect(form.dirty).toBe(false);
  });

  it('validates mobile and GSTIN inline without calling the API', () => {
    const { fixture, el, form, submit } = setup();
    form.patchValue({ mobile: '12345', gstin: 'NOT-A-GSTIN' });
    fixture.detectChanges();

    submit();

    expect(el.textContent).toContain('Please enter a valid 10-digit Indian mobile number.');
    expect(el.textContent).toContain('Please enter a valid 15-character GSTIN');
  });

  it('saves trimmed values with an upper-case GSTIN, then returns to the profile', () => {
    const { http, form, navigate, submit } = setup();
    form.patchValue({ fullName: '  Asha P. Patel ', gstin: ' 27abcde1234f1z5 ', about: '  Cotton fabric.  ' });
    form.markAsDirty();

    submit();

    const request = http.expectOne(`${api}/profile/me`);
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({
      fullName: 'Asha P. Patel',
      companyName: 'Patel Textiles',
      mobile: '9876543210',
      stateId: 's1',
      cityId: 'c1',
      gstin: '27ABCDE1234F1Z5',
      about: 'Cotton fabric.',
      businessType: null,
    });
    request.flush({ ...myProfile, fullName: 'Asha P. Patel' });

    expect(navigate).toHaveBeenCalledWith(['/profile']);
  });

  it('shows server validation errors on the matching fields', () => {
    const { fixture, el, http, submit } = setup();

    submit();
    http
      .expectOne(`${api}/profile/me`)
      .flush({ errors: { cityId: ['Please choose a city in the selected state.'] } }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(el.textContent).toContain('Please choose a city in the selected state.');
  });

  it('asks before leaving with unsaved changes', async () => {
    const { form, page } = setup();
    expect(await page.confirmLeave()).toBe(true);

    form.patchValue({ about: 'Changed' });
    form.markAsDirty();
    const dialog = TestBed.inject(MatDialog);
    const open = vi.spyOn(dialog, 'open').mockReturnValue({ afterClosed: () => of(false) } as never);

    expect(await page.confirmLeave()).toBe(false);
    expect(open).toHaveBeenCalled();
  });
});
