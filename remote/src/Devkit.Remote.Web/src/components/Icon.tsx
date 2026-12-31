import type { ReactNode } from 'react';

export type IconName = 'grid' | 'folder' | 'branch' | 'terminal' | 'plus' | 'search' | 'arrow' | 'dots' | 'file' | 'diff' | 'sidebar-left' | 'sidebar-right';

export function Icon({ name }: { name: IconName }) {
  const paths: Record<IconName, ReactNode> = {
    grid: <><rect x="3" y="3" width="7" height="7" rx="1" /><rect x="14" y="3" width="7" height="7" rx="1" /><rect x="3" y="14" width="7" height="7" rx="1" /><rect x="14" y="14" width="7" height="7" rx="1" /></>,
    folder: <><path d="M3 6.5A1.5 1.5 0 0 1 4.5 5h5l2 2h8A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z" /></>,
    file: <path d="M6 3h8l4 4v14H6zM14 3v5h4M9 12h6m-6 4h6" />,
    diff: <path d="M6 3h8l4 4v14H6zM14 3v5h4M9 12h6m-3-3v6m-3 3h6" />,
    branch: <><circle cx="7" cy="5" r="2" /><circle cx="17" cy="19" r="2" /><circle cx="17" cy="5" r="2" /><path d="M7 7v5a7 7 0 0 0 7 7h1M17 7v4a4 4 0 0 1-4 4h-1" /></>,
    terminal: <><path d="m4 17 5-5-5-5M12 19h8" /></>,
    plus: <><path d="M12 5v14M5 12h14" /></>,
    search: <><circle cx="10.8" cy="10.8" r="6.8" /><path d="m16 16 4.5 4.5" /></>,
    arrow: <><path d="M5 12h14M13 6l6 6-6 6" /></>,
    dots: <><circle cx="5" cy="12" r="1" /><circle cx="12" cy="12" r="1" /><circle cx="19" cy="12" r="1" /></>,
    'sidebar-left': <><rect x="3" y="5" width="18" height="14" rx="2" /><path d="M9 5v14" /></>,
    'sidebar-right': <><rect x="3" y="5" width="18" height="14" rx="2" /><path d="M15 5v14" /></>,
  };
  return <svg className="icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{paths[name]}</svg>;
}

