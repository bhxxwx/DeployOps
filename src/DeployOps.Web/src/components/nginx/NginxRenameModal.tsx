import { useEffect, useState } from 'react';
import { Loader2, Pencil, X } from 'lucide-react';
import { nginxApi } from '../../api/client';
import type { SaveNginxFileResultDto } from '../../api/types';

interface NginxRenameModalProps {
  open: boolean;
  hostId: number;
  oldRelativePath: string | null;
  onClose: () => void;
  onRenamed: (newPath: string, result: SaveNginxFileResultDto) => void;
}

export function NginxRenameModal({
  open,
  hostId,
  oldRelativePath,
  onClose,
  onRenamed,
}: NginxRenameModalProps) {
  const [newPath, setNewPath] = useState('');
  const [validateBeforeApply, setValidateBeforeApply] = useState(true);
  const [reloadAfterSave, setReloadAfterSave] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open || !oldRelativePath) return;
    setNewPath(oldRelativePath);
    setValidateBeforeApply(true);
    setReloadAfterSave(false);
    setError(null);
  }, [open, oldRelativePath]);

  if (!open || !oldRelativePath) return null;

  const handleSubmit = async () => {
    const trimmed = newPath.trim();
    if (!trimmed) {
      setError('请输入新的相对路径。');
      return;
    }
    if (trimmed === oldRelativePath) {
      setError('新路径与原路径相同。');
      return;
    }

    setSaving(true);
    setError(null);
    try {
      const res = await nginxApi.renameFile(hostId, {
        oldRelativePath,
        newRelativePath: trimmed,
        validateBeforeApply,
        reloadAfterSave,
      });
      if (!res.success) {
        setError(`${res.message}${res.output ? `\n${res.output}` : ''}`);
        return;
      }
      onRenamed(res.relativePath, res);
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : '重命名配置文件失败');
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
      <div className="w-full max-w-md rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl">
        <div className="flex items-center justify-between px-5 py-3.5 border-b border-slate-200 dark:border-slate-800">
          <h3 className="font-semibold text-sm text-slate-900 dark:text-slate-100 flex items-center gap-1.5">
            <Pencil className="w-4 h-4 text-indigo-500" />
            重命名 / 移动配置文件
          </h3>
          <button
            type="button"
            disabled={saving}
            onClick={onClose}
            className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="p-5 space-y-4">
          {error && (
            <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500 font-mono whitespace-pre-wrap">
              {error}
            </div>
          )}

          <div>
            <label className="block text-xs font-medium text-slate-500 mb-1">原路径</label>
            <div className="px-3 py-1.5 text-xs font-mono rounded-lg bg-slate-100 dark:bg-slate-950 border border-slate-200 dark:border-slate-800 text-slate-500">
              /etc/nginx/{oldRelativePath}
            </div>
          </div>

          <div>
            <label className="block text-xs font-medium text-slate-500 mb-1">新相对路径 *</label>
            <input
              type="text"
              value={newPath}
              onChange={(e) => setNewPath(e.target.value)}
              className="w-full px-3 py-2 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
            />
            <p className="text-[11px] text-slate-400 mt-1">
              若为 sites-available/ 下已启用站点，将自动同步更新 sites-enabled/ 软链接。
            </p>
          </div>

          <div className="space-y-2 text-xs text-slate-600 dark:text-slate-300">
            <label className="flex items-center gap-2 cursor-pointer">
              <input
                type="checkbox"
                checked={validateBeforeApply}
                onChange={(e) => setValidateBeforeApply(e.target.checked)}
                className="rounded border-slate-300 text-indigo-600"
              />
              <span>重命名后执行 nginx -t 校验（失败自动回滚）</span>
            </label>
            <label className="flex items-center gap-2 cursor-pointer">
              <input
                type="checkbox"
                checked={reloadAfterSave}
                onChange={(e) => setReloadAfterSave(e.target.checked)}
                className="rounded border-slate-300 text-indigo-600"
              />
              <span>成功后平滑重载 Nginx</span>
            </label>
          </div>
        </div>

        <div className="px-5 py-3 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex justify-end gap-2">
          <button
            type="button"
            disabled={saving}
            onClick={onClose}
            className="px-3.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
          >
            取消
          </button>
          <button
            type="button"
            disabled={saving}
            onClick={() => void handleSubmit()}
            className="inline-flex items-center gap-1.5 px-3.5 py-1.5 text-xs font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50"
          >
            {saving && <Loader2 className="w-3.5 h-3.5 animate-spin" />}
            确认重命名
          </button>
        </div>
      </div>
    </div>
  );
}
