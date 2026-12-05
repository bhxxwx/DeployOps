import { useEffect, useMemo, useRef, useState } from 'react';
import { CheckCircle2, Code2, FileCode2, FormInput, Plus, ShieldAlert, Sparkles, Trash2, X } from 'lucide-react';
import { systemdApi } from '../api/client';
import type { SystemdPatchRequest, SystemdUnitModelDto } from '../api/types';
import { ConfirmModal } from './ConfirmModal';
import { CustomSelect } from './CustomSelect';
import { SystemdCodeEditor } from './SystemdCodeEditor';
import { SystemdTemplateModal, type SystemdTemplatePreviewContext } from './SystemdTemplateModal';

interface SystemdEditorModalProps {
  open: boolean;
  hostId: number;
  initialUnitName?: string | null; // null => create new service
  initialIsProtected?: boolean;
  initialIsCustom?: boolean;
  onSaved: () => void;
  onDeleted?: () => void;
  onClose: () => void;
}

const DEFAULT_MODEL: SystemdUnitModelDto = {
  unitName: 'myapp.service',
  description: 'ASP.NET Core Service (myapp)',
  after: 'network-online.target',
  wants: 'network-online.target',
  serviceType: 'exec',
  workingDirectory: '/var/www/myapp',
  execStart: '/usr/bin/dotnet /var/www/myapp/MyApp.dll',
  restart: 'on-failure',
  restartSec: 10,
  user: 'www-data',
  group: 'www-data',
  environment: [
    { key: 'ASPNETCORE_ENVIRONMENT', value: 'Production' },
    { key: 'ASPNETCORE_FORWARDEDHEADERS_ENABLED', value: 'true' },
    { key: 'DOTNET_NOLOGO', value: 'true' },
  ],
  wantedBy: 'multi-user.target',
  extraUnitLines: [],
  extraServiceLines: [],
  extraInstallLines: [],
};

const BASE_SERVICE_TYPES = [
  { value: 'exec', label: 'exec', description: '等待进程启动成功（推荐）' },
  { value: 'simple', label: 'simple', description: '默认简单启动' },
  { value: 'forking', label: 'forking', description: '后台守护进程 fork' },
  { value: 'oneshot', label: 'oneshot', description: '一次性任务' },
  { value: 'notify', label: 'notify', description: 'sd_notify 就绪通知' },
  { value: 'idle', label: 'idle', description: '空闲后启动' },
];

const BASE_RESTART_OPTIONS = [
  { value: 'on-failure', label: 'on-failure', description: '异常退出时重启' },
  { value: 'always', label: 'always', description: '始终自动重启' },
  { value: 'no', label: 'no', description: '不自动重启' },
];

export function SystemdEditorModal({
  open,
  hostId,
  initialUnitName,
  initialIsProtected,
  initialIsCustom,
  onSaved,
  onDeleted,
  onClose,
}: SystemdEditorModalProps) {
  const [mode, setMode] = useState<'form' | 'source'>('form');
  const [model, setModel] = useState<SystemdUnitModelDto>(DEFAULT_MODEL);
  const [rawContent, setRawContent] = useState('');
  const [enableOnBoot, setEnableOnBoot] = useState(true);
  const [restartAfterSave, setRestartAfterSave] = useState(true);
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [verifying, setVerifying] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [deleteConfirmOpen, setDeleteConfirmOpen] = useState(false);
  const [templateEditorOpen, setTemplateEditorOpen] = useState(false);
  const [templatePreviewContext, setTemplatePreviewContext] = useState<SystemdTemplatePreviewContext | null>(null);
  const [sourceMeta, setSourceMeta] = useState<{
    exists: boolean;
    isProtected: boolean;
    isCustom: boolean;
    boundProjectNames: string[];
  }>({
    exists: false,
    isProtected: false,
    isCustom: false,
    boundProjectNames: [],
  });
  const [verifyMsg, setVerifyMsg] = useState<{ ok: boolean; text: string } | null>(null);
  const [error, setError] = useState<string | null>(null);

  const initialMetaRef = useRef({
    isProtected: Boolean(initialIsProtected),
    isCustom: Boolean(initialIsCustom),
  });
  initialMetaRef.current = {
    isProtected: Boolean(initialIsProtected),
    isCustom: Boolean(initialIsCustom),
  };

  const dirtyFieldsRef = useRef<Set<keyof SystemdUnitModelDto>>(new Set());
  const sourceEditedRef = useRef(false);
  const lastSyncedRef = useRef({
    unitName: DEFAULT_MODEL.unitName,
    user: DEFAULT_MODEL.user,
    workingDirectory: DEFAULT_MODEL.workingDirectory,
  });

  const serviceTypeOptions = useMemo(() => {
    const cur = model.serviceType?.trim();
    if (!cur || BASE_SERVICE_TYPES.some((o) => o.value === cur)) {
      return BASE_SERVICE_TYPES;
    }
    return [{ value: cur, label: cur, description: '当前配置值' }, ...BASE_SERVICE_TYPES];
  }, [model.serviceType]);

  const restartOptions = useMemo(() => {
    const cur = model.restart?.trim();
    if (!cur || BASE_RESTART_OPTIONS.some((o) => o.value === cur)) {
      return BASE_RESTART_OPTIONS;
    }
    return [{ value: cur, label: cur, description: '当前配置值' }, ...BASE_RESTART_OPTIONS];
  }, [model.restart]);

  const updateModelField = (
    patch: Partial<SystemdUnitModelDto>,
    ...keys: (keyof SystemdUnitModelDto)[]
  ) => {
    for (const key of keys) {
      dirtyFieldsRef.current.add(key);
    }
    setModel((prev) => ({ ...prev, ...patch }));
  };

  useEffect(() => {
    if (!open) return;
    setError(null);
    setVerifyMsg(null);
    setMode('form');
    setDeleteConfirmOpen(false);
    setTemplateEditorOpen(false);
    setTemplatePreviewContext(null);
    setDeleting(false);
    sourceEditedRef.current = false;
    setSourceMeta({
      exists: Boolean(initialUnitName),
      isProtected: initialMetaRef.current.isProtected,
      isCustom: initialMetaRef.current.isCustom,
      boundProjectNames: [],
    });
    dirtyFieldsRef.current.clear();

    const load = async () => {
      setLoading(true);
      try {
        if (initialUnitName) {
          const src = await systemdApi.getSource(hostId, initialUnitName);
          setModel(src.parsedModel);
          setRawContent(src.rawContent);
          setSourceMeta({
            exists: src.exists,
            isProtected: src.isProtected,
            isCustom: src.isCustom,
            boundProjectNames: src.boundProjectNames ?? [],
          });
          lastSyncedRef.current = {
            unitName: src.parsedModel.unitName,
            user: src.parsedModel.user,
            workingDirectory: src.parsedModel.workingDirectory,
          };
        } else {
          const tpl = await systemdApi.aspNetTemplate('myapp.service');
          setModel(tpl.model);
          setRawContent(tpl.rawContent);
          lastSyncedRef.current = {
            unitName: tpl.model.unitName,
            user: tpl.model.user,
            workingDirectory: tpl.model.workingDirectory,
          };
        }
        dirtyFieldsRef.current.clear();
      } catch (err) {
        setError(err instanceof Error ? err.message : '加载服务配置失败');
      } finally {
        setLoading(false);
      }
    };

    void load();
  }, [open, hostId, initialUnitName]);

  if (!open) return null;

  const isEditing = Boolean(initialUnitName);
  const deleteDisabledReason = !isEditing
    ? ''
    : sourceMeta.isProtected
      ? '核心保护服务禁止删除'
      : !sourceMeta.exists
        ? '远端不存在该服务配置文件，无法删除'
        : !sourceMeta.isCustom
          ? '仅支持删除 /etc/systemd/system/ 下的自定义服务，系统内置或软件包服务不可删除'
          : '';
  const deleteDisabled = loading || saving || deleting || Boolean(deleteDisabledReason);

  const syncFormToSource = async (nextModel = model): Promise<string> => {
    const hasBase = rawContent.trim().length > 0;
    const dirty = dirtyFieldsRef.current;

    if (hasBase && dirty.size === 0) {
      return rawContent;
    }

    const patchReq: SystemdPatchRequest = { baseContent: rawContent };
    if (hasBase) {
      if (dirty.has('unitName')) {
        patchReq.unitName = nextModel.unitName;
        patchReq.previousUnitName = lastSyncedRef.current.unitName;
      }
      if (dirty.has('description')) patchReq.description = nextModel.description;
      if (dirty.has('after')) patchReq.after = nextModel.after;
      if (dirty.has('wants')) patchReq.wants = nextModel.wants;
      if (dirty.has('serviceType')) patchReq.serviceType = nextModel.serviceType;
      if (dirty.has('workingDirectory')) {
        patchReq.workingDirectory = nextModel.workingDirectory;
        patchReq.previousWorkingDirectory = lastSyncedRef.current.workingDirectory;
      }
      if (dirty.has('execStart')) patchReq.execStart = nextModel.execStart;
      if (dirty.has('restart')) patchReq.restart = nextModel.restart;
      if (dirty.has('restartSec')) patchReq.restartSec = nextModel.restartSec;
      if (dirty.has('user')) {
        patchReq.user = nextModel.user;
        patchReq.previousUser = lastSyncedRef.current.user;
      }
      if (dirty.has('group')) patchReq.group = nextModel.group ?? '';
      if (dirty.has('environment')) patchReq.environment = nextModel.environment;
      if (dirty.has('wantedBy')) patchReq.wantedBy = nextModel.wantedBy;
    } else {
      patchReq.unitName = nextModel.unitName;
      patchReq.description = nextModel.description;
      patchReq.after = nextModel.after;
      patchReq.wants = nextModel.wants;
      patchReq.serviceType = nextModel.serviceType;
      patchReq.workingDirectory = nextModel.workingDirectory;
      patchReq.execStart = nextModel.execStart;
      patchReq.restart = nextModel.restart;
      patchReq.restartSec = nextModel.restartSec;
      patchReq.user = nextModel.user;
      patchReq.group = nextModel.group ?? '';
      patchReq.environment = nextModel.environment;
      patchReq.wantedBy = nextModel.wantedBy;
    }

    const patched = await systemdApi.patch(hostId, patchReq);
    setRawContent(patched.rawContent);
    dirtyFieldsRef.current.clear();
    lastSyncedRef.current = {
      unitName: nextModel.unitName,
      user: nextModel.user,
      workingDirectory: nextModel.workingDirectory,
    };
    return patched.rawContent;
  };

  const handleSwitchMode = async (target: 'form' | 'source') => {
    if (target === mode) return;
    setError(null);
    try {
      if (target === 'source') {
        await syncFormToSource();
      } else {
        const parsed = await systemdApi.parse(hostId, model.unitName, rawContent);
        setModel(parsed);
        dirtyFieldsRef.current.clear();
        lastSyncedRef.current = {
          unitName: parsed.unitName,
          user: parsed.user,
          workingDirectory: parsed.workingDirectory,
        };
      }
      setMode(target);
    } catch (err) {
      setError(err instanceof Error ? err.message : '模式切换同步失败');
    }
  };

  const resolveCurrentModelForTemplate = async (): Promise<SystemdUnitModelDto> => {
    let base = model;
    if (mode === 'source' && rawContent.trim()) {
      try {
        base = await systemdApi.parse(hostId, model.unitName || 'myapp.service', rawContent);
      } catch {
        base = model;
      }
    }
    return base;
  };

  const handleApplyAspNetTemplate = async () => {
    setError(null);
    try {
      const base = await resolveCurrentModelForTemplate();
      const preserveAll = isEditing || (mode === 'source' && sourceEditedRef.current);
      const dirty = dirtyFieldsRef.current;

      const preserveEnv =
        (preserveAll || dirty.has('environment')) &&
        base.environment &&
        base.environment.length > 0;

      const tpl = await systemdApi.template({
        unitName: base.unitName || 'myapp.service',
        description: preserveAll || dirty.has('description') ? base.description || null : null,
        workingDirectory: preserveAll || dirty.has('workingDirectory') ? base.workingDirectory || null : null,
        execStart: preserveAll || dirty.has('execStart') ? base.execStart || null : null,
        user: preserveAll || dirty.has('user') ? base.user || null : null,
        group: preserveAll || dirty.has('group') ? base.group || null : null,
        extractedEnvVars: preserveEnv ? base.environment : null,
        envMergeComment: preserveEnv ? '# 以下为当前服务原有的自定义环境变量，请核对后保留' : null,
      });

      setModel(tpl.model);
      setRawContent(tpl.rawContent);
      setVerifyMsg(null);
      dirtyFieldsRef.current.clear();
      sourceEditedRef.current = false;
      lastSyncedRef.current = {
        unitName: tpl.model.unitName,
        user: tpl.model.user,
        workingDirectory: tpl.model.workingDirectory,
      };
    } catch (err) {
      setError(err instanceof Error ? err.message : '套用 ASP.NET 模板失败');
    }
  };

  const handleOpenTemplateEditor = async () => {
    const base = await resolveCurrentModelForTemplate();
    const preserveAll = isEditing || (mode === 'source' && sourceEditedRef.current);
    const dirty = dirtyFieldsRef.current;

    setTemplatePreviewContext({
      unitName: base.unitName || 'myapp.service',
      description: preserveAll || dirty.has('description') ? base.description : undefined,
      workingDirectory: preserveAll || dirty.has('workingDirectory') ? base.workingDirectory : undefined,
      execStart: preserveAll || dirty.has('execStart') ? base.execStart : undefined,
      user: preserveAll || dirty.has('user') ? base.user : undefined,
      group: preserveAll || dirty.has('group') ? base.group : undefined,
      environment: preserveAll || dirty.has('environment') ? base.environment : undefined,
    });
    setTemplateEditorOpen(true);
  };

  const handleVerify = async () => {
    setVerifying(true);
    setVerifyMsg(null);
    setError(null);
    try {
      const content = mode === 'form' ? await syncFormToSource() : rawContent;
      const res = await systemdApi.verify(hostId, model.unitName, content);
      setVerifyMsg({ ok: res.isValid, text: res.output });
    } catch (err) {
      setError(err instanceof Error ? err.message : '语法校验失败');
    } finally {
      setVerifying(false);
    }
  };

  const handleSave = async () => {
    setSaving(true);
    setError(null);
    try {
      const content = mode === 'form' ? await syncFormToSource() : rawContent;
      await systemdApi.saveAndApply(hostId, model.unitName, content, enableOnBoot, restartAfterSave);
      onSaved();
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : '保存并应用失败');
    } finally {
      setSaving(false);
    }
  };

  const handleDeleteConfirm = async () => {
    if (!initialUnitName) return;
    setDeleting(true);
    setError(null);
    try {
      await systemdApi.deleteService(hostId, initialUnitName, initialUnitName);
      setDeleteConfirmOpen(false);
      if (onDeleted) {
        onDeleted();
      } else {
        onSaved();
      }
      onClose();
    } catch (err) {
      setDeleteConfirmOpen(false);
      setError(err instanceof Error ? err.message : '删除服务失败');
    } finally {
      setDeleting(false);
    }
  };

  const deleteConfirmDescription = (() => {
    const unit = initialUnitName ?? '';
    const lines = [
      `确定要停止并永久删除远端 systemd 服务 [${unit}] 吗？`,
      '',
      `将依次执行：systemctl stop -> systemctl disable -> 删除 /etc/systemd/system/${unit}（及同名 .d 扩展目录）-> systemctl daemon-reload。`,
      '此操作不会删除工作目录中的应用程序文件和项目数据。',
    ];
    if (sourceMeta.boundProjectNames.length > 0) {
      lines.push('');
      lines.push(
        `注意：以下发布项目当前绑定了该服务，删除后将自动解除绑定（置空 BoundServiceUnit）：\n• ${sourceMeta.boundProjectNames.join('\n• ')}`
      );
    }
    return lines.join('\n');
  })();

  return (
    <>
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
      <div className="w-full max-w-4xl rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col max-h-[90vh]">
        {/* Header */}
        <div className="flex items-center justify-between px-5 py-3.5 border-b border-slate-200 dark:border-slate-800">
          <div className="flex items-center gap-3">
            <h3 className="font-semibold text-base text-slate-900 dark:text-slate-100">
              {initialUnitName ? `编辑服务配置 — ${initialUnitName}` : '新建 systemd 服务'}
            </h3>
            {isEditing && sourceMeta.isProtected && (
              <span
                className="inline-flex items-center gap-0.5 px-1.5 py-0.5 text-[10px] rounded bg-rose-500/10 text-rose-500 shrink-0 whitespace-nowrap"
                title="受保护关键系统服务"
              >
                <ShieldAlert className="w-3 h-3" /> 核心保护
              </span>
            )}
            <div className="flex rounded-lg border border-slate-200 dark:border-slate-700 p-0.5 bg-slate-100 dark:bg-slate-950">
              <button
                type="button"
                onClick={() => void handleSwitchMode('form')}
                className={`inline-flex items-center gap-1 px-2.5 py-1 text-xs rounded-md font-medium transition-colors ${
                  mode === 'form' ? 'bg-white dark:bg-slate-800 text-indigo-600 dark:text-indigo-400 shadow-xs' : 'text-slate-500'
                }`}
              >
                <FormInput className="w-3.5 h-3.5" />
                可视化配置
              </button>
              <button
                type="button"
                onClick={() => void handleSwitchMode('source')}
                className={`inline-flex items-center gap-1 px-2.5 py-1 text-xs rounded-md font-medium transition-colors ${
                  mode === 'source' ? 'bg-white dark:bg-slate-800 text-indigo-600 dark:text-indigo-400 shadow-xs' : 'text-slate-500'
                }`}
              >
                <Code2 className="w-3.5 h-3.5" />
                源码编辑器 (Monaco)
              </button>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              disabled={loading}
              onClick={() => void handleApplyAspNetTemplate()}
              className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg bg-indigo-500/10 text-indigo-600 dark:text-indigo-400 hover:bg-indigo-500/20 disabled:opacity-40"
              title="按当前已保存的 ASP.NET 模板重新生成配置（保留当前服务核心字段与环境变量）"
            >
              <Sparkles className="w-3.5 h-3.5" />
              套用 ASP.NET 模板
            </button>
            <button
              type="button"
              disabled={loading}
              onClick={() => void handleOpenTemplateEditor()}
              className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-slate-200 dark:border-slate-700 text-slate-600 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
              title="自定义 ASP.NET .service 模板"
            >
              <FileCode2 className="w-3.5 h-3.5" />
              编辑模板
            </button>
            <button
              type="button"
              disabled={deleting}
              onClick={onClose}
              className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-50"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        </div>

        {/* Body */}
        <div className="flex-1 overflow-y-auto p-5 space-y-4">
          {error && (
            <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500 whitespace-pre-wrap">
              {error}
            </div>
          )}

          {verifyMsg && (
            <div
              className={`p-3 rounded-lg border text-xs flex items-start gap-2 whitespace-pre-wrap ${
                verifyMsg.ok
                  ? 'bg-emerald-500/10 border-emerald-500/30 text-emerald-600 dark:text-emerald-400'
                  : 'bg-rose-500/10 border-rose-500/30 text-rose-500'
              }`}
            >
              {verifyMsg.ok ? <CheckCircle2 className="w-4 h-4 shrink-0 mt-0.5" /> : <ShieldAlert className="w-4 h-4 shrink-0 mt-0.5" />}
              <span>{verifyMsg.text}</span>
            </div>
          )}

          {loading ? (
            <div className="py-12 text-center text-sm text-slate-400">正在加载远端服务配置...</div>
          ) : mode === 'form' ? (
            <div className="space-y-5">
              {/* Unit Name */}
              <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">服务 Unit 文件名 (.service)</label>
                  <input
                    type="text"
                    disabled={Boolean(initialUnitName)}
                    value={model.unitName}
                    onChange={(e) => updateModelField({ unitName: e.target.value }, 'unitName')}
                    placeholder="myapp.service"
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 disabled:opacity-60"
                  />
                </div>
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">[Unit] Description</label>
                  <input
                    type="text"
                    value={model.description}
                    onChange={(e) => updateModelField({ description: e.target.value }, 'description')}
                    className="w-full px-3 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              </div>

              <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">[Unit] After</label>
                  <input
                    type="text"
                    value={model.after}
                    onChange={(e) => updateModelField({ after: e.target.value }, 'after')}
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">[Unit] Wants (可选)</label>
                  <input
                    type="text"
                    value={model.wants}
                    onChange={(e) => updateModelField({ wants: e.target.value }, 'wants')}
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              </div>

              {/* Service section */}
              <div className="p-4 rounded-xl border border-slate-200 dark:border-slate-800 space-y-4 bg-slate-50/50 dark:bg-slate-950/40">
                <div className="text-xs font-semibold uppercase tracking-wider text-indigo-500">[Service] 核心运行参数</div>

                <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
                  <div>
                    <label className="block text-xs font-medium text-slate-500 mb-1">Type</label>
                    <CustomSelect<string>
                      value={model.serviceType}
                      onChange={(val) => updateModelField({ serviceType: val }, 'serviceType')}
                      className="w-full"
                      options={serviceTypeOptions}
                    />
                  </div>
                  <div>
                    <label className="block text-xs font-medium text-slate-500 mb-1">User</label>
                    <input
                      type="text"
                      value={model.user}
                      onChange={(e) => updateModelField({ user: e.target.value }, 'user')}
                      className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                    />
                  </div>
                  <div>
                    <label className="block text-xs font-medium text-slate-500 mb-1">Group (可选)</label>
                    <input
                      type="text"
                      value={model.group ?? ''}
                      onChange={(e) => updateModelField({ group: e.target.value || null }, 'group')}
                      placeholder="留空则使用主用户组"
                      className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                    />
                  </div>
                </div>

                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">WorkingDirectory</label>
                  <input
                    type="text"
                    value={model.workingDirectory}
                    onChange={(e) => updateModelField({ workingDirectory: e.target.value }, 'workingDirectory')}
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>

                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">ExecStart</label>
                  <input
                    type="text"
                    value={model.execStart}
                    onChange={(e) => updateModelField({ execStart: e.target.value }, 'execStart')}
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>

                <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
                  <div>
                    <label className="block text-xs font-medium text-slate-500 mb-1">Restart</label>
                    <CustomSelect<string>
                      value={model.restart}
                      onChange={(val) => updateModelField({ restart: val }, 'restart')}
                      className="w-full"
                      options={restartOptions}
                    />
                  </div>
                  <div>
                    <label className="block text-xs font-medium text-slate-500 mb-1">RestartSec (秒)</label>
                    <input
                      type="number"
                      min={1}
                      value={model.restartSec}
                      onChange={(e) => updateModelField({ restartSec: Number(e.target.value) || 5 }, 'restartSec')}
                      className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                    />
                  </div>
                  <div>
                    <label className="block text-xs font-medium text-slate-500 mb-1">[Install] WantedBy</label>
                    <input
                      type="text"
                      value={model.wantedBy}
                      onChange={(e) => updateModelField({ wantedBy: e.target.value }, 'wantedBy')}
                      className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                    />
                  </div>
                </div>

                {/* Environment Variables */}
                <div className="space-y-2">
                  <div className="flex items-center justify-between">
                    <label className="text-xs font-medium text-slate-500">Environment 环境变量</label>
                    <button
                      type="button"
                      onClick={() =>
                        updateModelField(
                          { environment: [...model.environment, { key: '', value: '' }] },
                          'environment'
                        )
                      }
                      className="inline-flex items-center gap-1 text-xs text-indigo-500 hover:text-indigo-400"
                    >
                      <Plus className="w-3.5 h-3.5" /> 添加变量
                    </button>
                  </div>

                  {model.environment.map((env, idx) => (
                    <div key={idx} className="flex items-center gap-2">
                      <input
                        type="text"
                        placeholder="KEY"
                        value={env.key}
                        onChange={(e) => {
                          const next = [...model.environment];
                          next[idx] = { ...next[idx], key: e.target.value };
                          updateModelField({ environment: next }, 'environment');
                        }}
                        className="w-1/3 px-2.5 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                      />
                      <span className="text-slate-400">=</span>
                      <input
                        type="text"
                        placeholder="VALUE"
                        value={env.value}
                        onChange={(e) => {
                          const next = [...model.environment];
                          next[idx] = { ...next[idx], value: e.target.value };
                          updateModelField({ environment: next }, 'environment');
                        }}
                        className="flex-1 px-2.5 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                      />
                      <button
                        type="button"
                        onClick={() =>
                          updateModelField(
                            { environment: model.environment.filter((_, i) => i !== idx) },
                            'environment'
                          )
                        }
                        className="p-1.5 rounded text-slate-400 hover:text-rose-500"
                      >
                        <Trash2 className="w-3.5 h-3.5" />
                      </button>
                    </div>
                  ))}
                </div>
              </div>
            </div>
          ) : (
            <div className="h-[420px] rounded-xl overflow-hidden border border-slate-200 dark:border-slate-800 bg-white dark:bg-[#0b1120]">
              <SystemdCodeEditor
                value={rawContent}
                onChange={(val) => {
                  sourceEditedRef.current = true;
                  setRawContent(val);
                }}
              />
            </div>
          )}
        </div>

        {/* Footer */}
        <div className="px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-4 text-xs text-slate-600 dark:text-slate-300">
            <label className="inline-flex items-center gap-1.5 cursor-pointer">
              <input
                type="checkbox"
                checked={enableOnBoot}
                onChange={(e) => setEnableOnBoot(e.target.checked)}
                className="rounded border-slate-300 text-indigo-600"
              />
              设为开机自启 (enable)
            </label>
            <label className="inline-flex items-center gap-1.5 cursor-pointer">
              <input
                type="checkbox"
                checked={restartAfterSave}
                onChange={(e) => setRestartAfterSave(e.target.checked)}
                className="rounded border-slate-300 text-indigo-600"
              />
              保存后立即重启服务
            </label>
          </div>

          <div className="flex items-center gap-2">
            {isEditing && (
              <>
                <button
                  type="button"
                  disabled={deleteDisabled}
                  onClick={() => setDeleteConfirmOpen(true)}
                  title={deleteDisabledReason || '停止并永久删除此 systemd 服务（不会删除应用目录文件）'}
                  className={`inline-flex items-center gap-1.5 px-3.5 py-2 text-sm font-medium rounded-lg border transition-colors ${
                    deleteDisabled
                      ? 'border-slate-200 dark:border-slate-700 text-slate-400 dark:text-slate-500 opacity-60 cursor-not-allowed'
                      : 'border-rose-500/40 bg-rose-500/10 text-rose-600 dark:text-rose-400 hover:bg-rose-500/20'
                  }`}
                >
                  <Trash2 className="w-4 h-4" />
                  {deleting ? '删除中...' : '删除服务'}
                </button>
                <div className="h-5 w-px bg-slate-200 dark:bg-slate-700 mx-0.5" aria-hidden="true" />
              </>
            )}
            <button
              type="button"
              disabled={verifying || loading || deleting}
              onClick={() => void handleVerify()}
              className="px-3.5 py-2 text-sm font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-50"
            >
              {verifying ? '校验中...' : '语法校验 (verify)'}
            </button>
            <button
              type="button"
              disabled={deleting}
              onClick={onClose}
              className="px-3.5 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-50"
            >
              取消
            </button>
            <button
              type="button"
              disabled={saving || loading || deleting}
              onClick={() => void handleSave()}
              className="px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50"
            >
              {saving ? '应用中...' : '保存并应用 (daemon-reload)'}
            </button>
          </div>
        </div>
      </div>
    </div>

    <SystemdTemplateModal
      open={templateEditorOpen}
      previewContext={templatePreviewContext}
      onSavedAndApply={handleApplyAspNetTemplate}
      onClose={() => setTemplateEditorOpen(false)}
    />

    <ConfirmModal
      open={deleteConfirmOpen}
      title={`确认停止并删除服务 [${initialUnitName ?? ''}]`}
      description={deleteConfirmDescription}
      confirmLabel="确认停止并删除"
      danger
      requireTypedText={initialUnitName ?? undefined}
      loading={deleting}
      onCancel={() => {
        if (!deleting) setDeleteConfirmOpen(false);
      }}
      onConfirm={() => void handleDeleteConfirm()}
    />
    </>
  );
}
