import { useEffect, useState } from 'react';
import { Check, CheckCircle2, Copy, FileCode2, Loader2, RefreshCw, X, XCircle } from 'lucide-react';
import { nginxApi } from '../../api/client';
import { NginxCodeEditor } from '../NginxCodeEditor';

interface NginxFullDumpModalProps {
  open: boolean;
  hostId: number;
  onClose: () => void;
}

export function NginxFullDumpModal({ open, hostId, onClose }: NginxFullDumpModalProps) {
  const [loading, setLoading] = useState(false);
  const [success, setSuccess] = useState<boolean | null>(null);
  const [content, setContent] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);

  const loadDump = async () => {
    setLoading(true);
    setError(null);
    try {
      const res = await nginxApi.fullDump(hostId);
      setSuccess(res.success);
      setContent(res.content);
    } catch (err) {
      setError(err instanceof Error ? err.message : '抓取 nginx -T 总配置失败');
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    if (!open) return;
    void loadDump();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, hostId]);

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
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
      <div className="w-full max-w-5xl h-[85vh] rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col">
        <div className="flex items-center justify-between px-5 py-3.5 border-b border-slate-200 dark:border-slate-800">
          <div className="flex items-center gap-2.5">
            <FileCode2 className="w-4 h-4 text-indigo-500" />
            <div>
              <h3 className="font-semibold text-sm text-slate-900 dark:text-slate-100 flex items-center gap-2">
                <span>Nginx 完整生效配置预览 (nginx -T)</span>
                {success !== null && (
                  <span
                    className={`inline-flex items-center gap-1 px-2 py-0.5 text-[11px] rounded-full border ${
                      success
                        ? 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border-emerald-500/30'
                        : 'bg-rose-500/10 text-rose-500 border-rose-500/30'
                    }`}
                  >
                    {success ? <CheckCircle2 className="w-3 h-3" /> : <XCircle className="w-3 h-3" />}
                    {success ? '校验通过' : '存在错误'}
                  </span>
                )}
              </h3>
              <p className="text-xs text-slate-500">展示包含所有 include 展开后的实际运行时配置（只读）</p>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              disabled={!content}
              onClick={() => void handleCopy()}
              className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
            >
              {copied ? <Check className="w-3.5 h-3.5 text-emerald-500" /> : <Copy className="w-3.5 h-3.5" />}
              {copied ? '已复制' : '复制全文'}
            </button>
            <button
              type="button"
              disabled={loading}
              onClick={() => void loadDump()}
              className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
            >
              <RefreshCw className={`w-3.5 h-3.5 ${loading ? 'animate-spin' : ''}`} />
              重新抓取
            </button>
            <button
              type="button"
              onClick={onClose}
              className="p-1.5 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        </div>

        {error && (
          <div className="m-4 p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500">
            {error}
          </div>
        )}

        <div className="flex-1 min-h-0 overflow-hidden rounded-b-xl bg-white dark:bg-[#0b1120]">
          {loading ? (
            <div className="h-full flex items-center justify-center text-sm text-slate-400 gap-2">
              <Loader2 className="w-4 h-4 animate-spin" /> 正在远端执行 nginx -T...
            </div>
          ) : (
            <NginxCodeEditor value={content} readOnly />
          )}
        </div>
      </div>
    </div>
  );
}
