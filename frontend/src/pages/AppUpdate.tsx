import { useEffect, useState } from 'react';

const PROTOCOL = 'zharfa';

function healthVersion(body: unknown): string | null {
  if (!body || typeof body !== 'object') {
    return null;
  }
  const version = (body as { version?: unknown }).version;
  return typeof version === 'string' && version.length > 0 ? version : null;
}

/**
 * Host-side update: opens the Windows helper (zharfa.ps1) via a custom protocol.
 * The API cannot apply a release bundle from inside Docker.
 */
export function AppUpdate() {
  const [url, setUrl] = useState('');
  const [currentVersion, setCurrentVersion] = useState<string | null>(null);
  const [waiting, setWaiting] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    fetch('/api/health')
      .then((response) => response.json())
      .then((body: unknown) => {
        if (active) {
          setCurrentVersion(healthVersion(body));
        }
      })
      .catch(() => {
        if (active) {
          setCurrentVersion(null);
        }
      });
    return () => {
      active = false;
    };
  }, []);

  useEffect(() => {
    if (!waiting) {
      return;
    }
    const started = currentVersion;
    const timer = window.setInterval(() => {
      fetch('/api/health')
        .then((response) => response.json())
        .then((body: unknown) => {
          const next = healthVersion(body);
          if (next && started && next !== started) {
            window.location.reload();
          }
        })
        .catch(() => {
          // API is down during the update; keep waiting.
        });
    }, 4000);
    return () => window.clearInterval(timer);
  }, [waiting, currentVersion]);

  const launch = (href: string) => {
    setNotice('اگر ویندوز پرسید، «باز کردن» را بزنید. یک پنجره سیاه باز می‌شود؛ تا پایان صبر کنید.');
    setWaiting(true);
    window.location.href = href;
  };

  const startFromLink = () => {
    const trimmed = url.trim();
    if (!trimmed.startsWith('https://')) {
      setNotice('پیوند باید با https:// شروع شود.');
      return;
    }
    launch(`${PROTOCOL}:update?url=${encodeURIComponent(trimmed)}`);
  };

  const startFromDownload = () => {
    launch(`${PROTOCOL}:update-latest`);
  };

  return (
    <div className="max-w-3xl mx-auto space-y-6" dir="rtl">
      <header className="space-y-1">
        <h1 className="text-xl font-bold text-gray-900">به‌روزرسانی برنامه</h1>
        <p className="text-xs text-gray-600">
          نسخهٔ جدید را به‌صورت یک فایل zip دریافت می‌کنید. آن را اینجا به‌روزرسانی کنید؛ نیازی به پوشهٔ فنی نیست.
        </p>
      </header>

      <section className="bg-white rounded-xl border border-gray-200 p-6 shadow-xs space-y-2">
        <p className="text-xs text-gray-500">نسخهٔ در حال اجرا</p>
        <p className="text-base font-bold text-gray-900">{currentVersion ?? '—'}</p>
        {waiting && (
          <p className="text-xs text-blue-800 bg-blue-50 border border-blue-200 rounded-lg p-3">
            به‌روزرسانی در جریان است. این صفحه را نبندید؛ پس از اتمام، خودبه‌خود تازه می‌شود.
          </p>
        )}
      </section>

      <section className="bg-white rounded-xl border border-gray-200 p-6 shadow-xs space-y-4">
        <h2 className="text-sm font-semibold text-gray-900">۱. پیوندی که برایتان فرستاده شده</h2>
        <p className="text-xs text-gray-600">
          پیوند گوگل‌درایو یا هر پیوند مستقیم فایل zip را اینجا بچسبانید و دکمه را بزنید. فایل باید برای «هر کس با این پیوند» قابل دریافت باشد.
        </p>
        <label className="block space-y-1">
          <span className="text-xs text-gray-500">پیوند فایل</span>
          <input
            type="url"
            dir="ltr"
            value={url}
            onChange={(event) => setUrl(event.target.value)}
            placeholder="https://drive.google.com/file/d/..."
            className="w-full rounded-lg border border-gray-300 px-3 py-2 text-sm text-left"
          />
        </label>
        <button
          type="button"
          onClick={startFromLink}
          className="px-4 py-2 text-sm font-medium text-white bg-blue-700 hover:bg-blue-800 rounded-lg"
        >
          دریافت و به‌روزرسانی
        </button>
      </section>

      <section className="bg-white rounded-xl border border-gray-200 p-6 shadow-xs space-y-4">
        <h2 className="text-sm font-semibold text-gray-900">۲. فایل را از قبل ذخیره کرده‌اید</h2>
        <p className="text-xs text-gray-600">
          اگر zip روی میز کار یا در پوشهٔ Downloads است، همین دکمه کافی است. میانبر «Zharfa update» روی میز کار هم همین کار را می‌کند.
        </p>
        <button
          type="button"
          onClick={startFromDownload}
          className="px-4 py-2 text-sm font-medium text-blue-800 bg-blue-50 hover:bg-blue-100 border border-blue-200 rounded-lg"
        >
          به‌روزرسانی از فایل ذخیره‌شده
        </button>
      </section>

      {notice && (
        <p role="status" className="text-xs text-gray-800 bg-amber-50 border border-amber-200 rounded-lg p-3">
          {notice}
        </p>
      )}
    </div>
  );
}
