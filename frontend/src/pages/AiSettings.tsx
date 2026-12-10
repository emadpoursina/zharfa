import { useEffect, useState } from 'react';
import {
  getAiSettings,
  testAiProvider,
  setAiCloud,
  saveAiProvider,
  saveAiCloudKey,
  deleteAiCloudKey,
  listAiModels,
  ApiError,
  type AiSettingsResponse,
  type AiProviderConfig,
  type AiProviderEdit,
  type AiTarget,
} from '../services/api';

type Notice = { ok: boolean; message: string } | null;

const API_TYPE_LABELS: Record<string, string> = {
  'openai-chat': 'OpenAI-compatible (chat/completions)',
};

const EFFORT_LABELS: Record<string, string> = {
  '': 'ارسال نشود (پیش‌فرض مدل)',
  none: 'none',
  minimal: 'minimal',
  low: 'low',
  medium: 'medium',
  high: 'high',
};

const KEY_SOURCE_LABELS: Record<string, string> = {
  ui: 'ذخیره‌شده در این صفحه',
  env: 'از محیط سرور (.env)',
  none: 'ندارد',
};

const buttonBase =
  'px-3 py-1.5 rounded-lg text-xs font-semibold border transition cursor-pointer focus:outline-hidden focus:ring-2 disabled:opacity-50 disabled:cursor-not-allowed';
const buttonNeutral = `${buttonBase} text-gray-800 bg-white hover:bg-gray-50 border-gray-300 focus:ring-blue-600`;
const buttonDanger = `${buttonBase} text-rose-700 bg-white hover:bg-rose-50 border-rose-300 focus:ring-rose-600`;
const buttonPrimary = `${buttonBase} text-white bg-blue-700 hover:bg-blue-800 border-blue-700 focus:ring-blue-600`;
const inputClass =
  'w-full px-3 py-2 text-xs border border-gray-300 rounded-lg text-gray-900 bg-white focus:outline-hidden focus:ring-2 focus:ring-blue-600 disabled:bg-gray-100';

function errorMessage(err: unknown, fallback: string): string {
  return err instanceof ApiError ? err.message : fallback;
}

function NoticeBox({ notice }: { notice: Notice }) {
  if (!notice) return null;
  return (
    <div
      role="status"
      className={`p-3 text-xs rounded-lg font-medium border ${
        notice.ok ? 'bg-emerald-50 border-emerald-200 text-emerald-800' : 'bg-rose-50 border-rose-200 text-rose-800'
      }`}
    >
      {notice.message}
    </div>
  );
}

function toEdit(config: AiProviderConfig): AiProviderEdit {
  return {
    name: config.name,
    apiType: config.apiType || 'openai-chat',
    endpoint: config.endpoint,
    model: config.model,
    effort: config.effort ?? '',
  };
}

interface ProviderCardProps {
  target: AiTarget;
  settings: AiSettingsResponse;
  onUpdated: (next: AiSettingsResponse, notice: Notice) => void;
}

/** One provider: editable name, API type, endpoint, model and effort; the key row for the cloud. */
function ProviderCard({ target, settings, onUpdated }: ProviderCardProps) {
  const config = target === 'cloud' ? settings.cloud : settings.local;
  const [form, setForm] = useState<AiProviderEdit>(() => toEdit(config));
  const [busy, setBusy] = useState<null | 'save' | 'test' | 'models' | 'key' | 'deleteKey'>(null);
  const [notice, setNotice] = useState<Notice>(null);
  const [models, setModels] = useState<string[]>([]);
  const [keyInput, setKeyInput] = useState('');

  // Reset the form only when this provider's saved values change, not on every settings refresh.
  const savedKey = JSON.stringify(toEdit(config));
  useEffect(() => {
    setForm(JSON.parse(savedKey) as AiProviderEdit);
  }, [savedKey]);

  const dirty = JSON.stringify(form) !== savedKey;
  const set = (field: keyof AiProviderEdit) => (e: { target: { value: string } }) =>
    setForm((f) => ({ ...f, [field]: e.target.value }));

  const run = async (kind: NonNullable<typeof busy>, action: () => Promise<void>) => {
    setBusy(kind);
    setNotice(null);
    try {
      await action();
    } finally {
      setBusy(null);
    }
  };

  const handleSave = () =>
    run('save', async () => {
      if (target === 'cloud' && settings.cloud.enabled) {
        const providerChanged =
          form.name.trim().toLowerCase() !== config.name.trim().toLowerCase() ||
          form.endpoint.trim().replace(/\/+$/, '').toLowerCase() !== config.endpoint.trim().replace(/\/+$/, '').toLowerCase();
        if (
          providerChanged &&
          !window.confirm('تغییر نام یا آدرس ارائه‌دهنده ابری، تأیید مالک را لغو و ارائه‌دهنده ابری را غیرفعال می‌کند. ادامه می‌دهید؟')
        ) {
          return;
        }
      }
      try {
        const next = await saveAiProvider(target, form);
        onUpdated(next, null);
        setNotice({ ok: true, message: next.message ?? 'تنظیمات ذخیره شد.' });
      } catch (err) {
        setNotice({ ok: false, message: errorMessage(err, 'خطا در ذخیره تنظیمات.') });
      }
    });

  const handleTest = () =>
    run('test', async () => {
      try {
        const res = await testAiProvider(target);
        setNotice({ ok: res.ok, message: res.message });
      } catch (err) {
        setNotice({ ok: false, message: errorMessage(err, 'خطا در برقراری ارتباط با ارائه‌دهنده.') });
      }
    });

  const handleListModels = () =>
    run('models', async () => {
      try {
        const res = await listAiModels(target);
        setModels(res.models);
        setNotice({ ok: res.ok, message: res.message });
      } catch (err) {
        setNotice({ ok: false, message: errorMessage(err, 'خطا در دریافت فهرست مدل‌ها.') });
      }
    });

  const handleSaveKey = () =>
    run('key', async () => {
      try {
        const next = await saveAiCloudKey(keyInput);
        setKeyInput('');
        onUpdated(next, null);
        setNotice({ ok: true, message: next.message ?? 'کلید ذخیره شد.' });
      } catch (err) {
        setNotice({ ok: false, message: errorMessage(err, 'خطا در ذخیره کلید.') });
      }
    });

  const handleDeleteKey = () =>
    run('deleteKey', async () => {
      if (!window.confirm('کلید ذخیره‌شده حذف شود؟ این کار برگشت‌پذیر نیست.')) return;
      try {
        const next = await deleteAiCloudKey();
        onUpdated(next, null);
        setNotice({ ok: true, message: next.message ?? 'کلید حذف شد.' });
      } catch (err) {
        setNotice({ ok: false, message: errorMessage(err, 'خطا در حذف کلید.') });
      }
    });

  const keyPresent = !!config.keyPresent;
  const keySource = config.keySource ?? 'none';
  const listId = `ai-models-${target}`;

  return (
    <section className="bg-white rounded-xl border border-gray-200 p-6 shadow-xs space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex flex-wrap items-center gap-2">
          <h2 className="text-sm font-bold text-gray-900">
            {target === 'cloud' ? 'ارائه‌دهنده ابری (Cloud AI)' : 'ارائه‌دهنده محلی (Local AI)'}
          </h2>
          <span className="font-mono text-xs text-gray-500">({config.name || target})</span>
          {target === 'cloud' ? (
            <span className="px-2 py-0.5 bg-purple-100 text-purple-800 text-[11px] font-semibold rounded">اختیاری</span>
          ) : (
            <span className="px-2 py-0.5 bg-blue-100 text-blue-800 text-[11px] font-semibold rounded">پیش‌فرض سرور</span>
          )}
          {target === 'cloud' && (
            <span
              className={`px-2 py-0.5 text-[11px] font-semibold rounded-full border ${
                keyPresent ? 'bg-emerald-50 text-emerald-700 border-emerald-200' : 'bg-amber-50 text-amber-800 border-amber-200'
              }`}
            >
              {keyPresent ? 'کلید موجود' : 'بدون کلید'}
            </span>
          )}
        </div>
        <span
          className={`text-xs font-medium px-2.5 py-1 rounded-full ${
            config.configured ? 'bg-emerald-50 text-emerald-700 border border-emerald-200' : 'bg-gray-100 text-gray-600'
          }`}
        >
          {config.configured ? 'پیکربندی‌شده' : 'پیکربندی‌نشده'}
        </span>
      </div>

      <div className="grid grid-cols-1 md:grid-cols-2 gap-4 text-xs">
        <label className="space-y-1">
          <span className="block font-semibold text-gray-700">نام ارائه‌دهنده</span>
          <input className={inputClass} dir="ltr" value={form.name} onChange={set('name')} disabled={busy !== null} />
        </label>
        <label className="space-y-1">
          <span className="block font-semibold text-gray-700">نوع API</span>
          <select className={inputClass} dir="ltr" value={form.apiType} onChange={set('apiType')} disabled={busy !== null}>
            {settings.apiTypes.map((t) => (
              <option key={t} value={t}>
                {API_TYPE_LABELS[t] ?? t}
              </option>
            ))}
          </select>
        </label>
        <label className="space-y-1 md:col-span-2">
          <span className="block font-semibold text-gray-700">آدرس پایانه (Endpoint)</span>
          <input
            className={`${inputClass} font-mono`}
            dir="ltr"
            placeholder={target === 'cloud' ? 'https://api.example.com/v1' : 'http://ollama:11434/v1'}
            value={form.endpoint}
            onChange={set('endpoint')}
            disabled={busy !== null}
          />
        </label>
        <label className="space-y-1">
          <span className="block font-semibold text-gray-700">مدل</span>
          <div className="flex gap-2">
            <input
              className={`${inputClass} font-mono`}
              dir="ltr"
              list={listId}
              value={form.model}
              onChange={set('model')}
              disabled={busy !== null}
            />
            <button type="button" className={`${buttonNeutral} whitespace-nowrap`} onClick={handleListModels} disabled={busy !== null || !config.endpoint}>
              {busy === 'models' ? '...' : 'فهرست مدل‌ها'}
            </button>
          </div>
          <datalist id={listId}>
            {models.map((m) => (
              <option key={m} value={m} />
            ))}
          </datalist>
        </label>
        <label className="space-y-1">
          <span className="block font-semibold text-gray-700">سطح استدلال (Effort)</span>
          <select className={inputClass} dir="ltr" value={form.effort} onChange={set('effort')} disabled={busy !== null}>
            {settings.efforts.map((e) => (
              <option key={e || 'unset'} value={e}>
                {EFFORT_LABELS[e] ?? e}
              </option>
            ))}
          </select>
        </label>
      </div>

      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-[11px] text-gray-500">
          {config.fromUi
            ? 'این تنظیمات در همین صفحه ذخیره شده و بر مقادیر .env سرور مقدم است.'
            : `مقادیر فعلی از متغیرهای محیطی سرور (${target === 'cloud' ? 'AiProvider__*' : 'LocalAi__*'}) خوانده می‌شود.`}
        </span>
        <div className="flex gap-2">
          <button type="button" className={buttonNeutral} onClick={handleTest} disabled={busy !== null || dirty}>
            {busy === 'test' ? 'در حال آزمون...' : 'آزمون اتصال'}
          </button>
          <button type="button" className={buttonPrimary} onClick={handleSave} disabled={busy !== null || !dirty}>
            {busy === 'save' ? 'در حال ذخیره...' : 'ذخیره تنظیمات'}
          </button>
        </div>
      </div>
      {dirty && <p className="text-[11px] text-amber-700">تغییرات ذخیره نشده‌اند؛ آزمون اتصال پس از ذخیره روی تنظیمات تازه انجام می‌شود.</p>}

      {target === 'cloud' && (
        <div className="pt-4 border-t border-gray-200 space-y-2">
          <div className="flex flex-wrap items-center gap-2 text-xs">
            <h3 className="font-bold text-gray-800">کلید API</h3>
            <span className="text-gray-500">منبع: {KEY_SOURCE_LABELS[keySource] ?? keySource}</span>
          </div>
          {settings.keyStorageAvailable ? (
            <>
              <div className="flex flex-wrap items-center gap-2">
                <input
                  type="password"
                  autoComplete="off"
                  dir="ltr"
                  className={`${inputClass} max-w-sm font-mono`}
                  placeholder={keySource === 'ui' ? 'کلید جایگزین…' : 'کلید API را وارد کنید…'}
                  value={keyInput}
                  onChange={(e) => setKeyInput(e.target.value)}
                  disabled={busy !== null}
                />
                <button type="button" className={buttonNeutral} onClick={handleSaveKey} disabled={busy !== null || !keyInput.trim()}>
                  {busy === 'key' ? '...' : keySource === 'ui' ? 'جایگزینی کلید' : 'ذخیره کلید'}
                </button>
                <button type="button" className={buttonNeutral} onClick={handleTest} disabled={busy !== null || !keyPresent || dirty}>
                  آزمون کلید
                </button>
                <button type="button" className={buttonDanger} onClick={handleDeleteKey} disabled={busy !== null || keySource !== 'ui'}>
                  {busy === 'deleteKey' ? '...' : 'حذف کلید'}
                </button>
              </div>
              <p className="text-[11px] text-gray-500">
                کلید به‌صورت رمزنگاری‌شده فقط روی سرور (خارج از پایگاه داده و پشتیبان‌ها) نگه‌داری می‌شود و هرگز نمایش داده نمی‌شود.
              </p>
            </>
          ) : (
            <p className="text-[11px] text-gray-500">
              ذخیره کلید از این صفحه روی این نصب فعال نیست (AiSecrets__Directory)؛ کلید از AI_PROVIDER_API_KEY در .env سرور خوانده می‌شود.
            </p>
          )}
        </div>
      )}

      <NoticeBox notice={notice} />
    </section>
  );
}

export function AiSettings() {
  const [settings, setSettings] = useState<AiSettingsResponse | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  // Cloud toggle state
  const [approvalNote, setApprovalNote] = useState('');
  const [noteError, setNoteError] = useState<string | null>(null);
  const [savingCloud, setSavingCloud] = useState(false);
  const [actionSuccess, setActionSuccess] = useState<string | null>(null);

  const loadSettings = async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await getAiSettings();
      setSettings(data);
    } catch (err) {
      setError(errorMessage(err, 'خطا در بارگذاری تنظیمات هوش مصنوعی.'));
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    loadSettings();
  }, []);

  const handleEnableCloud = async () => {
    const trimmed = approvalNote.trim();
    if (!trimmed) {
      setNoteError('یادداشت تأیید مدیرعامل الزامی است.');
      return;
    }

    setSavingCloud(true);
    setNoteError(null);
    setActionSuccess(null);
    try {
      const updated = await setAiCloud(true, trimmed);
      setSettings(updated);
      setApprovalNote('');
      setActionSuccess('ارائه‌دهنده ابری با موفقیت فعال شد.');
    } catch (err) {
      setNoteError(errorMessage(err, 'خطا در فعال‌سازی ارائه‌دهنده ابری.'));
    } finally {
      setSavingCloud(false);
    }
  };

  const handleDisableCloud = async () => {
    setSavingCloud(true);
    setNoteError(null);
    setActionSuccess(null);
    try {
      const updated = await setAiCloud(false);
      setSettings(updated);
      setActionSuccess('ارائه‌دهنده ابری غیرفعال شد و پاسخ‌گویی به مدل محلی بازگشت.');
    } catch (err) {
      setError(errorMessage(err, 'خطا در غیرفعال‌سازی ارائه‌دهنده ابری.'));
    } finally {
      setSavingCloud(false);
    }
  };

  const handleProviderUpdated = (next: AiSettingsResponse) => {
    setSettings(next);
    setActionSuccess(null);
  };

  if (loading) {
    return (
      <div className="bg-white rounded-xl border border-gray-200 p-12 text-center space-y-3" dir="rtl">
        <div className="inline-block h-8 w-8 animate-spin rounded-full border-4 border-solid border-blue-600 border-r-transparent align-[-0.125em]" />
        <p className="text-xs font-medium text-gray-600">در حال دریافت تنظیمات هوش مصنوعی...</p>
      </div>
    );
  }

  if (error || !settings) {
    return (
      <div role="alert" className="p-4 bg-rose-50 border border-rose-200 text-rose-800 text-xs rounded-xl font-medium" dir="rtl">
        {error || 'تنظیمات در دسترس نیست.'}
      </div>
    );
  }

  return (
    <div className="max-w-4xl mx-auto space-y-6" dir="rtl">
      {/* Header */}
      <header className="space-y-1">
        <h1 className="text-xl font-bold text-gray-900">تنظیمات ارائه‌دهنده هوش مصنوعی</h1>
        <p className="text-xs text-gray-600">
          ویرایش ارائه‌دهنده‌ها (آدرس، نوع API، مدل، سطح استدلال و کلید)، آزمون اتصال و ضوابط فعال‌سازی مدل ابری.
        </p>
      </header>

      {/* Overview Status Card */}
      <section className="bg-white rounded-xl border border-gray-200 p-6 shadow-xs space-y-4">
        <div className="flex flex-wrap items-center justify-between gap-4 pb-4 border-b border-gray-100">
          <div>
            <span className="text-xs text-gray-500">ارائه‌دهنده پاسخ‌گو در حال حاضر:</span>
            <div className="text-base font-bold text-gray-900 mt-0.5">
              {settings.answeringProvider === 'cloud' ? (
                <span className="text-purple-700">ارائه‌دهنده ابری (Cloud)</span>
              ) : (
                <span className="text-emerald-700">ارائه‌دهنده محلی شرکت (Local Default)</span>
              )}
            </div>
          </div>
          <span
            className={`px-3 py-1 rounded-full text-xs font-semibold ${
              settings.answeringProvider === 'cloud' ? 'bg-purple-100 text-purple-800' : 'bg-emerald-100 text-emerald-800'
            }`}
          >
            {settings.answeringProvider === 'cloud' ? 'پاسخ‌گویی ابری' : 'پاسخ‌گویی محلی'}
          </span>
        </div>

        {/* Aggregates-only notice */}
        <div className="p-3 bg-blue-50 border border-blue-200 text-blue-900 text-xs rounded-lg font-medium leading-relaxed">
          {settings.aggregatesOnlyNotice}
        </div>

        {actionSuccess && (
          <div role="status" className="p-3 bg-emerald-50 border border-emerald-200 text-emerald-800 text-xs rounded-lg font-medium">
            {actionSuccess}
          </div>
        )}
      </section>

      <ProviderCard target="local" settings={settings} onUpdated={handleProviderUpdated} />
      <ProviderCard target="cloud" settings={settings} onUpdated={handleProviderUpdated} />

      {/* Cloud Enable/Disable Controls (owner approval) */}
      <section className="bg-white rounded-xl border border-gray-200 p-6 shadow-xs space-y-3">
        <div className="flex items-center justify-between">
          <h2 className="text-sm font-bold text-gray-900">فعال‌سازی ارائه‌دهنده ابری و تأیید مالک</h2>
          <span
            className={`text-xs font-medium px-2.5 py-1 rounded-full ${
              settings.cloud.enabled ? 'bg-purple-100 text-purple-800' : 'bg-gray-100 text-gray-600'
            }`}
          >
            {settings.cloud.enabled ? 'فعال‌شده' : 'غیرفعال'}
          </span>
        </div>
        <p className="text-[11px] text-gray-500">
          تغییر نام یا آدرس ارائه‌دهنده ابری، تأیید مالک را لغو می‌کند و فعال‌سازی دوباره به یادداشت تأیید تازه نیاز دارد.
        </p>

        {settings.cloud.enabled ? (
          <div className="space-y-3 bg-purple-50/50 p-4 rounded-lg border border-purple-100">
            <p className="text-xs text-purple-900 leading-relaxed font-medium">
              ارائه‌دهنده ابری در حال حاضر فعال است و تمام پرسش‌های خرید به صورت نتایج تجمیعی به این ارائه‌دهنده ارسال می‌شوند.
              {settings.cloud.ownerApprovalRecorded && ' (تأییدیه مدیرعامل در سوابق سامانه ثبت شده است.)'}
            </p>
            <button
              type="button"
              onClick={handleDisableCloud}
              disabled={savingCloud}
              className="px-4 py-2 rounded-lg text-xs font-semibold text-white bg-rose-600 hover:bg-rose-700 transition cursor-pointer focus:outline-hidden focus:ring-2 focus:ring-rose-600"
            >
              {savingCloud ? 'در حال اعمال...' : 'غیرفعال‌سازی ارائه‌دهنده ابری و بازگشت به مدل محلی'}
            </button>
          </div>
        ) : (
          <div className="space-y-3 bg-gray-50 p-4 rounded-lg border border-gray-200">
            <label htmlFor="owner-approval-note" className="block text-xs font-semibold text-gray-800">
              یادداشت تأیید مدیرعامل / مالک برای فعال‌سازی ارائه‌دهنده ابری (الزامی):
            </label>
            <input
              id="owner-approval-note"
              type="text"
              value={approvalNote}
              onChange={(e) => setApprovalNote(e.target.value)}
              placeholder="مثال: تأیید مدیرعامل — فقط برای داده‌های تجمیعی خرید"
              className="w-full px-3 py-2 text-xs border border-gray-300 rounded-lg text-gray-900 focus:outline-hidden focus:ring-2 focus:ring-purple-600"
              disabled={savingCloud}
            />
            {noteError && <p className="text-xs text-rose-600 font-medium">{noteError}</p>}
            <button
              type="button"
              onClick={handleEnableCloud}
              disabled={savingCloud}
              className="px-4 py-2 rounded-lg text-xs font-semibold text-white bg-purple-600 hover:bg-purple-700 transition cursor-pointer focus:outline-hidden focus:ring-2 focus:ring-purple-600"
            >
              {savingCloud ? 'در حال فعال‌سازی...' : 'فعال‌سازی ارائه‌دهنده ابری با ثبت تأییدیه'}
            </button>
          </div>
        )}
      </section>
    </div>
  );
}
