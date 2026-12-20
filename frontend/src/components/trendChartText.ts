/**
 * Text of the shared 12-month trend chart (`TrendChart`): the Release 1 purchasing title and
 * summary stay the component's defaults (spec 003, FR-025 — unchanged), and the Overview sales
 * section passes the sales ones (Phase 8, spec 010, FR-021 — a sales figure is never titled
 * purchases). The strings live in this framework-free module so the committed dev-only guard
 * (`scripts/trend-title.test.mjs`, plain Node) can assert them without a browser or a test
 * framework.
 */

/** Release 1 default heading of the purchasing trend (unchanged). */
export const PURCHASING_TREND_TITLE = 'روند خرید خالص ۱۲ ماهه';

/** Heading of the sales trend: names sales, never purchases (Phase 8, FR-021). */
export const SALES_TREND_TITLE = 'روند فروش خالص ۱۲ ماهه';

/** «روند <figure> برای N ماه»: the `role="img"` summary; twelve months when no points are passed. */
function trendSummary(figure: string, monthCount: number): string {
  return `روند ${figure} برای ${monthCount === 0 ? '۱۲' : String(monthCount)} ماه`;
}

/** Release 1 default summary of the purchasing trend (unchanged; ASCII month count as shipped). */
export function purchasingTrendSummary(monthCount: number): string {
  return trendSummary('خرید خالص', monthCount);
}

/** Summary of the sales trend: names sales, never purchases. */
export function salesTrendSummary(monthCount: number): string {
  return trendSummary('فروش خالص', monthCount);
}
