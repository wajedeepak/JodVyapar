import type { DealOutcomeStatus, DealProduct, DealTerms } from '../deals/deal.models';
import type { BusinessType, DocumentVerificationStatus, VerificationDocument } from '../profile/profile.models';
import type { ProductImage } from '../listings/listing.models';

/** Whole days in India time, inclusive (yyyy-MM-dd). */
export interface DateRange {
  from: string;
  to: string;
}

// ===================== Metrics =====================

export interface PeriodFigures {
  registrations: number;
  registeredBuyers: number;
  registeredSellers: number;
  registeredBoth: number;
  verified: number;
  searches: number;
  quoteRequests: number;
  counterOffers: number;
  finalizedDeals: number;
  declinedDeals: number;
  cancelledDeals: number;
  expiredDeals: number;
  /** 0-1; null when no deal ended in the period. */
  finalizationRate: number | null;
}

export interface Totals {
  users: number;
  buyers: number;
  sellers: number;
  both: number;
  verifiedUsers: number;
  activeProducts: number;
  openDeals: number;
  openReports: number;
  /** Users whose verification documents wait for review. */
  pendingVerifications: number;
}

export interface Overview {
  from: string;
  to: string;
  previousFrom: string;
  previousTo: string;
  period: PeriodFigures;
  previous: PeriodFigures;
  totals: Totals;
}

export interface FunnelStep {
  key: string;
  label: string;
  count: number;
  /** 0-1, share of the previous step (1 for the first). */
  conversionFromPrevious: number;
}

export interface Funnel {
  from: string;
  to: string;
  steps: FunnelStep[];
  activation: { sellersListed: number; buyersSearched: number };
}

export interface DealMetrics {
  from: string;
  to: string;
  finalizedDeals: number;
  totalAgreedValue: number;
  averageRounds: number | null;
  averageHoursToFinalize: number | null;
  medianHoursToFinalize: number | null;
  closedWithoutDeal: number;
  finalizationRate: number | null;
  medianResponseHours: number | null;
  responses: number;
  /** Of the deals finalized in the period (outcomes reported up to now). */
  completedDeals: number;
  fellThroughDeals: number;
  outcomeNotReported: number;
  /** Completed ÷ (completed + fell through), 0-1; null when no outcome was reported. */
  completionRate: number | null;
}

export interface TopItem {
  id: string | null;
  label: string;
  count: number;
  detail: string | null;
}

export interface TopLists {
  from: string;
  to: string;
  searchedCategories: TopItem[];
  quotedCategories: TopItem[];
  searchCities: TopItem[];
  searchStates: TopItem[];
  dealCities: TopItem[];
  dealStates: TopItem[];
  products: TopItem[];
}

export type TimeSeriesMetric = 'registrations' | 'searches' | 'quoteRequests' | 'finalizedDeals';
export type TimeSeriesInterval = 'day' | 'week';

export interface TimePoint {
  /** yyyy-MM-dd, the first day of the bucket. */
  start: string;
  count: number;
}

export interface TimeSeries {
  metric: TimeSeriesMetric;
  interval: TimeSeriesInterval;
  from: string;
  to: string;
  points: TimePoint[];
}

// ===================== Users =====================

export interface PersonRef {
  id: string;
  fullName: string;
  companyName: string | null;
}

export interface AdminUserRow {
  id: string;
  fullName: string;
  email: string;
  companyName: string | null;
  cityName: string | null;
  stateName: string | null;
  roles: string[];
  isEmailVerified: boolean;
  isSuspended: boolean;
  createdAt: string;
}

export interface AdminReportRef {
  id: string;
  targetType: 'Product' | 'Deal';
  targetId: string;
  reason: string;
  status: ReportStatus;
  createdAt: string;
}

export interface AdminUserDetail {
  id: string;
  fullName: string;
  email: string;
  isEmailVerified: boolean;
  roles: string[];
  companyName: string | null;
  mobile: string | null;
  gstin: string | null;
  isGstinVerified: boolean;
  cityName: string | null;
  stateName: string | null;
  about: string | null;
  isSuspended: boolean;
  suspendedAt: string | null;
  suspendedReason: string | null;
  isDeleted: boolean;
  createdAt: string;
  counts: {
    products: number;
    activeProducts: number;
    hiddenProducts: number;
    dealsAsBuyer: number;
    dealsAsSeller: number;
    openDeals: number;
    finalizedDeals: number;
    searches: number;
    quoteRequests: number;
    lastActivityAt: string | null;
  };
  reports: AdminReportRef[];
}

// ===================== Products =====================

export type AdminProductStatus = 'Active' | 'Paused' | 'Hidden';

export interface AdminProductRow {
  id: string;
  title: string;
  categoryName: string;
  priceMin: number;
  priceMax: number | null;
  unitSymbol: string;
  minOrderQty: number;
  cityName: string;
  stateName: string;
  status: AdminProductStatus;
  isHidden: boolean;
  imageUrl: string | null;
  seller: PersonRef;
  quoteRequests: number;
  createdAt: string;
}

export interface AdminParty {
  userId: string;
  role: 'Buyer' | 'Seller';
  fullName: string;
  companyName: string;
  mobile: string;
  email: string;
  gstin: string | null;
  cityName: string;
  stateName: string;
  isEmailVerified: boolean;
  isGstinVerified: boolean;
  memberSince: string;
  isDocumentsVerified: boolean;
}

export interface AdminProductDetail {
  id: string;
  title: string;
  description: string | null;
  categoryName: string;
  isCategoryActive: boolean;
  priceMin: number;
  priceMax: number | null;
  unitSymbol: string;
  minOrderQty: number;
  cityName: string;
  stateName: string;
  keywords: string[];
  images: ProductImage[];
  status: AdminProductStatus;
  isHidden: boolean;
  hiddenAt: string | null;
  hiddenReason: string | null;
  hiddenByName: string | null;
  seller: AdminParty;
  quoteRequests: number;
  openDeals: number;
  finalizedDeals: number;
  reports: AdminReportRef[];
  createdAt: string;
  updatedAt: string;
}

// ===================== Deals =====================

export type DealStatusFilter = 'Open' | 'Finalized' | 'Declined' | 'Cancelled' | 'Expired';

export interface AdminDealRow {
  id: string;
  dealNumber: string;
  status: DealStatusFilter;
  product: DealProduct;
  buyer: AdminParty;
  seller: AdminParty;
  currentTerms: DealTerms;
  agreed: DealTerms | null;
  deliveryStateName: string;
  deliveryCityName: string;
  counterCount: number;
  createdAt: string;
  lastActivityAt: string;
  finalizedAt: string | null;
  closedAt: string | null;
  /** Finalized deals only; None = not reported. */
  outcome: DealOutcomeStatus;
}

/** One OutcomeSet change: who changed a finalized deal's outcome, from what, to what. */
export interface AdminOutcomeChange {
  setBy: 'Buyer' | 'Seller';
  setByUserId: string;
  previous: DealOutcomeStatus | null;
  outcome: DealOutcomeStatus | null;
  at: string;
}

export interface AdminOffer {
  id: string;
  sequence: number;
  offeredBy: 'Buyer' | 'Seller';
  offeredByUserId: string;
  quantity: number;
  pricePerUnit: number | null;
  quality: string;
  note: string | null;
  isBelowMoq: boolean;
  status: string;
  expiresAt: string;
  createdAt: string;
}

export interface AdminDealDetail extends Omit<AdminDealRow, 'lastActivityAt'> {
  neededBy: string | null;
  turnUserId: string | null;
  offers: AdminOffer[];
  lastActivityAt: string;
  closeReason: string | null;
  outcomeReason: string | null;
  outcomeSetBy: 'Buyer' | 'Seller' | null;
  outcomeSetAt: string | null;
  outcomeHistory: AdminOutcomeChange[];
}

export interface AdminDealSummary {
  dealNumber: string;
  requestedAt: string;
  finalizedAt: string;
  product: DealProduct;
  agreedQuantity: number;
  unitSymbol: string;
  agreedPrice: number;
  agreedQuality: string;
  totalValue: number;
  currency: string;
  buyer: AdminParty;
  seller: AdminParty;
  rounds: number;
  deliveryStateName: string;
  deliveryCityName: string;
  /** yyyy-MM-dd */
  neededBy: string | null;
  outcome: DealOutcomeStatus;
  outcomeReason: string | null;
}

// ===================== Verifications =====================

export type VerificationQueueStatus = Exclude<DocumentVerificationStatus, 'None'>;

export interface AdminVerificationRow {
  userId: string;
  fullName: string;
  email: string;
  companyName: string;
  businessType: BusinessType | null;
  cityName: string;
  stateName: string;
  status: VerificationQueueStatus;
  documentCount: number;
  lastUploadedAt: string | null;
}

export interface AdminVerificationDetail {
  userId: string;
  fullName: string;
  email: string;
  isEmailVerified: boolean;
  companyName: string;
  businessType: BusinessType | null;
  mobile: string;
  gstin: string | null;
  cityName: string;
  stateName: string;
  memberSince: string;
  status: DocumentVerificationStatus;
  rejectionReason: string | null;
  documents: VerificationDocument[];
}

// ===================== Reports =====================

export type ReportStatus = 'Open' | 'Dismissed' | 'ActionTaken';

export interface AdminReportRow {
  id: string;
  targetType: 'Product' | 'Deal';
  targetId: string;
  targetLabel: string;
  reason: string;
  details: string | null;
  status: ReportStatus;
  reporter: PersonRef;
  createdAt: string;
}

export interface AdminReportDetail {
  id: string;
  reason: string;
  details: string | null;
  status: ReportStatus;
  reporter: PersonRef;
  createdAt: string;
  resolvedAt: string | null;
  resolvedByName: string | null;
  resolutionNote: string | null;
  target: {
    targetType: 'Product' | 'Deal';
    targetId: string;
    exists: boolean;
    label: string;
    status: string | null;
    isHidden: boolean;
    seller: PersonRef | null;
    buyer: PersonRef | null;
  };
  otherOpenReportsOnTarget: number;
}

// ===================== Categories and audit log =====================

export interface AdminCategory {
  id: string;
  parentId: string | null;
  name: string;
  slug: string;
  sortOrder: number;
  isActive: boolean;
  productCount: number;
  activeProductCount: number;
  children: AdminCategory[];
}

export interface AuditLogEntry {
  id: string;
  adminUserId: string;
  adminName: string;
  action: string;
  targetType: string;
  targetId: string | null;
  details: string | null;
  createdAt: string;
}

export const REPORT_REASON_LABELS: Record<string, string> = {
  ContactDetails: 'Shares contact details',
  Misleading: 'Misleading or false',
  Spam: 'Spam',
  Inappropriate: 'Inappropriate',
  Other: 'Something else',
};

export const ADMIN_ERROR_CODES = {
  cannotSuspendAdmin: 'CANNOT_SUSPEND_ADMIN',
  reportResolved: 'REPORT_RESOLVED',
  categoryNameTaken: 'CATEGORY_NAME_TAKEN',
  categoryParentInvalid: 'CATEGORY_PARENT_INVALID',
} as const;
