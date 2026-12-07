import { toPersianDigits } from '../utils/jalali';

interface StaleDataNoticeProps {
  /** Days since the last successful sync (server-computed). */
  ageDays: number | null;
  /** Threshold in days (Sync__StaleAfterDays, default 35). */
  staleAfterDays: number;
}

/**
 * PRD F1 AC7: shown on every page while the last successful sync is older than the threshold.
 * The server decides staleness; this only renders it. Reports keep working from the synced copy.
 */
export function StaleDataNotice({ ageDays, staleAfterDays }: StaleDataNoticeProps) {
  return (
    <p role="status" className="text-sm text-amber-900 bg-amber-50 border border-amber-300 rounded-lg p-3">
      داده‌ها قدیمی است: آخرین همگام‌سازی موفق{' '}
      {ageDays === null ? '' : <span className="font-semibold">{toPersianDigits(String(ageDays))} روز پیش</span>}{' '}
      بوده است (بیش از {toPersianDigits(String(staleAfterDays))} روز). گزارش‌ها همان نسخه همگام‌شده قبلی را نشان
      می‌دهند. برای به‌روزرسانی، لپ‌تاپ را به شبکه شرکت (وای‌فای یا کابل) وصل کنید و «همگام‌سازی اکنون» را بزنید.
    </p>
  );
}
