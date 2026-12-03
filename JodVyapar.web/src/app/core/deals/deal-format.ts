import { formatMoneyRange, formatQuantity } from '../listings/listing-format';
import { DealOffer, DealOutcomeStatus, DealRole, DealStatus, DealTerms } from './deal.models';
import type { BadgeVariant } from '../../shared/ui/badge/badge';

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;

/** "2d 4h", "3h 20m", "12m", "under a minute", or null once the time has passed. */
export function timeLeft(expiresAt: string | null, now = Date.now()): string | null {
  if (!expiresAt) {
    return null;
  }
  const ms = new Date(expiresAt).getTime() - now;
  if (ms <= 0) {
    return null;
  }
  if (ms < MINUTE) {
    return 'under a minute';
  }
  const days = Math.floor(ms / DAY);
  const hours = Math.floor((ms % DAY) / HOUR);
  const minutes = Math.floor((ms % HOUR) / MINUTE);
  if (days > 0) {
    return hours > 0 ? `${days}d ${hours}h` : `${days}d`;
  }
  return hours > 0 ? `${hours}h ${minutes}m` : `${minutes}m`;
}

/** Less than 12 hours left: shown in warning colours. */
export function isExpiringSoon(expiresAt: string | null, now = Date.now()): boolean {
  return !!expiresAt && new Date(expiresAt).getTime() - now < 12 * HOUR;
}

/** "₹135 / kg", or "Price open" when the buyer asked for a quote. */
export function formatUnitPrice(price: number | null, unitSymbol: string): string {
  return price === null ? 'Price open' : `${formatMoneyRange(price, null)} / ${unitSymbol}`;
}

export function formatMoney(amount: number): string {
  return formatMoneyRange(amount, null) ?? '';
}

/** Quantity × price, rounded to paise; null while the price is open or not a number yet. */
export function totalOf(quantity: number | null, price: number | null): number | null {
  if (quantity === null || price === null || !Number.isFinite(quantity) || !Number.isFinite(price)) {
    return null;
  }
  return Math.round(quantity * price * 100) / 100;
}

/** One line per term, for cards and the current-offer panel. */
export function termLines(terms: DealTerms, unitSymbol: string): { label: string; value: string }[] {
  return [
    { label: 'Quantity', value: formatQuantity(terms.quantity, unitSymbol) },
    { label: 'Price', value: formatUnitPrice(terms.pricePerUnit, unitSymbol) },
    { label: 'Total', value: terms.total === null ? 'After the seller quotes' : formatMoney(terms.total) },
    { label: 'Quality', value: terms.quality },
  ];
}

/** Which terms changed from the previous offer (the timeline highlights them). */
export function changedTerms(offer: DealOffer, previous: DealOffer | undefined): Set<'quantity' | 'price' | 'quality'> {
  const changed = new Set<'quantity' | 'price' | 'quality'>();
  if (!previous) {
    return changed;
  }
  if (offer.quantity !== previous.quantity) {
    changed.add('quantity');
  }
  if (offer.pricePerUnit !== previous.pricePerUnit) {
    changed.add('price');
  }
  if (offer.quality.trim() !== previous.quality.trim()) {
    changed.add('quality');
  }
  return changed;
}

/** "buyer" / "seller", for sentences. */
export function roleWord(role: DealRole): string {
  return role === 'Buyer' ? 'buyer' : 'seller';
}

/** The outcome of a finalized deal as a badge: Awaiting outcome (warning), Completed (success), Fell through (neutral). */
export const OUTCOME_BADGES: Record<DealOutcomeStatus, { label: string; variant: BadgeVariant; icon: string }> = {
  None: { label: 'Awaiting outcome', variant: 'warning', icon: 'help_outline' },
  Completed: { label: 'Completed', variant: 'success', icon: 'task_alt' },
  FellThrough: { label: 'Fell through', variant: 'neutral', icon: 'highlight_off' },
};

export const DEAL_STATUS_BADGES: Record<DealStatus, { label: string; variant: BadgeVariant; icon: string }> = {
  Open: { label: 'Open', variant: 'info', icon: 'sync_alt' },
  Finalized: { label: 'Finalized', variant: 'success', icon: 'handshake' },
  Declined: { label: 'Declined', variant: 'neutral', icon: 'block' },
  Cancelled: { label: 'Cancelled', variant: 'neutral', icon: 'cancel' },
  Expired: { label: 'Expired', variant: 'warning', icon: 'timer_off' },
};
