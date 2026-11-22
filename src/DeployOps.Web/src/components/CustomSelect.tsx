import { useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { Check, ChevronDown } from 'lucide-react';

export interface SelectOption<T extends string | number = string> {
  value: T;
  label: string;
  description?: string;
  dotClass?: string;
  disabled?: boolean;
}

interface CustomSelectProps<T extends string | number> {
  value: T;
  options: SelectOption<T>[];
  onChange: (value: T) => void;
  placeholder?: string;
  disabled?: boolean;
  size?: 'sm' | 'md';
  className?: string;
  menuMinWidth?: number;
  icon?: ReactNode;
  emptyText?: string;
}

interface PopoverCoords {
  top?: number;
  bottom?: number;
  left: number;
  minWidth: number;
  maxHeight: number;
}

function computePopoverCoords(triggerEl: HTMLElement, minWidthFloor = 0): PopoverCoords {
  const rect = triggerEl.getBoundingClientRect();
  const margin = 8;
  const gap = 6;
  const desiredWidth = Math.max(rect.width, minWidthFloor);
  const left = Math.max(margin, Math.min(rect.left, window.innerWidth - desiredWidth - margin));

  const spaceBelow = window.innerHeight - rect.bottom - margin;
  const spaceAbove = rect.top - margin;

  if (spaceBelow < 210 && spaceAbove > spaceBelow) {
    return {
      bottom: window.innerHeight - rect.top + gap,
      left,
      minWidth: desiredWidth,
      maxHeight: Math.min(272, Math.max(120, spaceAbove - gap)),
    };
  }

  return {
    top: rect.bottom + gap,
    left,
    minWidth: desiredWidth,
    maxHeight: Math.min(272, Math.max(120, spaceBelow - gap)),
  };
}

export function CustomSelect<T extends string | number>({
  value,
  options,
  onChange,
  placeholder = '请选择...',
  disabled = false,
  size = 'md',
  className = '',
  menuMinWidth = 0,
  icon,
  emptyText = '暂无可选项',
}: CustomSelectProps<T>) {
  const [open, setOpen] = useState(false);
  const [highlightedIdx, setHighlightedIdx] = useState(-1);
  const [coords, setCoords] = useState<PopoverCoords | null>(null);

  const triggerRef = useRef<HTMLButtonElement | null>(null);
  const menuRef = useRef<HTMLDivElement | null>(null);

  const selected = useMemo(() => options.find((o) => o.value === value), [options, value]);

  useLayoutEffect(() => {
    if (!open || !triggerRef.current) return;
    setCoords(computePopoverCoords(triggerRef.current, menuMinWidth));
  }, [open, menuMinWidth, options.length]);

  useEffect(() => {
    if (!open) return;

    const currentIdx = options.findIndex((o) => o.value === value && !o.disabled);
    setHighlightedIdx(currentIdx >= 0 ? currentIdx : options.findIndex((o) => !o.disabled));

    const handleMouseDown = (e: MouseEvent) => {
      const target = e.target as Node;
      if (triggerRef.current?.contains(target) || menuRef.current?.contains(target)) {
        return;
      }
      setOpen(false);
    };

    const handleScroll = (e: Event) => {
      if (menuRef.current && e.target instanceof Node && menuRef.current.contains(e.target)) {
        return;
      }
      setOpen(false);
    };

    const handleResize = () => setOpen(false);

    document.addEventListener('mousedown', handleMouseDown);
    window.addEventListener('scroll', handleScroll, true);
    window.addEventListener('resize', handleResize);
    return () => {
      document.removeEventListener('mousedown', handleMouseDown);
      window.removeEventListener('scroll', handleScroll, true);
      window.removeEventListener('resize', handleResize);
    };
  }, [open, options, value]);

  const handleKeyDown = (e: React.KeyboardEvent<HTMLButtonElement>) => {
    if (disabled) return;

    if (!open) {
      if (e.key === 'Enter' || e.key === ' ' || e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        e.preventDefault();
        setOpen(true);
      }
      return;
    }

    if (e.key === 'Escape') {
      e.preventDefault();
      setOpen(false);
      triggerRef.current?.focus();
      return;
    }

    if (e.key === 'ArrowDown') {
      e.preventDefault();
      for (let step = 1; step <= options.length; step++) {
        const next = (highlightedIdx + step) % options.length;
        if (!options[next]?.disabled) {
          setHighlightedIdx(next);
          break;
        }
      }
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      for (let step = 1; step <= options.length; step++) {
        const next = (highlightedIdx - step + options.length) % options.length;
        if (!options[next]?.disabled) {
          setHighlightedIdx(next);
          break;
        }
      }
    } else if (e.key === 'Enter') {
      e.preventDefault();
      const target = options[highlightedIdx];
      if (target && !target.disabled) {
        onChange(target.value);
        setOpen(false);
      }
    }
  };

  const sizeClasses = size === 'sm' ? 'px-2.5 py-1.5 text-xs rounded-lg gap-1.5' : 'px-3 py-2 text-sm rounded-lg gap-2';

  return (
    <>
      <button
        ref={triggerRef}
        type="button"
        disabled={disabled}
        aria-haspopup="listbox"
        aria-expanded={open}
        onClick={() => !disabled && setOpen((v) => !v)}
        onKeyDown={handleKeyDown}
        className={`inline-flex items-center justify-between border transition-colors text-left select-none ${sizeClasses} ${
          open
            ? 'border-indigo-500 ring-2 ring-indigo-500/30 bg-white dark:bg-slate-950'
            : 'border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 hover:border-slate-400 dark:hover:border-slate-600'
        } text-slate-800 dark:text-slate-100 disabled:opacity-50 disabled:cursor-not-allowed focus:outline-none ${className}`}
      >
        <span className="flex items-center gap-2 min-w-0 flex-1">
          {icon && <span className="text-slate-400 shrink-0">{icon}</span>}
          {selected?.dotClass && <span className={`w-2 h-2 rounded-full shrink-0 ${selected.dotClass}`} />}
          <span className={`truncate ${selected ? '' : 'text-slate-400'}`}>
            {selected ? selected.label : placeholder}
          </span>
        </span>
        <ChevronDown
          className={`w-3.5 h-3.5 text-slate-400 shrink-0 transition-transform duration-150 ${open ? 'rotate-180 text-indigo-500' : ''}`}
        />
      </button>

      {open &&
        coords &&
        createPortal(
          <div
            ref={menuRef}
            role="listbox"
            style={{
              position: 'fixed',
              top: coords.top,
              bottom: coords.bottom,
              left: coords.left,
              minWidth: coords.minWidth,
              maxHeight: coords.maxHeight,
            }}
            className="z-[120] overflow-y-auto rounded-xl border border-slate-200 dark:border-slate-700/90 bg-white/95 dark:bg-slate-900/95 backdrop-blur-md shadow-xl shadow-slate-900/15 dark:shadow-black/45 p-1"
          >
            {options.length === 0 ? (
              <div className="px-3 py-2.5 text-xs text-slate-400 text-center">{emptyText}</div>
            ) : (
              options.map((opt, idx) => {
                const isSelected = opt.value === value;
                const isHighlighted = idx === highlightedIdx;
                return (
                  <button
                    key={String(opt.value)}
                    type="button"
                    role="option"
                    aria-selected={isSelected}
                    disabled={opt.disabled}
                    onMouseEnter={() => setHighlightedIdx(idx)}
                    onClick={() => {
                      if (opt.disabled) return;
                      onChange(opt.value);
                      setOpen(false);
                      triggerRef.current?.focus();
                    }}
                    className={`w-full flex items-center justify-between gap-2.5 px-2.5 py-2 rounded-lg text-left transition-colors ${
                      opt.disabled
                        ? 'opacity-40 cursor-not-allowed'
                        : isSelected
                        ? 'bg-indigo-50 dark:bg-indigo-500/15 text-indigo-700 dark:text-indigo-300 font-medium'
                        : isHighlighted
                        ? 'bg-slate-100 dark:bg-slate-800/80 text-slate-900 dark:text-slate-100'
                        : 'text-slate-700 dark:text-slate-200 hover:bg-slate-100 dark:hover:bg-slate-800/70'
                    }`}
                  >
                    <div className="flex items-start gap-2 min-w-0 flex-1">
                      {opt.dotClass && <span className={`w-2 h-2 rounded-full shrink-0 mt-1.5 ${opt.dotClass}`} />}
                      <div className="min-w-0 flex-1">
                        <div className="text-xs sm:text-[13px] leading-snug truncate">{opt.label}</div>
                        {opt.description && (
                          <div className="text-[11px] text-slate-400 font-mono truncate mt-0.5">{opt.description}</div>
                        )}
                      </div>
                    </div>
                    {isSelected && <Check className="w-3.5 h-3.5 text-indigo-500 shrink-0" />}
                  </button>
                );
              })
            )}
          </div>,
          document.body
        )}
    </>
  );
}

interface ComboSelectProps {
  value: string;
  onChange: (value: string) => void;
  options: SelectOption<string>[];
  placeholder?: string;
  className?: string;
  emptyText?: string;
}

export function ComboSelect({
  value,
  onChange,
  options,
  placeholder,
  className = '',
  emptyText = '未发现远端服务，可直接手动输入',
}: ComboSelectProps) {
  const [open, setOpen] = useState(false);
  const [showAll, setShowAll] = useState(false);
  const [coords, setCoords] = useState<PopoverCoords | null>(null);

  const containerRef = useRef<HTMLDivElement | null>(null);
  const menuRef = useRef<HTMLDivElement | null>(null);

  const filtered = useMemo(() => {
    if (showAll || !value.trim()) return options;
    const kw = value.trim().toLowerCase();
    return options.filter(
      (o) => o.label.toLowerCase().includes(kw) || (o.description ?? '').toLowerCase().includes(kw)
    );
  }, [options, value, showAll]);

  useLayoutEffect(() => {
    if (!open || !containerRef.current) return;
    setCoords(computePopoverCoords(containerRef.current));
  }, [open, filtered.length]);

  useEffect(() => {
    if (!open) return;

    const handleMouseDown = (e: MouseEvent) => {
      const target = e.target as Node;
      if (containerRef.current?.contains(target) || menuRef.current?.contains(target)) {
        return;
      }
      setOpen(false);
    };

    const handleScroll = (e: Event) => {
      if (menuRef.current && e.target instanceof Node && menuRef.current.contains(e.target)) {
        return;
      }
      setOpen(false);
    };

    const handleResize = () => setOpen(false);

    document.addEventListener('mousedown', handleMouseDown);
    window.addEventListener('scroll', handleScroll, true);
    window.addEventListener('resize', handleResize);
    return () => {
      document.removeEventListener('mousedown', handleMouseDown);
      window.removeEventListener('scroll', handleScroll, true);
      window.removeEventListener('resize', handleResize);
    };
  }, [open]);

  return (
    <>
      <div
        ref={containerRef}
        className={`flex items-center rounded-lg border transition-colors bg-white dark:bg-slate-950 ${
          open
            ? 'border-indigo-500 ring-2 ring-indigo-500/30'
            : 'border-slate-300 dark:border-slate-700 hover:border-slate-400 dark:hover:border-slate-600'
        } ${className}`}
      >
        <input
          value={value}
          onFocus={() => {
            setShowAll(false);
            setOpen(true);
          }}
          onChange={(e) => {
            setShowAll(false);
            onChange(e.target.value);
            if (!open) setOpen(true);
          }}
          onKeyDown={(e) => {
            if (e.key === 'Escape') setOpen(false);
          }}
          placeholder={placeholder}
          className="flex-1 px-3 py-2 text-sm font-mono bg-transparent text-slate-900 dark:text-slate-100 focus:outline-none min-w-0"
        />
        <button
          type="button"
          tabIndex={-1}
          onClick={() => {
            setShowAll(true);
            setOpen((v) => !v);
          }}
          className="px-2.5 py-2 text-slate-400 hover:text-slate-600 dark:hover:text-slate-200"
          title="展开可选服务"
        >
          <ChevronDown className={`w-3.5 h-3.5 transition-transform duration-150 ${open ? 'rotate-180 text-indigo-500' : ''}`} />
        </button>
      </div>

      {open &&
        coords &&
        createPortal(
          <div
            ref={menuRef}
            style={{
              position: 'fixed',
              top: coords.top,
              bottom: coords.bottom,
              left: coords.left,
              minWidth: coords.minWidth,
              maxHeight: coords.maxHeight,
            }}
            className="z-[120] overflow-y-auto rounded-xl border border-slate-200 dark:border-slate-700/90 bg-white/95 dark:bg-slate-900/95 backdrop-blur-md shadow-xl shadow-slate-900/15 dark:shadow-black/45 p-1"
          >
            {filtered.length === 0 ? (
              <div className="px-3 py-2.5 text-xs text-slate-400 text-center">{emptyText}</div>
            ) : (
              filtered.map((opt) => {
                const isSelected = opt.value === value;
                return (
                  <button
                    key={opt.value}
                    type="button"
                    onClick={() => {
                      onChange(opt.value);
                      setOpen(false);
                    }}
                    className={`w-full flex items-center justify-between gap-2 px-2.5 py-2 rounded-lg text-left transition-colors ${
                      isSelected
                        ? 'bg-indigo-50 dark:bg-indigo-500/15 text-indigo-700 dark:text-indigo-300 font-medium'
                        : 'text-slate-700 dark:text-slate-200 hover:bg-slate-100 dark:hover:bg-slate-800/70'
                    }`}
                  >
                    <div className="flex items-start gap-2 min-w-0 flex-1">
                      {opt.dotClass && <span className={`w-2 h-2 rounded-full shrink-0 mt-1.5 ${opt.dotClass}`} />}
                      <div className="min-w-0 flex-1">
                        <div className="text-xs font-mono truncate">{opt.label}</div>
                        {opt.description && <div className="text-[11px] text-slate-400 truncate mt-0.5">{opt.description}</div>}
                      </div>
                    </div>
                    {isSelected && <Check className="w-3.5 h-3.5 text-indigo-500 shrink-0" />}
                  </button>
                );
              })
            )}
          </div>,
          document.body
        )}
    </>
  );
}
