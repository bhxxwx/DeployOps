import { useState } from 'react';
import { FilePlus2, FileEdit, FileMinus2, ShieldCheck, Info, X, Rocket } from 'lucide-react';
import type { DiffFileItemDto, SyncDiffPreviewDto } from '../api/types';
import { formatBytes } from '../utils/format';

interface DiffPreviewModalProps {
  open: boolean;
  preview: SyncDiffPreviewDto | null;
  loading?: boolean;
  deployMode?: boolean;
  onConfirmDeploy?: (confirmCleanExtra: boolean) => void;
  onClose: () => void;
}

type DiffTab = 'added' | 'modified' | 'deleted' | 'extra' | 'protected';

export function DiffPreviewModal({
  open,
  preview,
  loading = false,
  deployMode = false,
  onConfirmDeploy,
  onClose,
}: DiffPreviewModalProps) {
  const [tab, setTab] = useState<DiffTab>('added');
  const [confirmCleanChecked, setConfirmCleanChecked] = useState(false);

  if (!open) return null;

  const tabs: { key: DiffTab; label: string; count: number; items: DiffFileItemDto[]; color: string }[] = preview
    ? [
        { key: 'added', label: '新增文件', count: preview.addedCount, items: preview.added, color: 'text-emerald-500' },
        { key: 'modified', label: '修改覆盖', count: preview.modifiedCount, items: preview.modified, color: 'text-amber-500' },
        { key: 'deleted', label: '待清理删除', count: preview.deletedCount, items: preview.deleted, color: 'text-rose-500' },
        { key: 'extra', label: '远端多余(保留)', count: preview.extraRemoteIgnoredCount, items: preview.extraRemoteIgnored, color: 'text-slate-400' },
        { key: 'protected', label: '受保护跳过', count: preview.protectedSkippedCount, items: preview.protectedSkipped, color: 'text-indigo-400' },
      ]
    : [];

  const activeItems = tabs.find((t) => t.key === tab)?.items ?? [];
  const needsCleanConfirm = Boolean(preview?.cleanRemoteExtraFiles && preview.deletedCount > 0);

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
      <div className="w-full max-w-4xl rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col max-h-[85vh]">
        <div className="flex items-center justify-between px-5 py-4 border-b border-slate-200 dark:border-slate-800">
          <div>
            <h3 className="font-semibold text-base text-slate-900 dark:text-slate-100">
              增量差异预览 (Real-Time SHA-256 Diff)
            </h3>
            {preview && (
              <p className="text-xs text-slate-500 mt-0.5">
                {preview.remoteDirExists ? '远端目录已存在' : '首次发布（远端目录将自动创建）'} · 需传输原始体积：{formatBytes(preview.totalUploadRawBytes)} · 未变更跳过：{preview.unchangedCount} 个文件
              </p>
            )}
          </div>
          <button onClick={onClose} className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800">
            <X className="w-4 h-4" />
          </button>
        </div>

        {loading || !preview ? (
          <div className="py-16 text-center text-sm text-slate-500">
            正在并行计算本地与远端文件 SHA-256 校验和，请稍候...
          </div>
        ) : (
          <>
            <div className="px-5 pt-3 border-b border-slate-200 dark:border-slate-800 flex flex-wrap gap-2">
              {tabs.map((t) => (
                <button
                  key={t.key}
                  type="button"
                  onClick={() => setTab(t.key)}
                  className={`px-3 py-2 text-xs font-medium border-b-2 transition-colors flex items-center gap-1.5 ${
                    tab === t.key
                      ? 'border-indigo-500 text-indigo-600 dark:text-indigo-400'
                      : 'border-transparent text-slate-500 hover:text-slate-800 dark:hover:text-slate-200'
                  }`}
                >
                  {t.key === 'added' && <FilePlus2 className="w-3.5 h-3.5 text-emerald-500" />}
                  {t.key === 'modified' && <FileEdit className="w-3.5 h-3.5 text-amber-500" />}
                  {t.key === 'deleted' && <FileMinus2 className="w-3.5 h-3.5 text-rose-500" />}
                  {t.key === 'extra' && <Info className="w-3.5 h-3.5 text-slate-400" />}
                  {t.key === 'protected' && <ShieldCheck className="w-3.5 h-3.5 text-indigo-400" />}
                  <span>{t.label}</span>
                  <span className="px-1.5 py-0.5 rounded-full bg-slate-100 dark:bg-slate-800 font-mono text-[11px]">
                    {t.count}
                  </span>
                </button>
              ))}
            </div>

            <div className="flex-1 overflow-y-auto p-4">
              {activeItems.length === 0 ? (
                <div className="py-12 text-center text-sm text-slate-400">当前分类下无文件</div>
              ) : (
                <table className="w-full text-xs">
                  <thead>
                    <tr className="text-left text-slate-500 border-b border-slate-200 dark:border-slate-800">
                      <th className="py-2 px-2">相对路径</th>
                      <th className="py-2 px-2 w-28">权限属性</th>
                      <th className="py-2 px-2 w-28 text-right">体积</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100 dark:divide-slate-800/60 font-mono">
                    {activeItems.map((item) => (
                      <tr key={item.relativePath} className="hover:bg-slate-50 dark:hover:bg-slate-800/40">
                        <td className="py-2 px-2 break-all text-slate-800 dark:text-slate-200">{item.relativePath}</td>
                        <td className="py-2 px-2">
                          {item.isExecutable ? (
                            <span className="px-1.5 py-0.5 rounded bg-emerald-500/15 text-emerald-500">0755 (ELF/Exec)</span>
                          ) : (
                            <span className="text-slate-400">0644</span>
                          )}
                        </td>
                        <td className="py-2 px-2 text-right text-slate-500">
                          {item.localSize > 0
                            ? formatBytes(item.localSize)
                            : item.remoteSize > 0
                            ? formatBytes(item.remoteSize)
                            : '-'}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>

            {deployMode && needsCleanConfirm && (
              <div className="mx-5 mb-3 p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-600 dark:text-rose-300">
                <label className="flex items-start gap-2 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={confirmCleanChecked}
                    onChange={(e) => setConfirmCleanChecked(e.target.checked)}
                    className="mt-0.5 rounded border-rose-400 text-rose-600"
                  />
                  <span>
                    已开启“清理远端多余文件”，本次发布将永久删除 <strong>{preview.deletedCount}</strong> 个未受排除规则保护的远端多余文件。请勾选确认继续。
                  </span>
                </label>
              </div>
            )}

            <div className="flex items-center justify-end gap-2.5 px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800">
              <button
                type="button"
                onClick={onClose}
                className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                关闭
              </button>
              {deployMode && onConfirmDeploy && (
                <button
                  type="button"
                  disabled={needsCleanConfirm && !confirmCleanChecked}
                  onClick={() => onConfirmDeploy(!preview.cleanRemoteExtraFiles || confirmCleanChecked)}
                  className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-40"
                >
                  <Rocket className="w-4 h-4" />
                  确认执行部署
                </button>
              )}
            </div>
          </>
        )}
      </div>
    </div>
  );
}
