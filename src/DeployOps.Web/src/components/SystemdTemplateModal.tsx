import { useCallback, useEffect, useRef, useState } from 'react';
import {
  Check,
  Code2,
  Eye,
  FileCode2,
  Loader2,
  RefreshCw,
  RotateCcw,
  Save,
  Sparkles,
  X,
} from 'lucide-react';
import { systemdApi } from '../api/client';
import type { AspNetTemplateConfigDto, EnvVarPairDto } from '../api/types';
import { ConfirmModal } from './ConfirmModal';
import { SystemdCodeEditor, type SystemdCodeEditorApi } from './SystemdCodeEditor';

export interface SystemdTemplatePreviewContext {
  unitName?: string;
  description?: string;
  workingDirectory?: string;
  execStart?: string;
  user?: string;
  group?: string | null;
  environment?: EnvVarPairDto[];
}

interface SystemdTemplateModalProps {
  open: boolean;
  previewContext?: SystemdTemplatePreviewContext | null;
  onSaved?: () => void;
  onSavedAndApply?: () => Promise<void> | void;
  onClose: () => void;
}

export function SystemdTemplateModal({
  open,
  previewContext,
  onSaved,
  onSavedAndApply,
  onClose,
}: SystemdTemplateModalProps) {
  const [tab, setTab] = useState<'source' | 'preview'>('source');
  const [config, setConfig] = useState<AspNetTemplateConfigDto | null>(null);
  const [content, setContent] = useState('');
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [resetting, setResetting] = useState(false);
  const [resetConfirmOpen, setResetConfirmOpen] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [insertedToken, setInsertedToken] = useState<string | null>(null);

  // Preview state
  const [sampleUnitName, setSampleUnitName] = useState('myapp.service');
  const [sampleWorkDir, setSampleWorkDir] = useState('/var/www/myapp');
  const [sampleUser, setSampleUser] = useState('www-data');
  const [previewRaw, setPreviewRaw] = useState('');
  const [previewLoading, setPreviewLoading] = useState(false);

  const editorApiRef = useRef<SystemdCodeEditorApi | null>(null);
  const previewContextRef = useRef(previewContext);
  previewContextRef.current = previewContext;

  useEffect(() => {
    if (!open) return;
    setTab('source');
    setError(null);
    setResetConfirmOpen(false);
    setInsertedToken(null);

    const ctx = previewContextRef.current;
    setSampleUnitName(ctx?.unitName?.trim() || 'myapp.service');
    setSampleWorkDir(ctx?.workingDirectory?.trim() || '/var/www/myapp');
    setSampleUser(ctx?.user?.trim() || 'www-data');

    const load = async () => {
      setLoading(true);
      try {
        const res = await systemdApi.getAspNetTemplateConfig();
        setConfig(res);
        setContent(res.content);
      } catch (err) {
        setError(err instanceof Error ? err.message : '加载 ASP.NET 模板配置失败');
      } finally {
        setLoading(false);
      }
    };

    void load();
  }, [open]);

  const runPreview = useCallback(
    async (
      draftContent = content,
      unit = sampleUnitName,
      workDir = sampleWorkDir,
      usr = sampleUser
    ) => {
      setPreviewLoading(true);
      setError(null);
      try {
        const ctx = previewContextRef.current;
        const res = await systemdApi.previewAspNetTemplate({
          templateContent: draftContent,
          unitName: unit.trim() || 'myapp.service',
          description: ctx?.description || null,
          workingDirectory: workDir.trim() || null,
          execStart: ctx?.execStart || null,
          user: usr.trim() || null,
          group: ctx?.group || null,
          extractedEnvVars: ctx?.environment && ctx.environment.length > 0 ? ctx.environment : null,
          envMergeComment:
            ctx?.environment && ctx.environment.length > 0
              ? '# 以下为当前服务原有的自定义环境变量，请核对后保留'
              : null,
        });
        setPreviewRaw(res.rawContent);
      } catch (err) {
        setError(err instanceof Error ? err.message : '渲染模板预览失败');
      } finally {
        setPreviewLoading(false);
      }
    },
    [content, sampleUnitName, sampleWorkDir, sampleUser]
  );

  const handleSwitchTab = async (nextTab: 'source' | 'preview') => {
    if (nextTab === tab) return;
    setTab(nextTab);
    if (nextTab === 'preview') {
      await runPreview();
    }
  };

  const handleInsertPlaceholder = (token: string) => {
    if (tab !== 'source') {
      setTab('source');
    }
    if (editorApiRef.current) {
      editorApiRef.current.insertText(token);
    } else {
      setContent((prev) => `${prev}${token}`);
    }
    setInsertedToken(token);
    window.setTimeout(() => {
      setInsertedToken((prev) => (prev === token ? null : prev));
    }, 1200);
  };

  const handleSave = async (applyAfterSave: boolean) => {
    setSaving(true);
    setError(null);
    try {
      const saved = await systemdApi.saveAspNetTemplateConfig(content);
      setConfig(saved);
      setContent(saved.content);
      onSaved?.();
      if (applyAfterSave && onSavedAndApply) {
        await onSavedAndApply();
      }
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : '保存模板失败');
    } finally {
      setSaving(false);
    }
  };

  const handleResetConfirm = async () => {
    setResetting(true);
    setError(null);
    try {
      const reset = await systemdApi.resetAspNetTemplateConfig();
      setConfig(reset);
      setContent(reset.content);
      setResetConfirmOpen(false);
      onSaved?.();
      if (tab === 'preview') {
        await runPreview(reset.content);
      }
    } catch (err) {
      setResetConfirmOpen(false);
      setError(err instanceof Error ? err.message : '恢复默认模板失败');
    } finally {
      setResetting(false);
    }
  };

  if (!open) return null;

  const isDirty = config !== null && content !== config.content;
  const canReset = Boolean(config && (config.isCustomized || content !== config.defaultContent));

  return (
    <>
      <div className="fixed inset-0 z-[55] flex items-center justify-center bg-black/65 backdrop-blur-xs p-4">
        <div className="w-full max-w-5xl rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col max-h-[90vh]">
          {/* Header */}
          <div className="flex flex-wrap items-center justify-between gap-3 px-5 py-3.5 border-b border-slate-200 dark:border-slate-800">
            <div className="flex flex-wrap items-center gap-2.5">
              <FileCode2 className="w-5 h-5 text-indigo-500 shrink-0" />
              <h3 className="font-semibold text-base text-slate-900 dark:text-slate-100">
                编辑 ASP.NET .service 模板
              </h3>
              {config && (
                <span
                  className={`px-2 py-0.5 text-[11px] font-medium rounded-md ${
                    config.isCustomized
                      ? 'bg-indigo-500/15 text-indigo-600 dark:text-indigo-400'
                      : 'bg-slate-100 dark:bg-slate-800 text-slate-500 dark:text-slate-400'
                  }`}
                >
                  {config.isCustomized ? '已自定义' : '内置默认'}
                </span>
              )}
              {isDirty && (
                <span className="px-2 py-0.5 text-[11px] font-medium rounded-md bg-amber-500/15 text-amber-600 dark:text-amber-400">
                  未保存修改
                </span>
              )}

              <div className="flex rounded-lg border border-slate-200 dark:border-slate-700 p-0.5 bg-slate-100 dark:bg-slate-950 ml-1">
                <button
                  type="button"
                  onClick={() => void handleSwitchTab('source')}
                  className={`inline-flex items-center gap-1 px-2.5 py-1 text-xs rounded-md font-medium transition-colors ${
                    tab === 'source'
                      ? 'bg-white dark:bg-slate-800 text-indigo-600 dark:text-indigo-400 shadow-xs'
                      : 'text-slate-500'
                  }`}
                >
                  <Code2 className="w-3.5 h-3.5" />
                  模板源码
                </button>
                <button
                  type="button"
                  onClick={() => void handleSwitchTab('preview')}
                  className={`inline-flex items-center gap-1 px-2.5 py-1 text-xs rounded-md font-medium transition-colors ${
                    tab === 'preview'
                      ? 'bg-white dark:bg-slate-800 text-indigo-600 dark:text-indigo-400 shadow-xs'
                      : 'text-slate-500'
                  }`}
                >
                  <Eye className="w-3.5 h-3.5" />
                  渲染预览
                </button>
              </div>
            </div>

            <button
              type="button"
              disabled={saving || resetting}
              onClick={onClose}
              className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-50"
            >
              <X className="w-4 h-4" />
            </button>
          </div>

          {/* Body */}
          <div className="flex-1 overflow-y-auto p-5 space-y-3.5">
            {error && (
              <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500 whitespace-pre-wrap">
                {error}
              </div>
            )}

            {loading ? (
              <div className="py-16 text-center text-sm text-slate-400 flex items-center justify-center gap-2">
                <Loader2 className="w-4 h-4 animate-spin" /> 正在加载 ASP.NET 模板配置...
              </div>
            ) : tab === 'source' ? (
              <>
                <div className="p-3 rounded-xl border border-slate-200 dark:border-slate-800 bg-slate-50/70 dark:bg-slate-950/50 space-y-2">
                  <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-slate-500 dark:text-slate-400">
                    <span>
                      点击下方占位符直接插入光标位置；将占位符改为固定值后，套用模板时将保留该固定值。保存后统一生效于「套用模板 / 新建服务 / tmux 迁移」。
                    </span>
                  </div>
                  <div className="flex flex-wrap gap-1.5">
                    {(config?.placeholders ?? []).map((p) => {
                      const isJustInserted = insertedToken === p.token;
                      return (
                        <button
                          key={p.token}
                          type="button"
                          onClick={() => handleInsertPlaceholder(p.token)}
                          title={`${p.label}：${p.description}\n示例：${p.exampleValue}`}
                          className={`inline-flex items-center gap-1 px-2 py-1 text-[11px] font-mono rounded-md border transition-colors ${
                            isJustInserted
                              ? 'border-emerald-500/40 bg-emerald-500/15 text-emerald-600 dark:text-emerald-400'
                              : 'border-slate-200 dark:border-slate-700 bg-white dark:bg-slate-900 text-indigo-600 dark:text-indigo-400 hover:border-indigo-500/50 hover:bg-indigo-500/10'
                          }`}
                        >
                          {isJustInserted && <Check className="w-3 h-3" />}
                          <span>{p.token}</span>
                          <span className="font-sans text-[10px] text-slate-400">({p.label})</span>
                        </button>
                      );
                    })}
                  </div>
                </div>

                <div className="h-[460px] rounded-xl overflow-hidden border border-slate-200 dark:border-slate-800 bg-white dark:bg-[#0b1120]">
                  <SystemdCodeEditor
                    value={content}
                    onChange={setContent}
                    onReady={(api) => {
                      editorApiRef.current = api;
                    }}
                  />
                </div>
              </>
            ) : (
              <>
                <div className="p-3 rounded-xl border border-slate-200 dark:border-slate-800 bg-slate-50/70 dark:bg-slate-950/50 flex flex-wrap items-end gap-3">
                  <div className="flex-1 min-w-[160px]">
                    <label className="block text-[11px] text-slate-500 mb-1">示例 Unit 名</label>
                    <input
                      type="text"
                      value={sampleUnitName}
                      onChange={(e) => setSampleUnitName(e.target.value)}
                      className="w-full px-2.5 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900"
                    />
                  </div>
                  <div className="flex-1 min-w-[180px]">
                    <label className="block text-[11px] text-slate-500 mb-1">示例 WorkingDirectory</label>
                    <input
                      type="text"
                      value={sampleWorkDir}
                      onChange={(e) => setSampleWorkDir(e.target.value)}
                      className="w-full px-2.5 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900"
                    />
                  </div>
                  <div className="w-36">
                    <label className="block text-[11px] text-slate-500 mb-1">示例 User</label>
                    <input
                      type="text"
                      value={sampleUser}
                      onChange={(e) => setSampleUser(e.target.value)}
                      className="w-full px-2.5 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900"
                    />
                  </div>
                  <button
                    type="button"
                    disabled={previewLoading}
                    onClick={() => void runPreview()}
                    className="inline-flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-50"
                  >
                    <RefreshCw className={`w-3.5 h-3.5 ${previewLoading ? 'animate-spin' : ''}`} />
                    刷新预览
                  </button>
                </div>

                <div className="h-[460px] rounded-xl overflow-hidden border border-slate-200 dark:border-slate-800 bg-white dark:bg-[#0b1120]">
                  <SystemdCodeEditor value={previewRaw} readOnly />
                </div>
              </>
            )}
          </div>

          {/* Footer */}
          <div className="px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex flex-wrap items-center justify-between gap-3">
            <button
              type="button"
              disabled={!canReset || loading || saving || resetting}
              onClick={() => setResetConfirmOpen(true)}
              className="inline-flex items-center gap-1.5 px-3 py-2 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 text-slate-600 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40 disabled:cursor-not-allowed"
            >
              <RotateCcw className="w-3.5 h-3.5" />
              恢复内置默认模板
            </button>

            <div className="flex items-center gap-2">
              <button
                type="button"
                disabled={saving || resetting}
                onClick={onClose}
                className="px-3.5 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-50"
              >
                取消
              </button>
              <button
                type="button"
                disabled={loading || saving || resetting}
                onClick={() => void handleSave(false)}
                className={`inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg disabled:opacity-50 ${
                  onSavedAndApply
                    ? 'border border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400 hover:bg-indigo-500/20'
                    : 'bg-indigo-600 text-white hover:bg-indigo-500'
                }`}
              >
                <Save className="w-4 h-4" />
                {saving ? '保存中...' : '保存模板'}
              </button>
              {onSavedAndApply && (
                <button
                  type="button"
                  disabled={loading || saving || resetting}
                  onClick={() => void handleSave(true)}
                  className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50"
                >
                  <Sparkles className="w-4 h-4" />
                  {saving ? '处理中...' : '保存并立即套用'}
                </button>
              )}
            </div>
          </div>
        </div>
      </div>

      <ConfirmModal
        open={resetConfirmOpen}
        title="确认恢复内置默认模板"
        description="将清空当前自定义的 ASP.NET .service 模板并恢复为系统内置默认模板。已部署到远端服务器的服务配置不受影响。"
        confirmLabel="确认恢复默认"
        danger
        loading={resetting}
        onCancel={() => {
          if (!resetting) setResetConfirmOpen(false);
        }}
        onConfirm={() => void handleResetConfirm()}
      />
    </>
  );
}
