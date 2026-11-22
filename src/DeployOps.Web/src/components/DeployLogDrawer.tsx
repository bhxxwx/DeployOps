import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import {
  AlertTriangle,
  CheckCircle2,
  ChevronDown,
  ChevronUp,
  Copy,
  FileText,
  FolderOpen,
  Loader2,
  RefreshCw,
  ScrollText,
  Search,
  Square,
  Terminal,
  Trash2,
  X,
  XCircle,
} from 'lucide-react';
import { appLogsApi, deploymentsApi } from '../api/client';
import { ensureHubStarted } from '../api/signalr';
import type { AppLogEntryDto, AppLogFileInfoDto } from '../api/types';
import { useAppStore } from '../stores/appStore';
import { formatBytes, getStatusLabel, getStatusStyles } from '../utils/format';
import {
  getSerilogBadgeClass,
  getSerilogLevelRank,
  getSerilogMessageClass,
  parseSerilogFileContent,
} from '../utils/logHighlight';
import { CustomSelect } from './CustomSelect';

const STAGES = [
  { key: 'PreBuild', label: 'Pre-Build' },
  { key: 'PreDeploy', label: 'Pre-Deploy' },
  { key: 'Sync', label: 'Sync' },
  { key: 'PostDeploy', label: 'Post-Deploy' },
  { key: 'HealthCheck', label: 'Health Check' },
];

export function DeployLogDrawer() {
  const queryClient = useQueryClient();
  const {
    sidebarCollapsed,
    drawerOpen,
    drawerTab,
    drawerHeight,
    activeRunId,
    activeProjectId,
    activeProjectName,
    activeHostId,
    activeBoundUnit,
    activeStatus,
    currentStage,
    logs,
    transferProgress,
    errorMessage,
    setDrawerOpen,
    setDrawerTab,
    setDrawerHeight,
    appendLog,
    setStage,
    setProgress,
    completeRun,
    clearLogs,
    openJournal,
  } = useAppStore();

  const [filterText, setFilterText] = useState('');
  const [autoScroll, setAutoScroll] = useState(true);
  const logBoxRef = useRef<HTMLDivElement | null>(null);
  const draggingRef = useRef(false);

  // App Logs state
  const [appEntries, setAppEntries] = useState<AppLogEntryDto[]>([]);
  const [appFiles, setAppFiles] = useState<AppLogFileInfoDto[]>([]);
  const [retentionDays, setRetentionDays] = useState(5);
  const [selectedSource, setSelectedSource] = useState<string>('live');
  const [fileContent, setFileContent] = useState<string>('');
  const [appMinLevel, setAppMinLevel] = useState<'ALL' | 'INF' | 'WRN' | 'ERR'>('ALL');
  const [appFilterText, setAppFilterText] = useState('');
  const [appLoading, setAppLoading] = useState(false);

  const loadAppLogs = useCallback(async () => {
    setAppLoading(true);
    try {
      const res = await appLogsApi.recent(400);
      setAppEntries(res.entries);
      setAppFiles(res.files);
      setRetentionDays(res.retentionDays);
      if (selectedSource !== 'live') {
        const f = await appLogsApi.readFile(selectedSource);
        setFileContent(f.content);
      }
    } catch {
      // ignore transient fetch errors
    } finally {
      setAppLoading(false);
    }
  }, [selectedSource]);

  useEffect(() => {
    if (!drawerOpen || drawerTab !== 'app-logs') return;
    void loadAppLogs();
  }, [drawerOpen, drawerTab, loadAppLogs]);

  // Connect SignalR listeners for Deployment Run + AppLogs live stream
  useEffect(() => {
    let active = true;
    let unsub: (() => void) | undefined;

    void ensureHubStarted()
      .then((conn) => {
        if (!active) return;

        const onLog = (p: { runId: string; timestamp: string; stage: string; level: string; message: string }) => {
          if (p.runId !== useAppStore.getState().activeRunId) return;
          appendLog({ timestamp: p.timestamp, stage: p.stage, level: p.level, message: p.message });
        };

        const onStage = (p: { runId: string; stage: string; status: string }) => {
          if (p.runId !== useAppStore.getState().activeRunId) return;
          setStage(p.stage, p.status);
        };

        const onProgress = (p: {
          runId: string;
          uploadedBytes: number;
          totalBytes: number;
          percentage: number;
          speedBytesPerSec: number;
        }) => {
          if (p.runId !== useAppStore.getState().activeRunId) return;
          setProgress({
            uploadedBytes: p.uploadedBytes,
            totalBytes: p.totalBytes,
            percentage: p.percentage,
            speedBytesPerSec: p.speedBytesPerSec,
          });
        };

        const onCompleted = (p: { runId: string; status: string; errorMessage?: string | null }) => {
          if (p.runId !== useAppStore.getState().activeRunId) return;
          completeRun(p.status, p.errorMessage);
          void queryClient.invalidateQueries({ queryKey: ['projects'] });
          void queryClient.invalidateQueries({ queryKey: ['deployments'] });
          if (activeProjectId) {
            void queryClient.invalidateQueries({ queryKey: ['project', activeProjectId] });
            void queryClient.invalidateQueries({ queryKey: ['project-deployments', activeProjectId] });
          }
        };

        const onAppLog = (entry: AppLogEntryDto) => {
          setAppEntries((prev) => {
            const next = [...prev, entry];
            return next.length > 1500 ? next.slice(-1500) : next;
          });
        };

        conn.on('LogLine', onLog);
        conn.on('StageChanged', onStage);
        conn.on('TransferProgress', onProgress);
        conn.on('RunCompleted', onCompleted);
        conn.on('AppLogLine', onAppLog);

        unsub = () => {
          conn.off('LogLine', onLog);
          conn.off('StageChanged', onStage);
          conn.off('TransferProgress', onProgress);
          conn.off('RunCompleted', onCompleted);
          conn.off('AppLogLine', onAppLog);
        };
      })
      .catch(() => {});

    return () => {
      active = false;
      unsub?.();
    };
  }, [appendLog, completeRun, queryClient, setProgress, setStage, activeProjectId]);

  useEffect(() => {
    if (!activeRunId || activeStatus !== 'Running') return;
    let joined = false;
    void ensureHubStarted()
      .then((conn) => {
        joined = true;
        return conn.invoke('JoinRun', activeRunId);
      })
      .catch(() => {});

    return () => {
      if (joined) {
        void ensureHubStarted().then((conn) => conn.invoke('LeaveRun', activeRunId)).catch(() => {});
      }
    };
  }, [activeRunId, activeStatus]);

  useEffect(() => {
    if (!drawerOpen || drawerTab !== 'app-logs' || selectedSource !== 'live') return;
    let joined = false;
    void ensureHubStarted()
      .then((conn) => {
        joined = true;
        return conn.invoke('JoinAppLogs');
      })
      .catch(() => {});

    return () => {
      if (joined) {
        void ensureHubStarted().then((conn) => conn.invoke('LeaveAppLogs')).catch(() => {});
      }
    };
  }, [drawerOpen, drawerTab, selectedSource]);

  useEffect(() => {
    if (autoScroll && logBoxRef.current) {
      logBoxRef.current.scrollTop = logBoxRef.current.scrollHeight;
    }
  }, [logs, appEntries, fileContent, drawerTab, autoScroll]);

  const stopDragging = useCallback(() => {
    if (!draggingRef.current) return;
    draggingRef.current = false;
    document.body.style.userSelect = '';
    document.body.style.cursor = '';
  }, []);

  useEffect(() => {
    const onMove = (e: MouseEvent) => {
      if (!draggingRef.current) return;
      e.preventDefault();
      const newHeight = window.innerHeight - e.clientY;
      setDrawerHeight(newHeight);
    };
    window.addEventListener('mousemove', onMove);
    window.addEventListener('mouseup', stopDragging);
    window.addEventListener('blur', stopDragging);
    return () => {
      stopDragging();
      window.removeEventListener('mousemove', onMove);
      window.removeEventListener('mouseup', stopDragging);
      window.removeEventListener('blur', stopDragging);
    };
  }, [setDrawerHeight, stopDragging]);

  const filteredDeployLogs = useMemo(() => {
    if (!filterText.trim()) return logs;
    const kw = filterText.trim().toLowerCase();
    return logs.filter((l) => l.message.toLowerCase().includes(kw) || l.stage.toLowerCase().includes(kw));
  }, [logs, filterText]);

  const displayedAppEntries = useMemo(() => {
    const base =
      selectedSource === 'live'
        ? appEntries.map((e) => ({
            timestamp: e.timestamp ? new Date(e.timestamp).toLocaleTimeString('zh-CN', { hour12: false }) : '',
            level: e.level,
            sourceContext: e.sourceContext,
            message: e.exception ? `${e.message}\n${e.exception}` : e.message,
          }))
        : parseSerilogFileContent(fileContent);

    const minRank = appMinLevel === 'ALL' ? 0 : getSerilogLevelRank(appMinLevel);
    const kw = appFilterText.trim().toLowerCase();

    return base.filter((item) => {
      if (getSerilogLevelRank(item.level) < minRank) return false;
      if (kw) {
        const hay = `${item.sourceContext} ${item.message}`.toLowerCase();
        if (!hay.includes(kw)) return false;
      }
      return true;
    });
  }, [selectedSource, appEntries, fileContent, appMinLevel, appFilterText]);

  const handleSourceChange = async (source: string) => {
    setSelectedSource(source);
    if (source === 'live') {
      setFileContent('');
      return;
    }
    setAppLoading(true);
    try {
      const res = await appLogsApi.readFile(source);
      setFileContent(res.content);
    } finally {
      setAppLoading(false);
    }
  };

  const activeStageIndex = STAGES.findIndex((s) => s.key === currentStage);

  if (!drawerOpen) {
    return null;
  }

  return (
    <div
      style={{ height: drawerHeight, left: sidebarCollapsed ? 64 : 240 }}
      className="fixed bottom-0 right-0 z-40 border-t border-slate-300 dark:border-slate-800 bg-slate-950 text-slate-100 shadow-2xl flex flex-col transition-[left] duration-200"
    >
      {/* Resize handle */}
      <div
        onMouseDown={(e) => {
          if (e.button !== 0) return;
          e.preventDefault();
          draggingRef.current = true;
          document.body.style.userSelect = 'none';
          document.body.style.cursor = 'ns-resize';
        }}
        className="h-1.5 cursor-ns-resize select-none bg-slate-900 hover:bg-indigo-500/70 transition-colors"
        title="拖拽调整终端高度"
      />

      {/* Drawer Header */}
      <div className="px-4 py-2 border-b border-slate-800 flex flex-wrap items-center justify-between gap-2.5 bg-slate-900/90">
        {/* Left Tabs + Run Status */}
        <div className="flex items-center gap-3 min-w-0">
          <div className="flex items-center rounded-lg border border-slate-700/80 bg-slate-950 p-0.5">
            <button
              type="button"
              onClick={() => setDrawerTab('deploy')}
              className={`inline-flex items-center gap-1.5 px-2.5 py-1 text-xs font-medium rounded-md transition-colors ${
                drawerTab === 'deploy'
                  ? 'bg-slate-800 text-indigo-300'
                  : 'text-slate-400 hover:text-slate-200'
              }`}
            >
              <Terminal className="w-3.5 h-3.5" />
              <span>部署控制台</span>
              {activeStatus === 'Running' && <span className="w-1.5 h-1.5 rounded-full bg-sky-400 animate-ping" />}
            </button>

            <button
              type="button"
              onClick={() => setDrawerTab('app-logs')}
              className={`inline-flex items-center gap-1.5 px-2.5 py-1 text-xs font-medium rounded-md transition-colors ${
                drawerTab === 'app-logs'
                  ? 'bg-slate-800 text-indigo-300'
                  : 'text-slate-400 hover:text-slate-200'
              }`}
            >
              <ScrollText className="w-3.5 h-3.5" />
              <span>程序运行日志</span>
            </button>
          </div>

          {drawerTab === 'deploy' ? (
            <>
              {activeProjectName && (
                <span className="text-xs text-slate-400 truncate max-w-[200px]">
                  {activeProjectName} <span className="font-mono text-slate-500">({activeRunId})</span>
                </span>
              )}
              <span
                className={`inline-flex items-center gap-1 px-2 py-0.5 text-[11px] font-medium rounded-full border ${getStatusStyles(activeStatus)}`}
              >
                {activeStatus === 'Running' && <Loader2 className="w-3 h-3 animate-spin" />}
                {activeStatus === 'Succeeded' && <CheckCircle2 className="w-3 h-3" />}
                {activeStatus === 'Warning' && <AlertTriangle className="w-3 h-3" />}
                {activeStatus === 'Failed' && <XCircle className="w-3 h-3" />}
                {getStatusLabel(activeStatus)}
              </span>
            </>
          ) : (
            <span className="hidden md:inline-flex items-center px-2 py-0.5 text-[11px] rounded-full bg-indigo-500/15 text-indigo-300 border border-indigo-500/30">
              Serilog 按天滚动 · 保留 {retentionDays} 天
            </span>
          )}
        </div>

        {/* Center / Stage Pills (Deploy tab) OR Source & Level Selectors (App Logs tab) */}
        {drawerTab === 'deploy' ? (
          <div className="hidden xl:flex items-center gap-1.5">
            {STAGES.map((st, idx) => {
              const isCurrent = currentStage === st.key && activeStatus === 'Running';
              const isDone = activeStatus === 'Succeeded' || (activeStageIndex > idx && activeStageIndex !== -1);
              return (
                <span
                  key={st.key}
                  className={`px-2 py-0.5 text-[11px] rounded border font-mono ${
                    isCurrent
                      ? 'border-sky-500/50 bg-sky-500/20 text-sky-300 animate-pulse'
                      : isDone
                      ? 'border-emerald-500/40 bg-emerald-500/15 text-emerald-300'
                      : 'border-slate-700 bg-slate-800/70 text-slate-500'
                  }`}
                >
                  {st.label}
                </span>
              );
            })}
          </div>
        ) : (
          <div className="flex flex-wrap items-center gap-2">
            <CustomSelect<string>
              size="sm"
              value={selectedSource}
              onChange={(val) => void handleSourceChange(val)}
              className="min-w-[190px]"
              menuMinWidth={240}
              options={[
                {
                  value: 'live',
                  label: '实时日志流 (当前)',
                  description: `缓冲最近 ${appEntries.length} 条`,
                  dotClass: 'bg-emerald-500',
                },
                ...appFiles.map((f) => ({
                  value: f.fileName,
                  label: f.fileName,
                  description: formatBytes(f.sizeBytes),
                  dotClass: 'bg-indigo-400',
                })),
              ]}
            />

            <CustomSelect<'ALL' | 'INF' | 'WRN' | 'ERR'>
              size="sm"
              value={appMinLevel}
              onChange={setAppMinLevel}
              className="w-28"
              options={[
                { value: 'ALL', label: '全部级别' },
                { value: 'INF', label: 'INF+', dotClass: 'bg-sky-400' },
                { value: 'WRN', label: 'WRN+', dotClass: 'bg-amber-400' },
                { value: 'ERR', label: 'ERR+', dotClass: 'bg-rose-500' },
              ]}
            />
          </div>
        )}

        {/* Right Controls */}
        <div className="flex items-center gap-2">
          {drawerTab === 'deploy' ? (
            <>
              {activeHostId && activeBoundUnit && (
                <button
                  type="button"
                  onClick={() => openJournal(activeHostId, activeBoundUnit)}
                  className="inline-flex items-center gap-1 px-2.5 py-1 text-xs font-medium rounded bg-indigo-600/90 hover:bg-indigo-500 text-white"
                >
                  <FileText className="w-3.5 h-3.5" />
                  查看 journalctl 日志
                </button>
              )}

              {activeStatus === 'Running' && activeRunId && (
                <button
                  type="button"
                  onClick={() => void deploymentsApi.cancel(activeRunId)}
                  className="inline-flex items-center gap-1 px-2.5 py-1 text-xs font-medium rounded bg-rose-600/80 hover:bg-rose-500 text-white"
                >
                  <Square className="w-3 h-3" />
                  取消
                </button>
              )}

              <div className="relative hidden sm:block">
                <Search className="w-3.5 h-3.5 text-slate-500 absolute left-2 top-1/2 -translate-y-1/2" />
                <input
                  type="text"
                  value={filterText}
                  onChange={(e) => setFilterText(e.target.value)}
                  placeholder="过滤日志..."
                  className="pl-7 pr-2 py-1 text-xs rounded bg-slate-950 border border-slate-700 text-slate-200 w-36 focus:outline-none focus:border-indigo-500"
                />
              </div>
            </>
          ) : (
            <>
              <div className="relative hidden sm:block">
                <Search className="w-3.5 h-3.5 text-slate-500 absolute left-2 top-1/2 -translate-y-1/2" />
                <input
                  type="text"
                  value={appFilterText}
                  onChange={(e) => setAppFilterText(e.target.value)}
                  placeholder="搜索运行日志..."
                  className="pl-7 pr-2 py-1 text-xs rounded bg-slate-950 border border-slate-700 text-slate-200 w-36 focus:outline-none focus:border-indigo-500"
                />
              </div>

              <button
                type="button"
                onClick={() => void loadAppLogs()}
                className="p-1.5 rounded text-slate-400 hover:text-slate-200 hover:bg-slate-800"
                title="刷新日志文件与缓冲"
              >
                <RefreshCw className={`w-3.5 h-3.5 ${appLoading ? 'animate-spin' : ''}`} />
              </button>

              <button
                type="button"
                onClick={() => void appLogsApi.openFolder()}
                className="inline-flex items-center gap-1 px-2 py-1 text-xs rounded border border-slate-700 text-slate-300 hover:bg-slate-800"
                title="打开本地日志文件夹"
              >
                <FolderOpen className="w-3.5 h-3.5" />
                日志目录
              </button>
            </>
          )}

          <button
            type="button"
            onClick={() => setAutoScroll((v) => !v)}
            className={`px-2 py-1 text-xs rounded border ${
              autoScroll ? 'border-indigo-500/50 text-indigo-300 bg-indigo-500/10' : 'border-slate-700 text-slate-400'
            }`}
          >
            {autoScroll ? <ChevronDown className="w-3.5 h-3.5 inline" /> : <ChevronUp className="w-3.5 h-3.5 inline" />} 滚屏
          </button>

          <button
            type="button"
            onClick={() => {
              const text =
                drawerTab === 'deploy'
                  ? logs.map((l) => `[${l.stage}][${l.level}] ${l.message}`).join('\n')
                  : displayedAppEntries
                      .map((l) => `${l.timestamp} [${l.level}] ${l.sourceContext ? `[${l.sourceContext}] ` : ''}${l.message}`)
                      .join('\n');
              void navigator.clipboard.writeText(text);
            }}
            className="p-1.5 rounded text-slate-400 hover:text-slate-200 hover:bg-slate-800"
            title="复制当前日志"
          >
            <Copy className="w-3.5 h-3.5" />
          </button>

          {(drawerTab === 'deploy' || selectedSource === 'live') && (
            <button
              type="button"
              onClick={() => {
                if (drawerTab === 'deploy') clearLogs();
                else setAppEntries([]);
              }}
              className="p-1.5 rounded text-slate-400 hover:text-slate-200 hover:bg-slate-800"
              title="清空显示"
            >
              <Trash2 className="w-3.5 h-3.5" />
            </button>
          )}

          <button
            type="button"
            onClick={() => setDrawerOpen(false)}
            className="p-1.5 rounded text-slate-400 hover:text-slate-200 hover:bg-slate-800"
            title="收起终端"
          >
            <X className="w-4 h-4" />
          </button>
        </div>
      </div>

      {/* Live SFTP transfer progress bar */}
      {drawerTab === 'deploy' && transferProgress && activeStatus === 'Running' && (
        <div className="px-4 py-1.5 bg-slate-900/60 border-b border-slate-800 flex items-center gap-3 text-xs">
          <span className="text-sky-400 font-mono">SFTP 传输中</span>
          <div className="flex-1 h-1.5 bg-slate-800 rounded-full overflow-hidden">
            <div
              className="h-full bg-indigo-500 transition-all duration-150"
              style={{ width: `${Math.min(100, transferProgress.percentage)}%` }}
            />
          </div>
          <span className="font-mono text-slate-300">
            {transferProgress.percentage.toFixed(1)}% ({formatBytes(transferProgress.uploadedBytes)} /{' '}
            {formatBytes(transferProgress.totalBytes)}) · {formatBytes(transferProgress.speedBytesPerSec)}/s
          </span>
        </div>
      )}

      {/* Error banner */}
      {drawerTab === 'deploy' && errorMessage && activeStatus !== 'Running' && (
        <div className="px-4 py-2 bg-rose-500/15 border-b border-rose-500/30 text-xs text-rose-300 flex items-center justify-between">
          <span>{errorMessage}</span>
          {activeHostId && activeBoundUnit && (
            <button
              type="button"
              onClick={() => openJournal(activeHostId, activeBoundUnit)}
              className="underline font-medium hover:text-white shrink-0 ml-3"
            >
              打开 {activeBoundUnit} journalctl 排查 →
            </button>
          )}
        </div>
      )}

      {/* Terminal Logs Body */}
      <div ref={logBoxRef} className="flex-1 overflow-y-auto px-4 py-2.5 font-mono text-xs leading-relaxed space-y-0.5">
        {drawerTab === 'deploy' ? (
          filteredDeployLogs.length === 0 ? (
            <div className="text-slate-500 py-8 text-center">暂无匹配部署日志记录</div>
          ) : (
            filteredDeployLogs.map((entry, idx) => {
              const levelClass =
                entry.level === 'Error'
                  ? 'text-rose-400'
                  : entry.level === 'Warn'
                  ? 'text-amber-300'
                  : entry.level === 'Command'
                  ? 'text-cyan-300'
                  : 'text-slate-200';
              return (
                <div key={idx} className={`${levelClass} whitespace-pre-wrap break-all`}>
                  {entry.timestamp && (
                    <span className="text-slate-500 mr-2">
                      [{new Date(entry.timestamp).toLocaleTimeString('zh-CN', { hour12: false })}]
                    </span>
                  )}
                  <span className="text-indigo-400 mr-2">[{entry.stage}]</span>
                  <span>{entry.message}</span>
                </div>
              );
            })
          )
        ) : appLoading && displayedAppEntries.length === 0 ? (
          <div className="text-slate-500 py-8 text-center">正在加载程序运行日志...</div>
        ) : displayedAppEntries.length === 0 ? (
          <div className="text-slate-500 py-8 text-center">暂无符合过滤条件的程序运行日志</div>
        ) : (
          displayedAppEntries.map((entry, idx) => (
            <div key={idx} className="whitespace-pre-wrap break-all py-0.5 flex items-start gap-2">
              {entry.timestamp && <span className="text-slate-500 shrink-0">{entry.timestamp}</span>}
              <span className={`px-1.5 py-0 rounded border text-[10px] shrink-0 ${getSerilogBadgeClass(entry.level)}`}>
                {entry.level}
              </span>
              {entry.sourceContext && (
                <span className="text-indigo-400/90 shrink-0">[{entry.sourceContext}]</span>
              )}
              <span className={getSerilogMessageClass(entry.level)}>{entry.message}</span>
            </div>
          ))
        )}
      </div>
    </div>
  );
}
