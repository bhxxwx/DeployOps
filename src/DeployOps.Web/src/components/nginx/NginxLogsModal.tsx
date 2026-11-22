import { useEffect, useMemo, useState } from 'react';
import { Check, Copy, FileText, Loader2, RefreshCw, Search, Terminal, X } from 'lucide-react';
import { nginxApi } from '../../api/client';
import { CustomSelect } from '../CustomSelect';

interface NginxLogsModalProps {
  open: boolean;
  hostId: number;
  logFiles: string[];
  onClose: () => void;
  onOpenJournal: () => void;
}

export function NginxLogsModal({
  open,
  hostId,
  logFiles,
  onClose,
  onOpenJournal,
}: NginxLogsModalProps) {
  const [selectedFile, setSelectedFile] = useState('error.log');
  const [lines, setLines] = useState(200);
  const [filterText, setFilterText] = useState('');
  const [content, setContent] = useState('');
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);

  const availableFiles = useMemo(() => {
    if (logFiles.length > 0) return logFiles;
    return ['error.log', 'access.log'];
  }, [logFiles]);

  useEffect(() => {
    if (!open) return;
    if (!availableFiles.includes(selectedFile)) {
      const preferred = availableFiles.includes('error.log') ? 'error.log' : availableFiles[0];
      setSelectedFile(preferred);
    }
  }, [open, availableFiles, selectedFile]);

  const fetchLogs = async (targetFile = selectedFile, targetLines = lines) => {
    if (!targetFile) return;
    setLoading(true);
    setError(null);
    try {
      const res = await nginxApi.logs(hostId, targetFile, targetLines);
      setContent(res.content || '(日志文件为空)');
    } catch (err) {
      setError(err instanceof Error ? err.message : '读取 Nginx 日志失败');
      setContent('');
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    if (!open || !selectedFile) return;
    void fetchLogs(selectedFile, lines);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, hostId, selectedFile, lines]);

  const filteredLines = useMemo(() => {
    if (!content) return [];
    const kw = filterText.trim().toLowerCase();
    return content
      .split(/\r?\n/)
      .filter((line) => line.length > 0)
      .filter((line) => !kw || line.toLowerCase().includes(kw));
  }, [content, filterText]);

  if (!open) return null;

  const handleCopy = async () => {
    try {
      await navigator.clipboard.writeText(content);
      setCopied(true);
      setTimeout(() => setCopied(false), 1800);
    } catch {
      // ignore
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex justify-end bg-black/50 backdrop-blur-xs">
      <div className="w-full max-w-4xl h-full bg-white dark:bg-slate-900 border-l border-slate-200 dark:border-slate-800 flex flex-col shadow-2xl">
        <div className="flex items-center justify-between px-5 py-3.5 border-b border-slate-200 dark:border-slate-800">
          <div className="flex items-center gap-2.5 min-w-0">
            <FileText className="w-5 h-5 text-indigo-500 shrink-0" />
            <div className="min-w-0">
              <h3 className="font-semibold text-sm text-slate-900 dark:text-slate-100 truncate">
                Nginx 日志查看 — <span className="font-mono text-indigo-500">/var/log/nginx/{selectedFile}</span>
              </h3>
              <p className="text-xs text-slate-500">支持切换 error.log / access.log、按关键词筛选及跳转 systemd journalctl</p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="p-1.5 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="px-5 py-2.5 border-b border-slate-200 dark:border-slate-800 bg-slate-50 dark:bg-slate-950/60 flex flex-wrap items-center justify-between gap-2">
          <div className="flex flex-wrap items-center gap-2">
            <CustomSelect<string>
              size="sm"
              value={selectedFile}
              onChange={(val) => setSelectedFile(val)}
              className="min-w-[160px]"
              options={availableFiles.map((f) => ({ value: f, label: f }))}
            />

            <CustomSelect<number>
              size="sm"
              value={lines}
              onChange={(val) => setLines(val)}
              className="w-32"
              options={[
                { value: 100, label: '最近 100 行' },
                { value: 200, label: '最近 200 行' },
                { value: 500, label: '最近 500 行' },
                { value: 2000, label: '最近 2000 行' },
              ]}
            />

            <div className="relative">
              <Search className="w-3.5 h-3.5 text-slate-400 absolute left-2.5 top-1/2 -translate-y-1/2" />
              <input
                type="text"
                value={filterText}
                onChange={(e) => setFilterText(e.target.value)}
                placeholder="过滤关键词 / 状态码..."
                className="pl-8 pr-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900 w-48 focus:outline-none focus:border-indigo-500"
              />
            </div>
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => {
                onClose();
                onOpenJournal();
              }}
              className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
            >
              <Terminal className="w-3.5 h-3.5" />
              打开 journalctl
            </button>
            <button
              type="button"
              onClick={() => void handleCopy()}
              className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
            >
              {copied ? <Check className="w-3.5 h-3.5 text-emerald-500" /> : <Copy className="w-3.5 h-3.5" />}
              {copied ? '已复制' : '复制'}
            </button>
            <button
              type="button"
              disabled={loading}
              onClick={() => void fetchLogs()}
              className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50"
            >
              {loading ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <RefreshCw className="w-3.5 h-3.5" />}
              刷新
            </button>
          </div>
        </div>

        <div className="flex-1 overflow-hidden p-4 bg-slate-950 flex flex-col">
          {error && (
            <div className="mb-3 p-3 rounded-lg bg-rose-500/15 border border-rose-500/30 text-xs text-rose-400">
              {error}
            </div>
          )}
          <div className="flex-1 overflow-auto font-mono text-xs leading-relaxed space-y-0.5">
            {loading && !content ? (
              <div className="text-slate-400 py-8 text-center">正在读取远端 Nginx 日志...</div>
            ) : filteredLines.length === 0 ? (
              <div className="text-slate-500 py-8 text-center">暂无匹配日志内容</div>
            ) : (
              filteredLines.map((line, idx) => {
                const lower = line.toLowerCase();
                const isErr =
                  lower.includes('[error]') ||
                  lower.includes('[crit]') ||
                  lower.includes('[emerg]') ||
                  lower.includes('[alert]') ||
                  / 5\d\d /.test(line);
                const isWarn = lower.includes('[warn]') || / 4\d\d /.test(line);
                const rowClass = isErr
                  ? 'bg-rose-500/10 text-rose-300'
                  : isWarn
                  ? 'bg-amber-500/10 text-amber-200'
                  : 'text-slate-200';
                return (
                  <div key={idx} className={`px-2 py-0.5 rounded-xs whitespace-pre-wrap break-all ${rowClass}`}>
                    {line}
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
