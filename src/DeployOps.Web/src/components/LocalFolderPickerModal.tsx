import { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { ArrowUp, Check, ChevronRight, ChevronsLeft, Folder, HardDrive, X } from 'lucide-react';
import { fsApi } from '../api/client';
import type { FileSystemBrowseResponseDto } from '../api/types';

interface LocalFolderPickerModalProps {
  open: boolean;
  initialPath?: string;
  onSelect: (path: string) => void;
  onClose: () => void;
}

interface PathSegment {
  label: string;
  fullPath: string;
  isRoot: boolean;
}

function parsePathSegments(currentPath: string): PathSegment[] {
  const normalized = currentPath.replace(/\//g, '\\').trim();
  if (!normalized) return [];

  const driveMatch = /^([a-zA-Z]:)(?:\\(.*))?$/.exec(normalized);
  if (driveMatch) {
    const drive = driveMatch[1];
    const rest = driveMatch[2] ?? '';
    const segments: PathSegment[] = [
      {
        label: drive,
        fullPath: `${drive}\\`,
        isRoot: true,
      },
    ];

    let acc = `${drive}\\`;
    for (const part of rest.split('\\').filter(Boolean)) {
      acc = `${acc}${acc.endsWith('\\') ? '' : '\\'}${part}`;
      segments.push({
        label: part,
        fullPath: acc,
        isRoot: false,
      });
    }

    return segments;
  }

  if (normalized.startsWith('\\\\')) {
    const parts = normalized.split('\\').filter(Boolean);
    if (parts.length >= 2) {
      let acc = `\\\\${parts[0]}\\${parts[1]}`;
      const segments: PathSegment[] = [
        {
          label: acc,
          fullPath: acc,
          isRoot: true,
        },
      ];

      for (let i = 2; i < parts.length; i += 1) {
        acc = `${acc}\\${parts[i]}`;
        segments.push({
          label: parts[i],
          fullPath: acc,
          isRoot: false,
        });
      }

      return segments;
    }
  }

  return [{ label: normalized, fullPath: normalized, isRoot: false }];
}

function PathBreadcrumbBar({
  currentPath,
  loading,
  onNavigate,
}: {
  currentPath?: string | null;
  loading: boolean;
  onNavigate: (path: string) => void;
}) {
  const segments = useMemo(() => (currentPath ? parsePathSegments(currentPath) : []), [currentPath]);
  const [hiddenCount, setHiddenCount] = useState(0);
  const [menuOpen, setMenuOpen] = useState(false);

  const wrapperRef = useRef<HTMLDivElement | null>(null);
  const trackRef = useRef<HTMLDivElement | null>(null);
  const overflowMeasureRef = useRef<HTMLButtonElement | null>(null);
  const sepMeasureRef = useRef<SVGSVGElement | null>(null);
  const segmentMeasureRefs = useRef<(HTMLSpanElement | null)[]>([]);

  useEffect(() => {
    setMenuOpen(false);
  }, [currentPath]);

  useEffect(() => {
    if (!menuOpen) return;

    const handleMouseDown = (event: MouseEvent) => {
      if (wrapperRef.current && !wrapperRef.current.contains(event.target as Node)) {
        setMenuOpen(false);
      }
    };

    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setMenuOpen(false);
      }
    };

    document.addEventListener('mousedown', handleMouseDown);
    document.addEventListener('keydown', handleKeyDown);
    return () => {
      document.removeEventListener('mousedown', handleMouseDown);
      document.removeEventListener('keydown', handleKeyDown);
    };
  }, [menuOpen]);

  useLayoutEffect(() => {
    const trackEl = trackRef.current;
    if (!trackEl || segments.length === 0) {
      setHiddenCount(0);
      return;
    }

    segmentMeasureRefs.current.length = segments.length;

    const recompute = () => {
      const availableWidth = trackEl.clientWidth;
      if (availableWidth <= 0) return;

      const gap = 2; // gap-0.5
      const sepWidth = sepMeasureRef.current?.getBoundingClientRect().width ?? 12;
      const overflowWidth = overflowMeasureRef.current?.offsetWidth ?? 22;
      const segWidths = segments.map((_, idx) => segmentMeasureRefs.current[idx]?.offsetWidth ?? 0);

      const calcTotalWidth = (startIdx: number, withOverflow: boolean) => {
        const visibleLen = segments.length - startIdx;
        let width = 0;
        for (let i = startIdx; i < segments.length; i += 1) {
          width += segWidths[i];
        }
        const sepCount = withOverflow ? visibleLen : Math.max(0, visibleLen - 1);
        const itemCount = (withOverflow ? 1 : 0) + visibleLen + sepCount;
        const gapCount = Math.max(0, itemCount - 1);
        return width + (withOverflow ? overflowWidth : 0) + sepCount * sepWidth + gapCount * gap;
      };

      if (calcTotalWidth(0, false) <= availableWidth + 1) {
        setHiddenCount((prev) => (prev === 0 ? prev : 0));
        return;
      }

      let nextHidden = Math.max(0, segments.length - 1);
      for (let k = 1; k < segments.length; k += 1) {
        if (calcTotalWidth(k, true) <= availableWidth + 1) {
          nextHidden = k;
          break;
        }
      }

      setHiddenCount((prev) => (prev === nextHidden ? prev : nextHidden));
    };

    recompute();

    const observer = new ResizeObserver(recompute);
    observer.observe(trackEl);
    return () => observer.disconnect();
  }, [segments]);

  if (!currentPath) {
    return (
      <div className="flex-1 min-w-0 px-3 py-1.5 text-xs font-mono rounded-lg bg-white dark:bg-slate-900 border border-slate-200 dark:border-slate-800 text-slate-500 truncate">
        我的电脑 / 逻辑驱动器
      </div>
    );
  }

  const visibleSegments = segments.slice(hiddenCount);
  const collapsedSegments = segments.slice(0, hiddenCount);

  return (
    <div ref={wrapperRef} className="relative flex-1 min-w-0">
      <div
        title={currentPath}
        className="w-full min-w-0 h-[30px] px-2 flex items-center rounded-lg bg-white dark:bg-slate-900 border border-slate-200 dark:border-slate-800"
      >
        <div
          ref={trackRef}
          className="relative flex-1 min-w-0 flex items-center gap-0.5 overflow-hidden text-xs font-mono"
        >
          {/* Hidden measurement layer so dynamic folding matches actual rendered widths */}
          <div
            aria-hidden="true"
            className="absolute left-0 top-0 invisible pointer-events-none flex items-center gap-0.5 whitespace-nowrap"
          >
            <button
              ref={overflowMeasureRef}
              type="button"
              tabIndex={-1}
              className="shrink-0 inline-flex items-center justify-center px-1 py-0.5 rounded"
            >
              <ChevronsLeft className="w-3.5 h-3.5" />
            </button>
            <ChevronRight ref={sepMeasureRef} className="w-3 h-3 shrink-0" />
            {segments.map((seg, idx) => (
              <span
                key={`${seg.fullPath}-${idx}`}
                ref={(el) => {
                  segmentMeasureRefs.current[idx] = el;
                }}
                className={idx === segments.length - 1 ? 'shrink-0 px-1.5 py-0.5 font-semibold' : 'shrink-0 px-1.5 py-0.5'}
              >
                {seg.label}
              </span>
            ))}
          </div>

          {hiddenCount > 0 && (
            <>
              <button
                type="button"
                disabled={loading}
                onClick={() => setMenuOpen((prev) => !prev)}
                title="查看被折叠的上级目录"
                aria-expanded={menuOpen}
                className="shrink-0 inline-flex items-center justify-center px-1 py-0.5 rounded hover:bg-slate-100 dark:hover:bg-slate-800 text-slate-500 dark:text-slate-400 disabled:opacity-50"
              >
                <ChevronsLeft className="w-3.5 h-3.5" />
              </button>
              <ChevronRight className="w-3 h-3 text-slate-400 shrink-0" />
            </>
          )}

          {visibleSegments.map((seg, idx) => {
            const isLast = idx === visibleSegments.length - 1;
            if (isLast) {
              return (
                <span
                  key={seg.fullPath}
                  title={currentPath}
                  className="min-w-0 truncate px-1.5 py-0.5 font-semibold text-slate-900 dark:text-slate-100"
                >
                  {seg.label}
                </span>
              );
            }

            return (
              <div key={seg.fullPath} className="flex items-center gap-0.5 shrink-0">
                <button
                  type="button"
                  disabled={loading}
                  onClick={() => onNavigate(seg.fullPath)}
                  title={seg.fullPath}
                  className="shrink-0 px-1.5 py-0.5 rounded text-slate-600 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800 hover:text-indigo-600 dark:hover:text-indigo-400 transition-colors disabled:opacity-50"
                >
                  {seg.label}
                </button>
                <ChevronRight className="w-3 h-3 text-slate-400 shrink-0" />
              </div>
            );
          })}
        </div>
      </div>

      {menuOpen && collapsedSegments.length > 0 && (
        <div className="absolute left-0 top-full mt-1 z-30 min-w-[200px] max-w-[360px] max-h-60 overflow-y-auto rounded-lg border border-slate-200 dark:border-slate-700 bg-white dark:bg-slate-900 shadow-xl py-1">
          {collapsedSegments.map((seg) => (
            <button
              key={seg.fullPath}
              type="button"
              disabled={loading}
              onClick={() => {
                setMenuOpen(false);
                onNavigate(seg.fullPath);
              }}
              title={seg.fullPath}
              className="w-full flex items-center gap-2 px-3 py-1.5 text-left text-slate-700 dark:text-slate-200 hover:bg-indigo-50 dark:hover:bg-indigo-500/10 hover:text-indigo-600 dark:hover:text-indigo-400 transition-colors disabled:opacity-50"
            >
              {seg.isRoot ? (
                <HardDrive className="w-3.5 h-3.5 text-sky-500 shrink-0" />
              ) : (
                <Folder className="w-3.5 h-3.5 text-amber-500 shrink-0" />
              )}
              <span className="truncate font-mono text-xs">{seg.label}</span>
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

export function LocalFolderPickerModal({ open, initialPath, onSelect, onClose }: LocalFolderPickerModalProps) {
  const [data, setData] = useState<FileSystemBrowseResponseDto | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const loadPath = async (path?: string) => {
    setLoading(true);
    setError(null);
    try {
      const res = await fsApi.browse(path);
      setData(res);
    } catch (err) {
      setError(err instanceof Error ? err.message : '读取本地目录失败');
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    if (open) {
      void loadPath(initialPath?.trim() || undefined);
    }
  }, [open, initialPath]);

  if (!open) return null;

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
      <div className="w-full max-w-2xl rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col h-[540px] max-h-[82vh]">
        <div className="flex items-center justify-between px-5 py-3.5 border-b border-slate-200 dark:border-slate-800 shrink-0">
          <div className="flex items-center gap-2">
            <Folder className="w-5 h-5 text-indigo-500" />
            <h3 className="font-semibold text-slate-900 dark:text-slate-100">选择本地 Windows 目录</h3>
          </div>
          <button onClick={onClose} className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800">
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="px-4 py-2.5 bg-slate-50 dark:bg-slate-950/60 border-b border-slate-200 dark:border-slate-800 flex items-center gap-2 shrink-0">
          <button
            type="button"
            onClick={() => void loadPath(data?.parentPath ?? undefined)}
            disabled={!data?.currentPath || loading}
            className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40 shrink-0 whitespace-nowrap"
          >
            <ArrowUp className="w-3.5 h-3.5" />
            上级目录
          </button>
          <button
            type="button"
            onClick={() => void loadPath(undefined)}
            disabled={loading}
            className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 shrink-0 whitespace-nowrap"
          >
            <HardDrive className="w-3.5 h-3.5" />
            此电脑
          </button>
          <PathBreadcrumbBar
            currentPath={data?.currentPath}
            loading={loading}
            onNavigate={(path) => void loadPath(path)}
          />
        </div>

        <div className="flex-1 min-h-0 overflow-y-auto p-3 space-y-1">
          {error && (
            <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-sm text-rose-500">
              {error}
              <button
                type="button"
                onClick={() => void loadPath(undefined)}
                className="ml-3 underline text-xs"
              >
                返回盘符列表
              </button>
            </div>
          )}

          {loading ? (
            <div className="py-12 text-center text-sm text-slate-400">正在加载目录...</div>
          ) : data?.entries.length === 0 ? (
            <div className="py-12 text-center text-sm text-slate-400">此目录下没有子文件夹</div>
          ) : (
            data?.entries.map((entry) => (
              <button
                key={entry.fullPath}
                type="button"
                onClick={() => void loadPath(entry.fullPath)}
                className="w-full flex items-center justify-between px-3 py-2 rounded-lg text-left text-sm hover:bg-indigo-50 dark:hover:bg-indigo-500/10 transition-colors group"
              >
                <div className="flex items-center gap-2.5 min-w-0">
                  {data.currentPath ? (
                    <Folder className="w-4 h-4 text-amber-500 shrink-0" />
                  ) : (
                    <HardDrive className="w-4 h-4 text-sky-500 shrink-0" />
                  )}
                  <span className="font-medium text-slate-700 dark:text-slate-200 truncate">{entry.name}</span>
                </div>
                <span className="text-xs text-slate-400 opacity-0 group-hover:opacity-100">打开 →</span>
              </button>
            ))
          )}
        </div>

        <div className="flex items-center justify-end gap-2 px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 shrink-0">
          <button
            type="button"
            onClick={onClose}
            className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 shrink-0 whitespace-nowrap"
          >
            取消
          </button>
          <button
            type="button"
            disabled={!data?.currentPath}
            onClick={() => {
              if (data?.currentPath) {
                onSelect(data.currentPath);
                onClose();
              }
            }}
            className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-40 shrink-0 whitespace-nowrap"
          >
            <Check className="w-4 h-4" />
            选择当前目录
          </button>
        </div>
      </div>
    </div>
  );
}
