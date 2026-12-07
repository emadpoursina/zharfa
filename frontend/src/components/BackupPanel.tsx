import { useCallback, useEffect, useState } from 'react';
import { ApiError, createBackup, getBackups, type BackupFileView } from '../services/api';
import { faNum } from '../utils/format';
import { toPersianDigits } from '../utils/jalali';

/**
 * Database backups (PRD F18 AC5, Admin only). A backup is made automatically before every sync;
 * this panel lists the files and makes one on demand. Restoring is an operator step
 * (`zharfa.ps1 restore <file>`, deploy/README.md), never a button.
 */
export function BackupPanel() {
  const [configured, setConfigured] = useState<boolean | null>(null);
  const [files, setFiles] = useState<BackupFileView[]>([]);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      const response = await getBackups();
      setConfigured(response.configured);
      setFiles(response.files);
    } catch (error: unknown) {
      setNotice(error instanceof Error ? error.message : 'فهرست پشتیبان‌ها دریافت نشد.');
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const handleBackup = async () => {
    setBusy(true);
    setNotice(null);
    try {
      const { file } = await createBackup();
      setNotice(`پشتیبان ساخته شد: ${file.name}`);
    } catch (error: unknown) {
      setNotice(
        error instanceof ApiError || error instanceof Error ? error.message : 'پشتیبان‌گیری ناموفق بود.',
      );
    } finally {
      setBusy(false);
      await load();
    }
  };

  return (
    <section className="bg-white border border-gray-200 rounded-xl p-6 shadow-xs space-y-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h3 className="text-base font-semibold text-gray-900">پشتیبان پایگاه داده</h3>
          <p className="mt-1 text-sm text-gray-600">
            پیش از هر همگام‌سازی به‌طور خودکار پشتیبان گرفته می‌شود؛ اگر پشتیبان‌گیری ناموفق باشد، همگام‌سازی انجام
            نمی‌شود.
          </p>
        </div>
        <button
          type="button"
          onClick={() => void handleBackup()}
          disabled={busy || configured === false}
          className="rounded-lg border border-gray-300 bg-white px-4 py-2 text-sm font-medium text-gray-800 hover:bg-gray-50 disabled:opacity-50"
        >
          {busy ? 'در حال پشتیبان‌گیری…' : 'پشتیبان‌گیری اکنون'}
        </button>
      </div>

      {configured === false && (
        <p className="text-sm text-amber-800">پوشه پشتیبان تنظیم نشده است (Backup__Directory).</p>
      )}
      {notice && <p className="text-sm text-gray-700">{notice}</p>}

      {files.length > 0 && (
        <ul className="divide-y divide-gray-100 text-sm">
          {files.map((file) => (
            <li key={file.name} className="flex flex-wrap justify-between gap-2 py-2">
              <span className="font-mono text-gray-800" dir="ltr">
                {file.name}
              </span>
              <span className="text-gray-600">
                {toPersianDigits(file.createdAtJalali)} · {faNum(Math.max(1, Math.round(file.sizeBytes / 1024)))} کیلوبایت
              </span>
            </li>
          ))}
        </ul>
      )}
      {configured && files.length === 0 && <p className="text-sm text-gray-600">هنوز پشتیبانی ساخته نشده است.</p>}
    </section>
  );
}
