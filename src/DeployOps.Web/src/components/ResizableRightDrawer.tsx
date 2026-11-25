import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';

const DEFAULT_DRAWER_WIDTH = 896; // Matches Tailwind max-w-4xl (56rem)
const DEFAULT_MIN_WIDTH = 480;

interface ResizableRightDrawerProps {
  open: boolean;
  resetKey?: string | number;
  defaultWidth?: number;
  minWidth?: number;
  children: ReactNode;
}

interface ResizableRightDrawerContentProps {
  defaultWidth: number;
  minWidth: number;
  children: ReactNode;
}

function clampDrawerWidth(width: number, minWidth: number): number {
  const maxWidth = window.innerWidth;
  const effectiveMin = Math.min(minWidth, maxWidth);
  return Math.round(Math.max(effectiveMin, Math.min(maxWidth, width)));
}

/**
 * Right-side slide-over drawer whose left edge can be dragged to resize and
 * double-clicked to reset. Unmounts when closed so width always resets to default.
 */
export function ResizableRightDrawer({
  open,
  resetKey,
  defaultWidth = DEFAULT_DRAWER_WIDTH,
  minWidth = DEFAULT_MIN_WIDTH,
  children,
}: ResizableRightDrawerProps) {
  if (!open) return null;

  return (
    <ResizableRightDrawerContent key={resetKey} defaultWidth={defaultWidth} minWidth={minWidth}>
      {children}
    </ResizableRightDrawerContent>
  );
}

function ResizableRightDrawerContent({
  defaultWidth,
  minWidth,
  children,
}: ResizableRightDrawerContentProps) {
  const [customWidth, setCustomWidth] = useState<number | null>(null);
  const [isDragging, setIsDragging] = useState(false);
  const panelRef = useRef<HTMLDivElement | null>(null);
  const dragStateRef = useRef<{ startX: number; startWidth: number } | null>(null);

  const stopDragging = useCallback(() => {
    if (!dragStateRef.current) return;
    dragStateRef.current = null;
    setIsDragging(false);
    document.body.style.userSelect = '';
    document.body.style.cursor = '';
  }, []);

  useEffect(() => {
    const onMove = (e: MouseEvent) => {
      const drag = dragStateRef.current;
      if (!drag) return;
      e.preventDefault();
      const deltaX = drag.startX - e.clientX;
      setCustomWidth(clampDrawerWidth(drag.startWidth + deltaX, minWidth));
    };

    window.addEventListener('mousemove', onMove);
    window.addEventListener('mouseup', stopDragging);
    window.addEventListener('blur', stopDragging);
    return () => {
      stopDragging();
      window.removeEventListener('mousemove', onMove);
      window.removeEventListener('mouseup', stopDragging);
      window.removeEventListener('blur', stopDragging);
    };
  }, [minWidth, stopDragging]);

  useEffect(() => {
    const onResize = () => {
      setCustomWidth((prev) => (prev === null ? null : clampDrawerWidth(prev, minWidth)));
    };

    window.addEventListener('resize', onResize);
    return () => window.removeEventListener('resize', onResize);
  }, [minWidth]);

  return (
    <div className="fixed inset-0 z-50 flex justify-end bg-black/50 backdrop-blur-xs">
      <div
        ref={panelRef}
        style={
          customWidth !== null
            ? { width: `${customWidth}px`, maxWidth: '100vw' }
            : { maxWidth: `${defaultWidth}px` }
        }
        className="relative w-full h-full bg-white dark:bg-slate-900 border-l border-slate-200 dark:border-slate-800 flex flex-col shadow-2xl"
      >
        {/* Keep handle inside left edge so it stays reachable even at 100vw */}
        <div
          role="separator"
          aria-orientation="vertical"
          aria-label="调整侧边栏宽度"
          title="拖拽调整宽度，双击恢复默认宽度"
          onMouseDown={(e) => {
            if (e.button !== 0) return;
            e.preventDefault();
            const startWidth =
              panelRef.current?.getBoundingClientRect().width ?? Math.min(defaultWidth, window.innerWidth);
            dragStateRef.current = { startX: e.clientX, startWidth };
            setIsDragging(true);
            document.body.style.userSelect = 'none';
            document.body.style.cursor = 'ew-resize';
          }}
          onDoubleClick={(e) => {
            e.preventDefault();
            stopDragging();
            setCustomWidth(null);
          }}
          className="absolute inset-y-0 left-0 w-2 cursor-ew-resize select-none z-20 group"
        >
          <div
            className={`w-1 h-full transition-colors ${
              isDragging ? 'bg-indigo-500' : 'bg-transparent group-hover:bg-indigo-500/70'
            }`}
          />
        </div>

        {children}
      </div>
    </div>
  );
}
