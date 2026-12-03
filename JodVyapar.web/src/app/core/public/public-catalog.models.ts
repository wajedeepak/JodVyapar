import { PublicProductCard } from '../search/search.models';

/** A top-level category (industry) with its count of public products. Zero counts come too; the landing page hides them. */
export interface PublicCategory {
  id: string;
  name: string;
  slug: string;
  productCount: number;
}

/** A popular subcategory (by recent quote requests and searches, filled up by product count). */
export interface PopularCategory {
  id: string;
  name: string;
  slug: string;
  parentId: string;
  parentName: string;
  parentSlug: string;
  productCount: number;
}

/** One page of the public browse. An empty search lists the newest products. */
export interface PublicSearchResult {
  items: PublicProductCard[];
  page: number;
  pageSize: number;
  totalCount: number;
  hiddenByUnitCount: number;
}

/** Material icon per industry slug; anything else (e.g. an industry an admin adds later) gets the generic one. */
const INDUSTRY_ICONS: Record<string, string> = {
  textiles: 'checkroom',
  agriculture: 'agriculture',
  electronics: 'memory',
  machinery: 'precision_manufacturing',
  chemicals: 'science',
  packaging: 'inventory_2',
  'food-beverage': 'restaurant',
  'construction-materials': 'foundation',
};

export const DEFAULT_CATEGORY_ICON = 'category';

export function categoryIcon(slug: string): string {
  return INDUSTRY_ICONS[slug] ?? DEFAULT_CATEGORY_ICON;
}

/** "1 product", "24 products". */
export function productCountLabel(count: number): string {
  return count === 1 ? '1 product' : `${count.toLocaleString('en-IN')} products`;
}
