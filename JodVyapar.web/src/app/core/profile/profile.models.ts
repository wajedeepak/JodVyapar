import { AbstractControl, ValidationErrors } from '@angular/forms';

import { UserRole } from '../auth/auth.models';

export type BusinessType = 'Farmer' | 'Individual' | 'Company' | 'Other';

export const BUSINESS_TYPES: readonly { value: BusinessType; label: string }[] = [
  { value: 'Farmer', label: 'Farmer or FPO' },
  { value: 'Individual', label: 'Individual or sole trader' },
  { value: 'Company', label: 'Company or firm' },
  { value: 'Other', label: 'Other' },
];

/** None until the first upload; Pending while an admin reviews; Approved shows "Documents verified". */
export type DocumentVerificationStatus = 'None' | 'Pending' | 'Approved' | 'Rejected';

/** GET/PUT /profile/me: the signed-in user's own profile, including private contact details. */
export interface MyProfile {
  id: string;
  fullName: string;
  email: string;
  roles: UserRole[];
  isEmailVerified: boolean;
  /** ISO timestamp (UTC). */
  memberSince: string;
  /** Null for Admin-only accounts that haven't added company details yet. */
  company: MyCompany | null;
}

export interface MyCompany {
  companyName: string;
  stateId: string;
  stateName: string;
  cityId: string;
  cityName: string;
  mobile: string;
  gstin: string | null;
  about: string | null;
  isMobileVerified: boolean;
  isGstinVerified: boolean;
  /** Null for users who registered before it was asked. */
  businessType: BusinessType | null;
  documentVerificationStatus: DocumentVerificationStatus;
}

/** Body of PUT /profile/me. Email and roles are read-only. */
export interface UpdateProfileRequest {
  fullName: string;
  companyName: string;
  mobile: string;
  stateId: string;
  cityId: string;
  gstin: string | null;
  about: string | null;
  /** Null leaves the stored value as it is. */
  businessType: BusinessType | null;
}

export type VerificationDocumentStatus = 'Pending' | 'Approved' | 'Rejected';

/** One of the accepted document types (never Aadhaar or PAN). */
export interface DocumentTypeOption {
  key: string;
  label: string;
}

/** One of the user's own verification documents. The file is private (owner and admins only). */
export interface VerificationDocument {
  id: string;
  documentType: string;
  documentTypeLabel: string;
  originalFileName: string;
  contentType: string;
  sizeBytes: number;
  status: VerificationDocumentStatus;
  rejectionReason: string | null;
  reviewedAt: string | null;
  createdAt: string;
}

/** GET /profile/me/documents: status, documents and the rules for uploading. */
export interface MyVerification {
  status: DocumentVerificationStatus;
  /** Only when Rejected. */
  rejectionReason: string | null;
  documents: VerificationDocument[];
  documentTypes: DocumentTypeOption[];
  /** Pending plus approved documents allowed at once. */
  maxDocuments: number;
  maxMegabytes: number;
  /** "Don't upload Aadhaar. Use one of the documents listed." */
  hint: string;
}

/** ProblemDetails `code`s of the verification endpoints. */
export const VERIFICATION_ERROR_CODES = {
  alreadyVerified: 'ALREADY_VERIFIED',
  documentLimit: 'DOCUMENT_LIMIT',
  documentLocked: 'DOCUMENT_LOCKED',
  notPending: 'VERIFICATION_NOT_PENDING',
} as const;

/** Accepted uploads, checked in the browser before sending (the API checks the file's content too). */
export const DOCUMENT_CONTENT_TYPES = ['application/pdf', 'image/jpeg', 'image/png'];
export const DOCUMENT_ACCEPT = '.pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png';

/** ProblemDetails `code` when adding a role before company details exist. */
export const COMPANY_PROFILE_REQUIRED = 'COMPANY_PROFILE_REQUIRED';

/** Mirrors the API's format check (no checksum): state code, PAN, entity number, Z, check character. */
export const GSTIN_PATTERN = /^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$/;

export const MOBILE_PATTERN = /^[6-9]\d{9}$/;

export const GSTIN_MESSAGE = 'Please enter a valid 15-character GSTIN, for example 27ABCDE1234F1Z5.';

/** Optional GSTIN: blank is fine; otherwise the format check, ignoring case and spaces around it. Error key `gstin`. */
export function gstinValidator(control: AbstractControl<string>): ValidationErrors | null {
  const value = (control.value ?? '').trim().toUpperCase();
  return !value || GSTIN_PATTERN.test(value) ? null : { gstin: true };
}

/** A GSTIN as the API stores it, or null when blank. */
export function normalizeGstin(value: string): string | null {
  return value.trim().toUpperCase() || null;
}

export const ABOUT_MAX_LENGTH = 500;
