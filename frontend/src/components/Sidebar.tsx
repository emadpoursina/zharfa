import { useEffect, useState, type ReactNode } from 'react';

export interface SidebarItem<Id extends string> {
  id: Id;
  label: string;
  icon: IconName;
}

export interface SidebarGroup<Id extends string> {
  /** Group heading; null for the main group, which has none. */
  title: string | null;
  items: ReadonlyArray<SidebarItem<Id>>;
}

const COLLAPSED_KEY = 'zharfa.sidebar.collapsed';

function readCollapsed(): boolean {
  try {
    return window.localStorage.getItem(COLLAPSED_KEY) === '1';
  } catch {
    return false;
  }
}

/**
 * Side navigation of the shell. On desktop it is a rail on the start (right, RTL) side that collapses to icons only;
 * the choice is kept in localStorage. Below `md` it is a drawer opened from the header's menu button.
 */
export function Sidebar<Id extends string>({
  groups,
  currentId,
  onSelect,
  mobileOpen,
  onMobileClose,
}: {
  groups: ReadonlyArray<SidebarGroup<Id>>;
  currentId: Id | null;
  onSelect: (id: Id) => void;
  mobileOpen: boolean;
  onMobileClose: () => void;
}) {
  const [collapsed, setCollapsed] = useState(readCollapsed);

  useEffect(() => {
    try {
      window.localStorage.setItem(COLLAPSED_KEY, collapsed ? '1' : '0');
    } catch {
      // Storage unavailable: the choice lasts for this page only.
    }
  }, [collapsed]);

  // Escape closes the mobile drawer.
  useEffect(() => {
    if (!mobileOpen) {
      return;
    }
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        onMobileClose();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [mobileOpen, onMobileClose]);

  // The drawer always shows labels; only the desktop rail collapses.
  const renderNav = (narrow: boolean) => (
    <nav aria-label="بخش‌های سامانه" className="flex-1 overflow-y-auto py-3 space-y-4">
      {groups.map((group, index) => (
        <div key={group.title ?? `group-${index}`} className="space-y-1">
          {group.title &&
            (narrow ? (
              <div className="mx-3 border-t border-gray-200" aria-hidden="true" />
            ) : (
              <div className="px-4 pb-1 text-xs font-semibold text-gray-400">{group.title}</div>
            ))}
          <ul className="space-y-0.5 px-2">
            {group.items.map((item) => {
              const active = item.id === currentId;
              return (
                <li key={item.id}>
                  <button
                    type="button"
                    aria-current={active ? 'page' : undefined}
                    title={narrow ? item.label : undefined}
                    onClick={() => {
                      onSelect(item.id);
                      onMobileClose();
                    }}
                    className={`w-full flex items-center gap-3 rounded-lg py-2 text-sm font-medium transition cursor-pointer ${
                      narrow ? 'justify-center px-0' : 'px-3 text-right'
                    } ${active ? 'bg-blue-50 text-blue-700' : 'text-gray-700 hover:bg-gray-100'}`}
                  >
                    <Icon name={item.icon} className={`h-5 w-5 shrink-0 ${active ? 'text-blue-600' : 'text-gray-500'}`} />
                    {narrow ? <span className="sr-only">{item.label}</span> : <span className="truncate">{item.label}</span>}
                  </button>
                </li>
              );
            })}
          </ul>
        </div>
      ))}
    </nav>
  );

  return (
    <>
      {/* Desktop rail */}
      <aside
        className={`no-print hidden md:flex flex-col shrink-0 self-start bg-white border-l border-gray-200 sticky top-0 h-screen transition-[width] duration-200 ${
          collapsed ? 'w-16' : 'w-64'
        }`}
      >
        <div className="border-b border-gray-200 p-2">
          <button
            type="button"
            onClick={() => setCollapsed((value) => !value)}
            aria-expanded={!collapsed}
            title={collapsed ? 'باز کردن منو' : 'بستن منو'}
            className={`w-full flex items-center gap-3 rounded-lg py-2 text-sm text-gray-600 hover:bg-gray-100 transition cursor-pointer ${
              collapsed ? 'justify-center px-0' : 'px-3'
            }`}
          >
            <Icon name={collapsed ? 'chevronLeft' : 'chevronRight'} className="h-5 w-5 shrink-0" />
            {collapsed ? <span className="sr-only">باز کردن منو</span> : <span>بستن منو</span>}
          </button>
        </div>
        {renderNav(collapsed)}
      </aside>

      {/* Mobile drawer */}
      {mobileOpen && (
        <div className="no-print md:hidden fixed inset-0 z-40 flex" role="dialog" aria-modal="true" aria-label="منو">
          <aside className="relative z-10 w-72 max-w-[85%] h-full bg-white shadow-xl flex flex-col">
            <div className="flex items-center justify-between px-4 py-3 border-b border-gray-200">
              <span className="text-sm font-semibold text-gray-800">منو</span>
              <button
                type="button"
                onClick={onMobileClose}
                className="p-1.5 rounded-lg text-gray-500 hover:bg-gray-100 cursor-pointer"
                aria-label="بستن منو"
              >
                <Icon name="close" className="h-5 w-5" />
              </button>
            </div>
            {renderNav(false)}
          </aside>
          <button type="button" aria-label="بستن منو" onClick={onMobileClose} className="flex-1 bg-black/30 cursor-default" />
        </div>
      )}
    </>
  );
}

/** Button that opens the mobile drawer; hidden on desktop, where the rail is always shown. */
export function SidebarMenuButton({ onClick }: { onClick: () => void }) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-label="باز کردن منو"
      className="md:hidden p-2 rounded-lg text-gray-600 hover:bg-gray-100 cursor-pointer"
    >
      <Icon name="menu" className="h-5 w-5" />
    </button>
  );
}

export type IconName =
  | 'overview'
  | 'vendors'
  | 'financials'
  | 'reports'
  | 'compare'
  | 'assistant'
  | 'saved'
  | 'sync'
  | 'users'
  | 'audit'
  | 'quality'
  | 'ai'
  | 'update'
  | 'demo'
  | 'chevronLeft'
  | 'chevronRight'
  | 'menu'
  | 'close';

/** Outline icons drawn inline (24×24, stroke), so the shell needs no icon dependency. */
const ICON_PATHS: Record<IconName, ReactNode> = {
  overview: <path d="M3 13h8V3H3zM13 21h8V11h-8zM3 21h8v-6H3zM13 3v6h8V3z" />,
  vendors: (
    <>
      <path d="M3 21V8l9-5 9 5v13" />
      <path d="M9 21v-6h6v6M3 21h18" />
    </>
  ),
  financials: (
    <>
      <rect x="2" y="6" width="20" height="12" rx="2" />
      <circle cx="12" cy="12" r="2.5" />
      <path d="M6 10v4M18 10v4" />
    </>
  ),
  reports: (
    <>
      <path d="M4 20V4M4 20h16" />
      <path d="M8 16v-4M12 16V8M16 16v-6" />
    </>
  ),
  compare: <path d="M7 4v16M17 4v16M3 8l4-4 4 4M13 16l4 4 4-4" />,
  assistant: (
    <>
      <path d="M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.6A8 8 0 1 1 21 12z" />
      <path d="M9 11h.01M12 11h.01M15 11h.01" />
    </>
  ),
  saved: <path d="M6 3h12v18l-6-4-6 4z" />,
  sync: (
    <>
      <path d="M20 11A8 8 0 0 0 5.3 6.3L3 9M3 4v5h5" />
      <path d="M4 13a8 8 0 0 0 14.7 4.7L21 15M21 20v-5h-5" />
    </>
  ),
  users: (
    <>
      <circle cx="9" cy="8" r="3.5" />
      <path d="M2.5 20a6.5 6.5 0 0 1 13 0" />
      <path d="M16 4.5a3.5 3.5 0 0 1 0 7M18 14a6.5 6.5 0 0 1 3.5 6" />
    </>
  ),
  audit: (
    <>
      <path d="M8 4h8v3H8z" />
      <path d="M16 5h3v16H5V5h3" />
      <path d="M8.5 11h7M8.5 15h5" />
    </>
  ),
  quality: (
    <>
      <path d="M12 3l8 3v6c0 4.5-3.4 8-8 9-4.6-1-8-4.5-8-9V6z" />
      <path d="M8.5 12l2.5 2.5 4.5-5" />
    </>
  ),
  ai: (
    <>
      <rect x="6" y="6" width="12" height="12" rx="2" />
      <path d="M10 10h4v4h-4zM9 2v4M15 2v4M9 18v4M15 18v4M2 9h4M2 15h4M18 9h4M18 15h4" />
    </>
  ),
  update: (
    <>
      <path d="M12 16V4" />
      <path d="M7 9l5-5 5 5" />
      <path d="M5 20h14" />
    </>
  ),
  demo: (
    <>
      <rect x="3" y="4" width="18" height="13" rx="2" />
      <path d="M8 21h8M12 17v4M10 8.5v5l4-2.5z" />
    </>
  ),
  chevronLeft: <path d="M15 6l-6 6 6 6" />,
  chevronRight: <path d="M9 6l6 6-6 6" />,
  menu: <path d="M4 6h16M4 12h16M4 18h16" />,
  close: <path d="M6 6l12 12M18 6L6 18" />,
};

function Icon({ name, className }: { name: IconName; className?: string }) {
  return (
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth={1.8}
      strokeLinecap="round"
      strokeLinejoin="round"
      className={className}
      aria-hidden="true"
    >
      {ICON_PATHS[name]}
    </svg>
  );
}
