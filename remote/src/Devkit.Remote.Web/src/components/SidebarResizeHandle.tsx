import { useRef, useState } from 'react';

const sizes = {
  left: { initial: 244, min: 180, max: 480 },
  right: { initial: 280, min: 230, max: 520 },
};

function storageKey(side: 'left' | 'right') {
  return `devkit.remote.sidebar.${side}.width`;
}

export function useSidebarWidth(side: 'left' | 'right') {
  return useState(() => {
    const { initial, min, max } = sizes[side];
    try {
      const saved = Number(localStorage.getItem(storageKey(side)));
      if (Number.isFinite(saved) && saved >= min && saved <= max) return saved;
    } catch { /* The browser may block local storage. */ }
    return initial;
  });
}

export function SidebarResizeHandle({ side, label, controls, width, onResize }: {
  side: 'left' | 'right';
  label: string;
  controls: string;
  width: number;
  onResize: (width: number) => void;
}) {
  const drag = useRef<{ pointerId: number; x: number; width: number; preferred: number } | null>(null);
  const { min, max } = sizes[side];
  const direction = side === 'left' ? 1 : -1;

  function resize(value: number, save: boolean) {
    const available = Math.min(max, Math.floor(window.innerWidth * 0.32));
    const next = Math.max(min, Math.min(available, Math.round(value)));
    onResize(next);
    if (save) {
      try { localStorage.setItem(storageKey(side), String(next)); }
      catch { /* Resizing still works when storage is unavailable. */ }
    }
  }

  return <div
    className={`sidebar-resize sidebar-resize-${side}`}
    role="separator"
    tabIndex={0}
    aria-label={label}
    aria-orientation="vertical"
    aria-controls={controls}
    aria-valuemin={min}
    aria-valuemax={max}
    aria-valuenow={width}
    onPointerDown={event => {
      if (!event.isPrimary || event.button !== 0) return;
      event.currentTarget.focus();
      event.currentTarget.setPointerCapture(event.pointerId);
      drag.current = {
        pointerId: event.pointerId,
        x: event.clientX,
        width: event.currentTarget.parentElement!.getBoundingClientRect().width,
        preferred: width,
      };
    }}
    onPointerMove={event => {
      const start = drag.current;
      if (start?.pointerId === event.pointerId) resize(start.width + direction * (event.clientX - start.x), false);
    }}
    onPointerUp={event => {
      const start = drag.current;
      if (start?.pointerId !== event.pointerId) return;
      if (event.clientX === start.x) onResize(start.preferred);
      else resize(start.width + direction * (event.clientX - start.x), true);
      drag.current = null;
    }}
    onLostPointerCapture={event => {
      const start = drag.current;
      if (start?.pointerId !== event.pointerId) return;
      drag.current = null;
      onResize(start.preferred);
    }}
    onKeyDown={event => {
      const actual = event.currentTarget.parentElement!.getBoundingClientRect().width || width;
      const step = event.shiftKey ? 40 : 10;
      const values: Record<string, number> = {
        ArrowLeft: actual - direction * step, ArrowRight: actual + direction * step, Home: min, End: max,
      };
      if (!Object.hasOwn(values, event.key)) return;
      event.preventDefault();
      resize(values[event.key], true);
    }}
  />;
}
