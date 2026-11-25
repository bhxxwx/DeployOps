import { useEffect, useRef, useState } from 'react';
import { ArrowRight, CheckCircle2, FileText, Loader2, RefreshCw, TerminalSquare, X } from 'lucide-react';
import { systemdApi, tmuxApi } from '../api/client';
import type { SystemdPatchRequest, TmuxMigrateResultDto, TmuxPaneDto } from '../api/types';
import { useAppStore } from '../stores/appStore';
import { SystemdCodeEditor } from './SystemdCodeEditor';

interface TmuxMigrationModalProps {
  open: boolean;
  hostId: number;
  onMigrated: () => void;
  onClose: () => void;
}

export function TmuxMigrationModal({ open, hostId, onMigrated, onClose }: TmuxMigrationModalProps) {
  const { openJournal } = useAppStore();
  const [step, setStep] = useState<1 | 2 | 3>(1);
  const [panes, setPanes] = useState<TmuxPaneDto[]>([]);
  const [scanning, setScanning] = useState(false);
  const [selectedPane, setSelectedPane] = useState<TmuxPaneDto | null>(null);

  const [unitName, setUnitName] = useState('');
  const [description, setDescription] = useState('');
  const [workingDir, setWorkingDir] = useState('');
  const [execStart, setExecStart] = useState('');
  const [user, setUser] = useState('');
  const [rawContent, setRawContent] = useState('');
  const [killOld, setKillOld] = useState(true);
  const [enableOnBoot, setEnableOnBoot] = useState(true);
  const [startNow, setStartNow] = useState(true);

  const [migrating, setMigrating] = useState(false);
  const [syncing, setSyncing] = useState(false);
  const [result, setResult] = useState<TmuxMigrateResultDto | null>(null);
  const [error, setError] = useState<string | null>(null);

  const lastSyncedRef = useRef({
    unitName: '',
    description: '',
    user: '',
    workingDir: '',
    execStart: '',
  });

  const scan = async () => {
    setScanning(true);
    setError(null);
    try {
      const list = await tmuxApi.scanPanes(hostId);
      setPanes(list);
    } catch (err) {
      setError(err instanceof Error ? err.message : '扫描远端 tmux 会话失败');
    } finally {
      setScanning(false);
    }
  };

  useEffect(() => {
    if (!open) return;
    setStep(1);
    setSelectedPane(null);
    setResult(null);
    setError(null);
    void scan();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, hostId]);

  if (!open) return null;

  const choosePane = async (pane: TmuxPaneDto) => {
    const wd = pane.resolvedWorkingDir || pane.paneCurrentPath;
    const cmd = pane.resolvedCommandLine || pane.paneCommand;
    const usr = pane.processUser || 'root';

    setSelectedPane(pane);
    setUnitName(pane.suggestedServiceName);
    setDescription(pane.suggestedDescription);
    setWorkingDir(wd);
    setExecStart(cmd);
    setUser(usr);
    setError(null);

    try {
      const rendered = await systemdApi.template({
        unitName: pane.suggestedServiceName,
        description: pane.suggestedDescription,
        workingDirectory: wd,
        execStart: cmd,
        user: usr,
        group: usr,
        extractedEnvVars: pane.extractedEnvVars,
      });
      setRawContent(rendered.rawContent);
      lastSyncedRef.current = {
        unitName: pane.suggestedServiceName,
        description: pane.suggestedDescription,
        user: usr,
        workingDir: wd,
        execStart: cmd,
      };
    } catch (err) {
      setError(err instanceof Error ? err.message : '生成 systemd 模板失败');
    }
    setStep(2);
  };

  const syncFieldsToEditor = async (forceAll: boolean) => {
    if (!selectedPane) return;

    const last = lastSyncedRef.current;
    const patchReq: SystemdPatchRequest = { baseContent: rawContent };

    if (forceAll) {
      if (rawContent.trim() === '') {
        setSyncing(true);
        setError(null);
        try {
          const rendered = await systemdApi.template({
            unitName: unitName || selectedPane.suggestedServiceName,
            description,
            workingDirectory: workingDir,
            execStart,
            user,
            group: user,
            extractedEnvVars: selectedPane.extractedEnvVars,
          });
          setRawContent(rendered.rawContent);
          lastSyncedRef.current = { unitName, description, user, workingDir, execStart };
        } catch (err) {
          setError(err instanceof Error ? err.message : '刷新 systemd 配置文本失败');
        } finally {
          setSyncing(false);
        }
        return;
      }

      patchReq.unitName = unitName;
      patchReq.previousUnitName = last.unitName;
      patchReq.description = description;
      patchReq.user = user;
      patchReq.previousUser = last.user;
      patchReq.workingDirectory = workingDir;
      patchReq.previousWorkingDirectory = last.workingDir;
      patchReq.execStart = execStart;
    } else {
      let hasChanges = false;
      if (unitName !== last.unitName) {
        patchReq.unitName = unitName;
        patchReq.previousUnitName = last.unitName;
        hasChanges = true;
      }
      if (description !== last.description) {
        patchReq.description = description;
        hasChanges = true;
      }
      if (user !== last.user) {
        patchReq.user = user;
        patchReq.previousUser = last.user;
        hasChanges = true;
      }
      if (workingDir !== last.workingDir) {
        patchReq.workingDirectory = workingDir;
        patchReq.previousWorkingDirectory = last.workingDir;
        hasChanges = true;
      }
      if (execStart !== last.execStart) {
        patchReq.execStart = execStart;
        hasChanges = true;
      }

      if (!hasChanges) {
        return;
      }
    }

    setSyncing(true);
    setError(null);
    try {
      const res = await systemdApi.patch(hostId, patchReq);
      setRawContent(res.rawContent);
      lastSyncedRef.current = { unitName, description, user, workingDir, execStart };
    } catch (err) {
      setError(err instanceof Error ? err.message : '刷新 systemd 配置文本失败');
    } finally {
      setSyncing(false);
    }
  };

  const handleMigrate = async () => {
    setMigrating(true);
    setError(null);
    try {
      const res = await tmuxApi.migrate(hostId, {
        unitName,
        rawContent,
        killExistingTmuxProcess: killOld,
        targetPid: selectedPane?.targetPid,
        sessionName: selectedPane?.sessionName,
        windowIndex: selectedPane?.windowIndex,
        paneIndex: selectedPane?.paneIndex,
        enableOnBoot,
        startNow,
      });
      setResult(res);
      setStep(3);
      onMigrated();
    } catch (err) {
      setError(err instanceof Error ? err.message : '迁移部署失败');
    } finally {
      setMigrating(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
      <div className="w-full max-w-5xl rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col max-h-[90vh]">
        <div className="flex items-center justify-between px-5 py-4 border-b border-slate-200 dark:border-slate-800">
          <div className="flex items-center gap-2.5">
            <TerminalSquare className="w-5 h-5 text-indigo-500" />
            <div>
              <h3 className="font-semibold text-base text-slate-900 dark:text-slate-100">tmux 一键迁移 systemd 向导</h3>
              <p className="text-xs text-slate-500">自动沿 tmux 子进程树提取真实应用命令、工作目录与环境变量</p>
            </div>
          </div>
          <button onClick={onClose} className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800">
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="flex-1 overflow-y-auto p-5 space-y-4">
          {error && (
            <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500 whitespace-pre-wrap">
              {error}
            </div>
          )}

          {step === 1 && (
            <div className="space-y-3">
              <div className="flex items-center justify-between">
                <h4 className="text-sm font-medium">步骤 1：选择远端活跃的 tmux 会话进程</h4>
                <button
                  type="button"
                  onClick={() => void scan()}
                  disabled={scanning}
                  className="inline-flex items-center gap-1 px-3 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                >
                  <RefreshCw className={`w-3.5 h-3.5 ${scanning ? 'animate-spin' : ''}`} />
                  重新扫描
                </button>
              </div>

              {scanning ? (
                <div className="py-12 text-center text-sm text-slate-400">正在探测远端 tmux 进程树...</div>
              ) : panes.length === 0 ? (
                <div className="py-12 text-center text-sm text-slate-400">
                  未检测到运行中的 tmux 会话（或服务器未安装 tmux）。
                </div>
              ) : (
                <div className="space-y-2.5">
                  {panes.map((p) => (
                    <div
                      key={`${p.sessionName}-${p.windowIndex}-${p.paneIndex}`}
                      className="p-4 rounded-xl border border-slate-200 dark:border-slate-800 hover:border-indigo-500/50 transition-colors flex items-center justify-between gap-4"
                    >
                      <div className="min-w-0 space-y-1">
                        <div className="flex items-center gap-2 text-sm font-semibold">
                          <span className="px-2 py-0.5 text-xs rounded bg-indigo-500/15 text-indigo-500 font-mono">
                            {p.sessionName}:{p.windowIndex}.{p.paneIndex}
                          </span>
                          <span className="truncate">{p.suggestedServiceName}</span>
                          <span className="text-xs font-normal text-slate-400">
                            PID: {p.targetPid ?? p.panePid} · User: {p.processUser || '-'}
                          </span>
                        </div>
                        <div className="text-xs font-mono text-slate-600 dark:text-slate-300 truncate">
                          命令：{p.resolvedCommandLine || p.paneCommand}
                        </div>
                        <div className="text-xs font-mono text-slate-400 truncate">
                          目录：{p.resolvedWorkingDir || p.paneCurrentPath} · 提取环境变量：{p.extractedEnvVars.length} 项
                        </div>
                      </div>
                      <button
                        type="button"
                        onClick={() => void choosePane(p)}
                        className="inline-flex items-center gap-1 px-3 py-2 text-xs font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 shrink-0"
                      >
                        选定并配置 <ArrowRight className="w-3.5 h-3.5" />
                      </button>
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}

          {step === 2 && selectedPane && (
            <div className="space-y-4">
              <div className="flex items-center justify-between">
                <h4 className="text-sm font-medium">步骤 2：核对生成参数与端口切换策略</h4>
                <button type="button" onClick={() => setStep(1)} className="text-xs text-indigo-500 hover:underline">
                  ← 返回重选 tmux 会话
                </button>
              </div>

              <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                <div>
                  <label className="block text-xs text-slate-500 mb-1">服务 Unit 名称</label>
                  <input
                    value={unitName}
                    onChange={(e) => setUnitName(e.target.value)}
                    onBlur={() => void syncFieldsToEditor(false)}
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
                <div>
                  <label className="block text-xs text-slate-500 mb-1">服务描述 (Description)</label>
                  <input
                    value={description}
                    onChange={(e) => setDescription(e.target.value)}
                    onBlur={() => void syncFieldsToEditor(false)}
                    className="w-full px-3 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
                <div>
                  <label className="block text-xs text-slate-500 mb-1">运行用户 (User)</label>
                  <input
                    value={user}
                    onChange={(e) => setUser(e.target.value)}
                    onBlur={() => void syncFieldsToEditor(false)}
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
                <div>
                  <label className="block text-xs text-slate-500 mb-1">WorkingDirectory</label>
                  <input
                    value={workingDir}
                    onChange={(e) => setWorkingDir(e.target.value)}
                    onBlur={() => void syncFieldsToEditor(false)}
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
                <div className="md:col-span-2">
                  <label className="block text-xs text-slate-500 mb-1">ExecStart</label>
                  <input
                    value={execStart}
                    onChange={(e) => setExecStart(e.target.value)}
                    onBlur={() => void syncFieldsToEditor(false)}
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              </div>

              <div>
                <div className="flex items-center justify-between mb-1">
                  <label className="text-xs text-slate-500">
                    待写入的 .service 配置文件内容（支持语法高亮与 Ctrl+/ 注释切换，刷新保留自定义配置）
                  </label>
                  <button
                    type="button"
                    disabled={syncing}
                    onClick={() => void syncFieldsToEditor(true)}
                    className="text-xs text-indigo-500 hover:underline disabled:opacity-50"
                  >
                    {syncing ? '正在同步...' : '根据上方字段刷新文本'}
                  </button>
                </div>
                <div className="h-[360px] rounded-xl overflow-hidden border border-slate-200 dark:border-slate-800 bg-white dark:bg-[#0b1120]">
                  <SystemdCodeEditor value={rawContent} onChange={setRawContent} />
                </div>
              </div>

              <div className="p-3.5 rounded-xl bg-amber-500/10 border border-amber-500/30 space-y-2 text-xs">
                <label className="flex items-center gap-2 font-medium text-amber-600 dark:text-amber-300 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={killOld}
                    onChange={(e) => setKillOld(e.target.checked)}
                    className="rounded border-amber-400 text-indigo-600"
                  />
                  先终止原 tmux 进程 (PID: {selectedPane.targetPid ?? selectedPane.panePid}) 再启动新服务（防止端口冲突）
                </label>
                <div className="flex gap-5 pl-6 text-slate-600 dark:text-slate-300">
                  <label className="flex items-center gap-1.5 cursor-pointer">
                    <input type="checkbox" checked={enableOnBoot} onChange={(e) => setEnableOnBoot(e.target.checked)} />
                    设为开机自启 (enable)
                  </label>
                  <label className="flex items-center gap-1.5 cursor-pointer">
                    <input type="checkbox" checked={startNow} onChange={(e) => setStartNow(e.target.checked)} />
                    立即启动服务 (start)
                  </label>
                </div>
              </div>
            </div>
          )}

          {step === 3 && result && (
            <div className="py-6 space-y-4 text-center">
              <CheckCircle2 className="w-12 h-12 text-emerald-500 mx-auto" />
              <div>
                <h4 className="text-lg font-semibold">{result.unitName} 迁移完成</h4>
                <p className="text-sm text-slate-500 mt-1">{result.output}</p>
                {result.killMessage && <p className="text-xs text-slate-400 mt-1">{result.killMessage}</p>}
              </div>
              <div className="flex justify-center gap-3 pt-2">
                <button
                  type="button"
                  onClick={() => openJournal(hostId, result.unitName)}
                  className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
                >
                  <FileText className="w-4 h-4" />
                  查看 journalctl 日志
                </button>
                <button
                  type="button"
                  onClick={onClose}
                  className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                >
                  完成并关闭
                </button>
              </div>
            </div>
          )}
        </div>

        {step === 2 && (
          <div className="px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex justify-end gap-2">
            <button
              type="button"
              onClick={onClose}
              className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
            >
              取消
            </button>
            <button
              type="button"
              disabled={migrating || syncing}
              onClick={() => void handleMigrate()}
              className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50"
            >
              {migrating && <Loader2 className="w-4 h-4 animate-spin" />}
              {migrating ? '正在迁移部署...' : '确认迁移并部署'}
            </button>
          </div>
        )}
      </div>
    </div>
  );
}
