import { useEffect, useState } from 'react';
import { DataModeBadge } from '../components/DataModeBadge';
import { DataQualityNotice } from '../components/DataQualityNotice';
import { JalaliMonthPicker } from '../components/JalaliMonthPicker';
import { KpiCard, type KpiComparisonView } from '../components/KpiCard';
import { TopList } from '../components/TopList';
import { TrendChart } from '../components/TrendChart';
import { SALES_TREND_TITLE, salesTrendSummary } from '../components/trendChartText';
import { getPurchasingOverview, type PurchasingOverview, type SalesOverview } from '../services/api';
import { faNum, faRialFromDecimal } from '../utils/format';
import { jalaliMonthKeyLabel } from '../utils/jalali';

interface OverviewPurchasingProps {
  /** Server's Jalali date today («YYYY-MM-DD»), from GET /api/system/status. */
  serverJalaliToday: string;
  /** Opens a vendor's profile for the Overview's month (spec 004 T048). */
  onOpenVendor?: (vendor: { key: string; name: string }, month: string) => void;
  /** Show link to settings/data-quality (modules.dataQuality). */
  showLink?: boolean;
}

const UNAVAILABLE_TEXT = 'داده در دسترس نیست';

const REASON_TEXT: Record<string, string> = {
  'no-successful-sync': 'هنوز همگام‌سازی موفقی انجام نشده است',
  'source-item-unverified': 'منبع داده این مورد هنوز تأیید نشده است',
  'source-item-unmapped': 'منبع داده این مورد نگاشت نشده است',
  'no-previous-data': 'ماه قبل پیش از نخستین ماه همگام‌سازی‌شده است',
  'sales-section-fault': 'خطایی در محاسبه ارقام فروش رخ داد',
  'resync-required': 'داده‌های فروش پیش از این قواعد همگام‌سازی شده‌اند؛ همگام‌سازی کامل لازم است',
};

const FIGURE_TEXT: Record<string, string> = {
  net: 'خرید خالص',
  gross: 'خرید ناخالص',
  returns: 'برگشت از خرید',
  vat: 'ارزش افزوده',
  comparison: 'مقایسه با ماه قبل',
  trend: 'روند ۱۲ ماهه',
  activeVendors: 'تعداد تأمین‌کنندگان فعال',
  topVendors: 'پنج تأمین‌کننده برتر',
  topProducts: 'پنج کالای برتر',
};

/** Persian labels of the sales figures (Phase 8, spec 010; contracts/api.md §1). */
const SALES_FIGURE_TEXT: Record<string, string> = {
  net: 'فروش خالص',
  gross: 'فروش ناخالص',
  returns: 'برگشت از فروش',
  discounts: 'تخفیف‌های فروش',
  vat: 'ارزش افزوده فروش',
  withTax: 'فروش با احتساب ارزش افزوده',
  comparison: 'مقایسه با ماه قبل',
  trend: 'روند ۱۲ ماهه فروش',
  activePharmacies: 'تعداد داروخانه‌های فعال',
  topPharmacies: 'پنج داروخانه برتر',
  nonPharmacyNet: 'سهم مشتریان غیرداروخانه از فروش خالص',
  topProducts: 'پنج کالای پرفروش',
};

const BASIS_TEXT: Record<string, string> = {
  line: 'تخفیف هر ردیف فاکتور',
  lineAndDocument: 'تخفیف ردیف و تخفیف سند',
};

function messageOf(error: unknown): string {
  return error instanceof Error && error.message.trim().length > 0
    ? error.message
    : 'خطایی در پردازش درخواست رخ داد.';
}

/** «1405-08-26» → «1405-08» */
function monthKeyOf(jalaliDate: string): string {
  const [year, month] = jalaliDate.split('-');
  return `${year}-${month}`;
}

function comparisonView(overview: PurchasingOverview): KpiComparisonView | null {
  const comparison = overview.comparison;
  if (comparison === null) {
    return null;
  }
  return {
    delta: comparison.delta,
    percent: comparison.percent,
    previousMonthLabel: jalaliMonthKeyLabel(comparison.previousMonth),
  };
}

/** The sales comparison of the additive sales section (Phase 8). */
function salesComparisonView(sales: SalesOverview): KpiComparisonView | null {
  const comparison = sales.comparison;
  // A comparison without its delta (null in the API type) is no comparison to show.
  if (comparison === null || comparison.delta === null) {
    return null;
  }
  return {
    delta: comparison.delta,
    percent: comparison.percent,
    previousMonthLabel: jalaliMonthKeyLabel(comparison.previousMonth),
  };
}

/**
 * Manager's Overview of real purchasing (spec 003 US5, FR-025..FR-029). Every figure is computed on the
 * server and only rendered here. Changing the Jalali month refetches the whole Overview.
 */
export function OverviewPurchasing({ serverJalaliToday, onOpenVendor, showLink }: OverviewPurchasingProps) {
  const [month, setMonth] = useState(() => monthKeyOf(serverJalaliToday));
  const [overview, setOverview] = useState<PurchasingOverview | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    setLoading(true);
    getPurchasingOverview(month)
      .then((data) => {
        if (active) {
          setOverview(data);
          setError(null);
        }
      })
      .catch((err: unknown) => {
        if (active) {
          setOverview(null);
          setError(messageOf(err));
        }
      })
      .finally(() => {
        if (active) {
          setLoading(false);
        }
      });

    return () => {
      active = false;
    };
  }, [month]);

  return (
    <div className="space-y-6" dir="rtl">
      <div className="flex flex-col lg:flex-row lg:items-center lg:justify-between gap-4 border-b border-gray-200 pb-4">
        <div>
          <h2 className="text-xl font-bold text-gray-900">نمای کلی خرید</h2>
          <p className="text-sm text-gray-600 mt-1">خرید خالص، ناخالص، برگشت از خرید و ارزش افزوده برای ماه انتخاب‌شده</p>
        </div>
        <div className="flex flex-col sm:flex-row sm:items-center gap-3">
          <JalaliMonthPicker
            value={month}
            serverToday={serverJalaliToday}
            onChange={setMonth}
            disabled={loading && overview === null}
          />
          {overview && (
            <DataModeBadge dataLabel={overview.dataLabel} className="self-start sm:self-auto" />
          )}
        </div>
      </div>

      {error && (
        <p role="alert" className="text-sm text-red-700 bg-red-50 border border-red-200 rounded-lg p-3">
          {error}
        </p>
      )}

      {!overview && !error && (
        <p className="text-sm text-gray-600">در حال بارگذاری نمای کلی خرید...</p>
      )}

      {overview && (
        <div className={`space-y-6 transition-opacity ${loading ? 'opacity-60' : ''}`} aria-busy={loading}>
          <p className="text-sm text-gray-700">
            <span className="font-semibold">{overview.monthLabel}</span>
            <span className="text-gray-400"> · </span>
            <span>مبالغ به {overview.currencyLabel}</span>
            <span className="text-gray-400"> · </span>
            <span>{BASIS_TEXT[overview.discountBasis] ?? overview.discountBasis}</span>
          </p>

          <DataQualityNotice notice={overview.dataQuality} showLink={Boolean(showLink)} />

          {overview.unavailable.length > 0 && (
            <div className="text-sm text-amber-900 bg-amber-50 border border-amber-200 rounded-lg p-3 space-y-1">
              <p className="font-semibold">برخی ارقام در دسترس نیست:</p>
              <ul className="list-disc pr-5">
                {overview.unavailable.map((item) => (
                  <li key={`${item.figure}-${item.reason}`}>
                    {FIGURE_TEXT[item.figure] ?? item.figure}: {REASON_TEXT[item.reason] ?? item.reason}
                  </li>
                ))}
              </ul>
            </div>
          )}

          <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4 gap-4">
            <KpiCard label="خرید خالص" value={overview.totals.net} comparison={comparisonView(overview)} note="فاکتورها منهای برگشت‌ها، بدون ارزش افزوده" />
            <KpiCard label="خرید ناخالص" value={overview.totals.gross} note="جمع ردیف‌های فاکتور خرید" />
            <KpiCard label="برگشت از خرید" value={overview.totals.returns} note="جمع ردیف‌های برگشت از خرید" />
            <KpiCard
              label="ارزش افزوده خالص"
              value={overview.totals.vat}
              note={
                overview.totals.vatInvoice === null || overview.totals.vatReturn === null
                  ? undefined
                  : `فاکتورها ${faRialFromDecimal(overview.totals.vatInvoice)} · برگشت ${faRialFromDecimal(overview.totals.vatReturn)}`
              }
            />
          </div>

          <div className="grid grid-cols-1 xl:grid-cols-3 gap-4">
            <div className="xl:col-span-2">
              <TrendChart points={overview.trend} selectedMonth={overview.month} />
            </div>
            <section className="bg-white border border-gray-200 rounded-xl p-5 shadow-xs flex flex-col gap-2">
              <h3 className="text-sm font-medium text-gray-600">تعداد تأمین‌کنندگان فعال</h3>
              <p className="text-2xl font-bold text-gray-900 tabular-nums">
                {overview.activeVendors === null ? UNAVAILABLE_TEXT : faNum(overview.activeVendors)}
              </p>
              <p className="text-xs text-gray-500">تأمین‌کنندگانی که در این ماه حداقل یک سند خرید یا برگشت داشته‌اند.</p>
            </section>
          </div>

          <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
            <TopList
              title="پنج تأمین‌کننده برتر بر اساس خرید خالص"
              items={overview.topVendors}
              onSelect={
                onOpenVendor
                  ? (item) => {
                      if (item.key !== null) onOpenVendor({ key: item.key, name: item.name }, month);
                    }
                  : undefined
              }
            />
            <TopList title="پنج کالای برتر بر اساس خرید خالص" items={overview.topProducts} />
          </div>

          {overview.sales && <SalesSection sales={overview.sales} month={overview.month} />}
        </div>
      )}
    </div>
  );
}

/**
 * The sales section beside the purchasing figures (Phase 8, spec 010, FR-021..FR-023): net sales
 * with the previous-month comparison, gross/returns/discounts/VAT as separate figures (no
 * pre-discount amount is derived or shown here; every KPI is computed server-side), the
 * 12-month sales trend, active pharmacies, top 5 pharmacies and top 5 products by net sales —
 * each figure «داده در دسترس نیست» with its reason when its source items are unavailable.
 */
function SalesSection({ sales, month }: { sales: SalesOverview; month: string }) {
  const nonPharmacyReason = sales.unavailable.find((item) => item.figure === 'nonPharmacyNet')?.reason ?? null;

  return (
    <section className="space-y-4 border-t border-gray-200 pt-6" aria-label="فروش">
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-2">
        <h3 className="text-lg font-bold text-gray-900">نمای کلی فروش</h3>
        <p className="text-sm text-gray-600">
          {sales.discountBasis === null
            ? 'پایه تخفیف فروش تأیید نشده است'
            : BASIS_TEXT[sales.discountBasis] ?? sales.discountBasis}
        </p>
      </div>

      {sales.unavailable.length > 0 && (
        <div className="text-sm text-amber-900 bg-amber-50 border border-amber-200 rounded-lg p-3 space-y-1">
          <p className="font-semibold">برخی ارقام فروش در دسترس نیست:</p>
          <ul className="list-disc pr-5">
            {sales.unavailable.map((item) => (
              <li key={`${item.figure}-${item.reason}`}>
                {SALES_FIGURE_TEXT[item.figure] ?? item.figure}: {REASON_TEXT[item.reason] ?? item.reason}
              </li>
            ))}
          </ul>
        </div>
      )}

      <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-4">
        <KpiCard
          label="فروش خالص"
          value={sales.totals.net}
          comparison={salesComparisonView(sales)}
          note="فاکتورهای فروش منهای برگشت‌ها، بدون ارزش افزوده"
        />
        <KpiCard label="فروش ناخالص" value={sales.totals.gross} note="جمع ردیف‌های فاکتور فروش" />
        <KpiCard label="برگشت از فروش" value={sales.totals.returns} note="جمع ردیف‌های برگشت از فروش" />
        <KpiCard
          label="تخفیف‌های فروش"
          value={sales.totals.discounts}
          note="جمع تخفیف ردیفی و سندی فاکتورها و برگشت‌ها"
        />
        <KpiCard
          label="ارزش افزوده فروش"
          value={sales.totals.vat}
          note={
            sales.totals.vatInvoice === null || sales.totals.vatReturn === null
              ? undefined
              : `مالیات فاکتورها ${faRialFromDecimal(sales.totals.vatInvoice)} · مالیات برگشت ${faRialFromDecimal(sales.totals.vatReturn)}`
          }
        />
        <KpiCard
          label="فروش با احتساب ارزش افزوده"
          value={sales.totals.withTax}
          note="فروش خالص به‌علاوه ارزش افزوده (مالیات سطح سند)"
        />
      </div>

      <div className="grid grid-cols-1 xl:grid-cols-3 gap-4">
        <div className="xl:col-span-2">
          {/* The sales trend carries the sales title/summary, never the purchasing default (FR-021). */}
          <TrendChart
            points={sales.trend}
            selectedMonth={month}
            title={SALES_TREND_TITLE}
            ariaLabel={salesTrendSummary(sales.trend.length)}
          />
        </div>
        <div className="flex flex-col gap-4">
          <section className="bg-white border border-gray-200 rounded-xl p-5 shadow-xs flex flex-col gap-2">
            <h4 className="text-sm font-medium text-gray-600">تعداد داروخانه‌های فعال</h4>
            <p className="text-2xl font-bold text-gray-900 tabular-nums">
              {sales.activePharmacies === null ? UNAVAILABLE_TEXT : faNum(sales.activePharmacies)}
            </p>
            <p className="text-xs text-gray-500">داروخانه‌هایی که در این ماه حداقل یک سند فروش یا برگشت دارای ردیف کالا داشته‌اند.</p>
          </section>
          <div data-figure="nonPharmacyNet">
            <KpiCard
              label="سهم مشتریان غیرداروخانه از فروش خالص"
              value={sales.nonPharmacyNet}
              note={
                sales.nonPharmacyNet === null
                  ? nonPharmacyReason
                    ? REASON_TEXT[nonPharmacyReason] ?? nonPharmacyReason
                    : undefined
                  : 'فروش خالص به کارکنان و سایر مشتریان؛ در تعداد داروخانه‌های فعال و پنج داروخانه برتر نیامده است.'
              }
            />
          </div>
        </div>
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
        <TopList title="پنج داروخانه برتر بر اساس فروش خالص" items={sales.topPharmacies} />
        <TopList title="پنج کالای پرفروش بر اساس فروش خالص" items={sales.topProducts} />
      </div>
    </section>
  );
}
