import { useEffect, useState } from 'react';
import { ArrowUp, Folder, HardDrive, X, Check } from 'lucide-react';
import { fsApi } from '../api/client';
import type { FileSystemBrowseResponseDto } from '../api/types';

interface LocalFolderPickerModalProps {
  open: boolean;
  initialPath?: string;
  onSelect: (path: string) => void;
  onClose: () => void;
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
      <div className="w-full max-w-2xl rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col max-h-[80vh]">
        <div className="flex items-center justify-between px-5 py-3.5 border-b border-slate-200 dark:border-slate-800">
          <div className="flex items-center gap-2">
            <Folder className="w-5 h-5 text-indigo-500" />
            <h3 className="font-semibold text-slate-900 dark:text-slate-100">选择本地 Windows 目录</h3>
          </div>
          <button onClick={onClose} className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800">
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="px-4 py-2.5 bg-slate-50 dark:bg-slate-950/60 border-b border-slate-200 dark:border-slate-800 flex items-center gap-2">
          <button
            type="button"
            onClick={() => void loadPath(data?.parentPath ?? undefined)}
            disabled={!data?.currentPath || loading}
            className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
          >
            <ArrowUp className="w-3.5 h-3.5" />
            上级目录
          </button>
          <button
            type="button"
            onClick={() => void loadPath(undefined)}
            disabled={loading}
            className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
          >
            <HardDrive className="w-3.5 h-3.5" />
            此电脑
          </button>
          <div className="flex-1 px-3 py-1.5 text-xs font-mono rounded-lg bg-white dark:bg-slate-900 border border-slate-200 dark:border-slate-800 truncate">
            {data?.currentPath ?? '我的电脑 / 逻辑驱动器'}
          </div>
        </div>

        <div className="flex-1 overflow-y-auto p-3 space-y-1">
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

        <div className="flex items-center justify-between px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800">
          <span className="text-xs text-slate-500 truncate max-w-md">
            当前选中：<span className="font-mono">{data?.currentPath ?? '未选定具体目录'}</span>
          </span>
          <div className="flex gap-2">
            <button
              type="button"
              onClick={onClose}
              className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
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
              className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-40"
            >
              <Check className="w-4 h-4" />
              选择当前目录
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}
