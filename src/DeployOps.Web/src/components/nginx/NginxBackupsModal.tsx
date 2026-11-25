import { useEffect, useState } from 'react';
import { History, Loader2, RotateCcw, X } from 'lucide-react';
import { nginxApi } from '../../api/client';
import type { NginxBackupItemDto, SaveNginxFileResultDto } from '../../api/types';
import { formatBytes } from '../../utils/format';
import { NginxCodeEditor } from '../NginxCodeEditor';

interface NginxBackupsModalProps {
  open: boolean;
  hostId: number;
  relativePath: string | null;
  onClose: () => void;
  onRestored: (result: SaveNginxFileResultDto) => void;
}

export function NginxBackupsModal({
  open,
  hostId,
  relativePath,
  onClose,
  onRestored,
}: NginxBackupsModalProps) {
  const [backups, setBackups] = useState<NginxBackupItemDto[]>([]);
  const [loadingList, setLoadingList] = useState(false);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [previewContent, setPreviewContent] = useState('');
  const [loadingPreview, setLoadingPreview] = useState(false);
  const [validateBeforeApply, setValidateBeforeApply] = useState(true);
  const [restoring, setRestoring] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open || !relativePath) return;
    setError(null);
    setSelectedId(null);
    setPreviewContent('');
    setLoadingList(true);

    void nginxApi
      .listBackups(hostId, relativePath)
      .then((list) => {
        setBackups(list);
        if (list.length > 0) {
          setSelectedId(list[0].backupId);
        }
      })
      .catch((err) => {
        setError(err instanceof Error ? err.message : '加载备份列表失败');
      })
      .finally(() => setLoadingList(false));
  }, [open, hostId, relativePath]);

  useEffect(() => {
    if (!open || !relativePath || !selectedId) return;
    setLoadingPreview(true);
    setError(null);
    void nginxApi
      .getBackupContent(hostId, relativePath, selectedId)
      .then((res) => setPreviewContent(res.content))
      .catch((err) => setError(err instanceof Error ? err.message : '加载备份内容失败'))
      .finally(() => setLoadingPreview(false));
  }, [open, hostId, relativePath, selectedId]);

  if (!open || !relativePath) return null;

  const handleRestore = async (reloadAfterRestore: boolean) => {
    if (!selectedId) return;
    setRestoring(true);
    setError(null);
    try {
      const res = await nginxApi.restoreBackup(hostId, {
        relativePath,
        backupId: selectedId,
        validateBeforeApply,
        reloadAfterRestore,
      });
      if (!res.success) {
        setError(`${res.message}${res.output ? `\n${res.output}` : ''}`);
        return;
      }
      onRestored(res);
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : '恢复备份失败');
    } finally {
      setRestoring(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
      <div className="w-full max-w-5xl h-[82vh] rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col">
        <div className="flex items-center justify-between px-5 py-3.5 border-b border-slate-200 dark:border-slate-800">
          <div className="flex items-center gap-2 min-w-0">
            <History className="w-4 h-4 text-indigo-500 shrink-0" />
            <div className="min-w-0">
              <h3 className="font-semibold text-sm text-slate-900 dark:text-slate-100 truncate">
                历史备份恢复 — <span className="font-mono text-indigo-500">/etc/nginx/{relativePath}</span>
              </h3>
              <p className="text-xs text-slate-500">每次保存或删除前均在远端 /var/backups/deployops-nginx 自动保留最近 20 个版本</p>
            </div>
          </div>
          <button
            type="button"
            disabled={restoring}
            onClick={onClose}
            className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        {error && (
          <div className="mx-5 mt-3 p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500 font-mono whitespace-pre-wrap">
            {error}
          </div>
        )}

        <div className="flex-1 min-h-0 flex overflow-hidden">
          {/* Backup Timeline */}
          <div className="w-64 shrink-0 border-r border-slate-200 dark:border-slate-800 overflow-y-auto p-3 space-y-1.5 bg-slate-50/50 dark:bg-slate-950/30">
            {loadingList ? (
              <div className="py-10 text-center text-xs text-slate-400 flex items-center justify-center gap-1.5">
                <Loader2 className="w-3.5 h-3.5 animate-spin" /> 加载备份中...
              </div>
            ) : backups.length === 0 ? (
              <div className="py-10 text-center text-xs text-slate-400">暂无历史备份记录</div>
            ) : (
              backups.map((b, idx) => (
                <button
                  key={b.backupId}
                  type="button"
                  onClick={() => setSelectedId(b.backupId)}
                  className={`w-full text-left p-2.5 rounded-lg border transition-colors ${
                    selectedId === b.backupId
                      ? 'border-indigo-500 bg-indigo-500/10 text-indigo-700 dark:text-indigo-300'
                      : 'border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 hover:bg-slate-100 dark:hover:bg-slate-800/60'
                  }`}
                >
                  <div className="flex items-center justify-between gap-1">
                    <span className="font-mono text-xs font-semibold truncate">{b.backupId}</span>
                    {idx === 0 && (
                      <span className="px-1.5 py-0.5 text-[10px] rounded bg-indigo-500/15 text-indigo-500 shrink-0">
                        最新
                      </span>
                    )}
                  </div>
                  <div className="text-[11px] text-slate-400 mt-1 flex items-center justify-between">
                    <span className="truncate">{b.createdAtUtc}</span>
                    <span className="font-mono shrink-0 ml-1">{formatBytes(b.sizeBytes)}</span>
                  </div>
                </button>
              ))
            )}
          </div>

          {/* Preview Editor */}
          <div className="flex-1 min-w-0 flex flex-col overflow-hidden bg-white dark:bg-[#0b1120]">
            {loadingPreview ? (
              <div className="flex-1 flex items-center justify-center text-xs text-slate-400 gap-2">
                <Loader2 className="w-4 h-4 animate-spin" /> 正在读取备份文件内容...
              </div>
            ) : !selectedId ? (
              <div className="flex-1 flex items-center justify-center text-xs text-slate-400">
                请选择左侧备份版本以预览内容
              </div>
            ) : (
              <NginxCodeEditor value={previewContent} readOnly />
            )}
          </div>
        </div>

        <div className="px-5 py-3 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex flex-wrap items-center justify-between gap-3">
          <label className="inline-flex items-center gap-2 text-xs text-slate-600 dark:text-slate-300 cursor-pointer">
            <input
              type="checkbox"
              checked={validateBeforeApply}
              onChange={(e) => setValidateBeforeApply(e.target.checked)}
              className="rounded border-slate-300 text-indigo-600"
            />
            <span>恢复前执行 nginx -t 校验（失败自动回滚）</span>
          </label>

          <div className="flex items-center gap-2">
            <button
              type="button"
              disabled={restoring}
              onClick={onClose}
              className="px-3.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
            >
              关闭
            </button>
            <button
              type="button"
              disabled={restoring || !selectedId || loadingPreview}
              onClick={() => void handleRestore(false)}
              className="inline-flex items-center gap-1.5 px-3.5 py-1.5 text-xs font-medium rounded-lg border border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400 hover:bg-indigo-500/20 disabled:opacity-40"
            >
              {restoring ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <RotateCcw className="w-3.5 h-3.5" />}
              恢复此备份
            </button>
            <button
              type="button"
              disabled={restoring || !selectedId || loadingPreview}
              onClick={() => void handleRestore(true)}
              className="inline-flex items-center gap-1.5 px-3.5 py-1.5 text-xs font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-40"
            >
              {restoring ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <RotateCcw className="w-3.5 h-3.5" />}
              恢复并重载 (Reload)
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}
