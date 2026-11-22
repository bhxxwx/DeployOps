import { useEffect, useMemo, useRef, useState } from 'react';
import { Copy, FileText, Radio, RefreshCw, Search, Square, X } from 'lucide-react';
import { systemdApi } from '../api/client';
import { ensureHubStarted } from '../api/signalr';
import { useAppStore } from '../stores/appStore';
import { getJournalRowClasses, parseJournalLine, stripAnsi } from '../utils/logHighlight';
import { CustomSelect } from './CustomSelect';

export function JournalctlDrawer() {
  const { journalOpen, journalHostId, journalUnitName, closeJournal } = useAppStore();
  const [lines, setLines] = useState(200);
  const [errorsOnly, setErrorsOnly] = useState(false);
  const [filterText, setFilterText] = useState('');
  const [content, setContent] = useState('');
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [following, setFollowing] = useState(false);
  const streamIdRef = useRef<string | null>(null);
  const logBoxRef = useRef<HTMLDivElement | null>(null);

  const stopFollow = async () => {
    if (streamIdRef.current) {
      try {
        const conn = await ensureHubStarted();
        await conn.invoke('StopJournalTail', streamIdRef.current);
      } catch {
        // ignore
      }
      streamIdRef.current = null;
    }
    setFollowing(false);
  };

  const fetchSnapshot = async () => {
    if (!journalHostId || !journalUnitName) return;
    setLoading(true);
    setError(null);
    try {
      const res = await systemdApi.logs(journalHostId, journalUnitName, lines, errorsOnly);
      setContent(res.content || '(暂无日志输出)');
    } catch (err) {
      setError(err instanceof Error ? err.message : '拉取 journalctl 日志失败');
    } finally {
      setLoading(false);
    }
  };

  const startFollow = async () => {
    if (!journalHostId || !journalUnitName) return;
    setError(null);
    setContent('');
    try {
      const conn = await ensureHubStarted();
      const id = await conn.invoke<string>('StartJournalTail', journalHostId, journalUnitName);
      streamIdRef.current = id;
      setFollowing(true);
    } catch (err) {
      setError(err instanceof Error ? err.message : '开启实时追踪失败');
    }
  };

  useEffect(() => {
    if (!journalOpen) {
      void stopFollow();
      return;
    }
    void fetchSnapshot();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [journalOpen, journalHostId, journalUnitName, lines, errorsOnly]);

  useEffect(() => {
    let mounted = true;
    let cleanup: (() => void) | undefined;

    void ensureHubStarted().then((conn) => {
      if (!mounted) return;
      const onLine = (payload: { streamId: string; line: string }) => {
        if (payload.streamId !== streamIdRef.current) return;
        setContent((prev) => (prev ? `${prev}\n${payload.line}` : payload.line));
      };
      const onErr = (payload: { streamId: string; message: string }) => {
        if (payload.streamId !== streamIdRef.current) return;
        setError(payload.message);
        setFollowing(false);
      };

      conn.on('JournalLogLine', onLine);
      conn.on('JournalStreamError', onErr);
      cleanup = () => {
        conn.off('JournalLogLine', onLine);
        conn.off('JournalStreamError', onErr);
      };
    }).catch(() => {});

    return () => {
      mounted = false;
      cleanup?.();
    };
  }, []);

  useEffect(() => {
    if (following && logBoxRef.current) {
      logBoxRef.current.scrollTop = logBoxRef.current.scrollHeight;
    }
  }, [content, following]);

  const parsedLines = useMemo(() => {
    if (!content) return [];
    const kw = filterText.trim().toLowerCase();
    return content
      .split(/\r?\n/)
      .filter((l) => l.length > 0)
      .map(parseJournalLine)
      .filter((parsed) => !kw || parsed.body.toLowerCase().includes(kw) || (parsed.hostProc ?? '').toLowerCase().includes(kw));
  }, [content, filterText]);

  if (!journalOpen || !journalUnitName) return null;

  return (
    <div className="fixed inset-0 z-50 flex justify-end bg-black/50 backdrop-blur-xs">
      <div className="w-full max-w-4xl h-full bg-white dark:bg-slate-900 border-l border-slate-200 dark:border-slate-800 flex flex-col shadow-2xl">
        <div className="flex items-center justify-between px-5 py-3.5 border-b border-slate-200 dark:border-slate-800">
          <div className="flex items-center gap-2.5 min-w-0">
            <FileText className="w-5 h-5 text-indigo-500 shrink-0" />
            <div className="min-w-0">
              <h3 className="font-semibold text-sm text-slate-900 dark:text-slate-100 truncate">
                journalctl 日志诊断 — <span className="font-mono text-indigo-500">{journalUnitName}</span>
              </h3>
              <p className="text-xs text-slate-500">支持按行数查询、错误过滤及实时流追踪 (-f)</p>
            </div>
          </div>

          <button
            onClick={() => {
              void stopFollow();
              closeJournal();
            }}
            className="p-1.5 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="px-5 py-2.5 border-b border-slate-200 dark:border-slate-800 bg-slate-50 dark:bg-slate-950/60 flex flex-wrap items-center justify-between gap-2">
          <div className="flex items-center gap-2">
            <CustomSelect<number>
              size="sm"
              value={lines}
              disabled={following}
              onChange={(val) => setLines(val)}
              className="w-32"
              options={[
                { value: 100, label: '最近 100 行' },
                { value: 200, label: '最近 200 行' },
                { value: 500, label: '最近 500 行' },
                { value: 2000, label: '最近 2000 行' },
              ]}
            />

            <label className="inline-flex items-center gap-1.5 text-xs text-slate-600 dark:text-slate-300 cursor-pointer select-none">
              <input
                type="checkbox"
                checked={errorsOnly}
                disabled={following}
                onChange={(e) => setErrorsOnly(e.target.checked)}
                className="rounded border-slate-300 text-indigo-600"
              />
              仅看错误 (-p err)
            </label>

            <div className="relative hidden sm:block">
              <Search className="w-3.5 h-3.5 text-slate-400 absolute left-2.5 top-1/2 -translate-y-1/2" />
              <input
                type="text"
                value={filterText}
                onChange={(e) => setFilterText(e.target.value)}
                placeholder="过滤关键词..."
                className="pl-8 pr-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900 w-44 focus:outline-none focus:border-indigo-500"
              />
            </div>
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => navigator.clipboard.writeText(stripAnsi(content))}
              className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
            >
              <Copy className="w-3.5 h-3.5" />
              复制
            </button>
            <button
              type="button"
              disabled={following || loading}
              onClick={() => void fetchSnapshot()}
              className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-50"
            >
              <RefreshCw className={`w-3.5 h-3.5 ${loading ? 'animate-spin' : ''}`} />
              刷新
            </button>
            {following ? (
              <button
                type="button"
                onClick={() => void stopFollow()}
                className="inline-flex items-center gap-1 px-3 py-1.5 text-xs font-medium rounded-lg bg-rose-600 text-white hover:bg-rose-500"
              >
                <Square className="w-3.5 h-3.5" />
                停止实时追踪
              </button>
            ) : (
              <button
                type="button"
                onClick={() => void startFollow()}
                className="inline-flex items-center gap-1 px-3 py-1.5 text-xs font-medium rounded-lg bg-emerald-600 text-white hover:bg-emerald-500"
              >
                <Radio className="w-3.5 h-3.5" />
                实时追踪 (-f)
              </button>
            )}
          </div>
        </div>

        <div className="flex-1 overflow-hidden p-4 bg-slate-950 flex flex-col">
          {error && (
            <div className="mb-3 p-3 rounded-lg bg-rose-500/15 border border-rose-500/30 text-xs text-rose-400">
              {error}
            </div>
          )}
          <div
            ref={logBoxRef}
            className="flex-1 overflow-auto font-mono text-xs leading-relaxed space-y-0.5"
          >
            {loading && !content ? (
              <div className="text-slate-400 py-6 text-center">正在从远端拉取 journalctl 日志...</div>
            ) : parsedLines.length === 0 ? (
              <div className="text-slate-500 py-6 text-center">暂无匹配日志内容</div>
            ) : (
              parsedLines.map((line, idx) => {
                const styles = getJournalRowClasses(line.severity);
                return (
                  <div
                    key={idx}
                    className={`px-1.5 py-0.5 rounded-xs whitespace-pre-wrap break-all ${styles.rowBg}`}
                  >
                    {line.timestamp && <span className="text-slate-500 mr-2">{line.timestamp}</span>}
                    {line.hostProc && <span className="text-cyan-400/90 mr-2">{line.hostProc}:</span>}
                    <span className={styles.bodyText}>{line.body}</span>
                  </div>
                );
              })
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
