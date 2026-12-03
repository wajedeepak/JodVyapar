export type DealStatus = 'Open' | 'Finalized' | 'Declined' | 'Cancelled' | 'Expired';
export type OfferStatus = 'Pending' | 'Accepted' | 'Superseded' | 'Declined' | 'Expired' | 'Withdrawn';
export type DealRole = 'Buyer' | 'Seller';
export type DealAction = 'accept' | 'counter' | 'decline' | 'cancel';
export type DealBucket = 'needsMyAction' | 'waitingOnThem' | 'finalized' | 'closed';

export const DEAL_BUCKETS: readonly { value: DealBucket; label: string }[] = [
  { value: 'needsMyAction', label: 'Needs my action' },
  { value: 'waitingOnThem', label: 'Waiting on them' },
  { value: 'finalized', label: 'Finalized' },
  // The API bucket is still "closed" (declined, cancelled and expired deals).
  { value: 'closed', label: 'Declined and expired' },
];

/** What happened after finalization, as either party reported it. None = "Awaiting outcome". */
export type DealOutcomeStatus = 'None' | 'Completed' | 'FellThrough';

export const OUTCOME_REASON_MAX_LENGTH = 200;

/** The outcome of a Finalized deal. `canSet`: the viewer may set or change it (either party, last write wins). */
export interface DealOutcome {
  status: DealOutcomeStatus;
  reason: string | null;
  setBy: DealRole | null;
  isMine: boolean;
  setAt: string | null;
  canSet: boolean;
}

export const QUALITY_MAX_LENGTH = 200;
export const NOTE_MAX_LENGTH = 200;
export const REPORT_DETAILS_MAX_LENGTH = 500;

/** The product as it was when the quote was requested (later edits never change it). */
export interface DealProduct {
  productId: string;
  title: string;
  categoryName: string;
  unitSymbol: string;
  priceMin: number;
  priceMax: number | null;
  minOrderQty: number;
  imageUrl: string | null;
}

/** Name, company and contact details. Only present once a deal is Finalized. */
export interface ContactDetails {
  fullName: string;
  companyName: string;
  mobile: string;
  email: string;
  gstin: string | null;
  cityName: string;
  stateName: string;
}

/** The other party. Anonymous ("Seller in Pune, Maharashtra") until the deal is Finalized. */
export interface Counterparty {
  role: DealRole;
  cityName: string;
  stateName: string;
  isEmailVerified: boolean;
  isGstinVerified: boolean;
  memberSince: string;
  contact: ContactDetails | null;
  /** "GST provided" badge (the number only in `contact`, after finalization). */
  hasGstin: boolean;
  /** "Documents verified" badge. */
  isDocumentsVerified: boolean;
}

/** pricePerUnit null = "price open" (the buyer asked the seller to quote). */
export interface DealTerms {
  quantity: number;
  pricePerUnit: number | null;
  quality: string;
  total: number | null;
  isBelowMoq: boolean;
}

export interface DealOffer {
  id: string;
  sequence: number;
  offeredBy: DealRole;
  isMine: boolean;
  quantity: number;
  pricePerUnit: number | null;
  quality: string;
  note: string | null;
  isBelowMoq: boolean;
  status: OfferStatus;
  expiresAt: string;
  createdAt: string;
}

export interface DealSummary {
  id: string;
  dealNumber: string;
  status: DealStatus;
  myRole: DealRole;
  product: DealProduct;
  counterparty: Counterparty;
  currentTerms: DealTerms;
  isMyTurn: boolean;
  /** When the pending offer expires (open deals only). */
  expiresAt: string | null;
  lastActivityAt: string;
  createdAt: string;
  /** Finalized deals only; None otherwise. */
  outcome: DealOutcomeStatus;
}

export interface DealDetail extends Omit<DealSummary, 'outcome'> {
  deliveryStateName: string;
  deliveryCityName: string;
  /** yyyy-MM-dd */
  neededBy: string | null;
  counterCount: number;
  countersLeft: number;
  /** What the signed-in user may do now. The UI never works this out itself. */
  availableActions: DealAction[];
  offers: DealOffer[];
  agreed: DealTerms | null;
  finalizedAt: string | null;
  closedAt: string | null;
  outcome: DealOutcome;
}

export interface QuoteRequest {
  productId: string;
  quantity: number;
  targetPrice: number | null;
  quality: string;
  note: string | null;
  deliveryStateId: string;
  deliveryCityId: string;
  neededBy: string | null;
}

export interface QuoteRequestResult {
  /** True when the buyer already had an open deal for this product (nothing new was created). */
  existing: boolean;
  deal: DealDetail;
}

export interface CounterRequest {
  quantity: number;
  price: number;
  quality: string;
  note: string | null;
}

/** What "Request quote" needs to know about a product. */
export interface QuoteProduct {
  id: string;
  title: string;
  unitSymbol: string;
  priceMin: number;
  priceMax: number | null;
  minOrderQty: number;
}

export type ReportTargetType = 'Product' | 'Deal';
export type ReportReason = 'ContactDetails' | 'Misleading' | 'Spam' | 'Inappropriate' | 'Other';

export const REPORT_REASONS: readonly { value: ReportReason; label: string }[] = [
  { value: 'ContactDetails', label: 'Shares contact details' },
  { value: 'Misleading', label: 'Misleading or false' },
  { value: 'Spam', label: 'Spam' },
  { value: 'Inappropriate', label: 'Inappropriate' },
  { value: 'Other', label: 'Something else' },
];

/** ProblemDetails `code` values from the deal endpoints. */
export const DEAL_ERROR_CODES = {
  notYourTurn: 'DEAL_NOT_YOUR_TURN',
  closed: 'DEAL_CLOSED',
  counterLimit: 'COUNTER_LIMIT',
  priceRequired: 'PRICE_REQUIRED',
  offerExpired: 'OFFER_EXPIRED',
  changed: 'DEAL_CHANGED',
  quoteLimit: 'QUOTE_LIMIT',
  reportExists: 'REPORT_EXISTS',
} as const;
