import { useCallback, useEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import {
  AlertTriangle,
  Check,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  Copy,
  Download,
  FileCode2,
  FileText,
  Folder,
  FolderOpen,
  Globe,
  History,
  Link2,
  Loader2,
  Pencil,
  Play,
  Plus,
  Power,
  PowerOff,
  RefreshCcw,
  RefreshCw,
  RotateCcw,
  RotateCw,
  Save,
  Search,
  Server,
  ShieldAlert,
  ShieldCheck,
  Square,
  Terminal,
  Trash2,
  Undo2,
  WrapText,
  X,
  XCircle,
} from 'lucide-react';
import { hostsApi, nginxApi } from '../api/client';
import type {
  NginxCommandResultDto,
  NginxConfigCategory,
  NginxConfigFileItemDto,
  NginxFileContentDto,
  SaveNginxFileResultDto,
} from '../api/types';
import { ConfirmModal } from '../components/ConfirmModal';
import { CustomSelect } from '../components/CustomSelect';
import { NginxCodeEditor } from '../components/NginxCodeEditor';
import { NginxBackupsModal } from '../components/nginx/NginxBackupsModal';
import { NginxCreateFileModal } from '../components/nginx/NginxCreateFileModal';
import { NginxFullDumpModal } from '../components/nginx/NginxFullDumpModal';
import { NginxLogsModal } from '../components/nginx/NginxLogsModal';
import { NginxRenameModal } from '../components/nginx/NginxRenameModal';
import { useAppStore } from '../stores/appStore';
import { formatBytes } from '../utils/format';

interface TreeNode {
  name: string;
  path: string;
  children: TreeNode[];
  file?: NginxConfigFileItemDto;
}

const CATEGORY_LABELS: Record<NginxConfigCategory, string> = {
  main: '主配置',
  site: '站点配置',
  snippet: '配置片段',
  params: '公共参数',
  other: '其他配置',
};

function getServiceStatusDotClass(activeState: string): string {
  switch (activeState) {
    case 'active':
      return 'bg-emerald-500 shadow-[0_0_8px_rgba(16,185,129,0.7)]';
    case 'activating':
    case 'reloading':
      return 'bg-sky-500 animate-pulse';
    case 'failed':
      return 'bg-rose-500 shadow-[0_0_8px_rgba(244,63,94,0.7)]';
    default:
      return 'bg-slate-400';
  }
}

function buildFileTree(files: NginxConfigFileItemDto[]): TreeNode[] {
  const root: TreeNode = { name: '', path: '', children: [] };

  for (const file of files) {
    const parts = file.relativePath.split('/');
    let current = root;
    for (let i = 0; i < parts.length; i++) {
      const part = parts[i];
      const isLast = i === parts.length - 1;
      const nodePath = parts.slice(0, i + 1).join('/');
      let child = current.children.find((c) => c.name === part && Boolean(c.file) === isLast);
      if (!child) {
        child = { name: part, path: nodePath, children: [], file: isLast ? file : undefined };
        current.children.push(child);
      }
      current = child;
    }
  }

  const sortNodes = (nodes: TreeNode[]) => {
    nodes.sort((a, b) => {
      const aIsDir = !a.file;
      const bIsDir = !b.file;
      if (aIsDir !== bIsDir) return aIsDir ? -1 : 1;
      return a.name.localeCompare(b.name);
    });
    for (const n of nodes) {
      if (n.children.length > 0) sortNodes(n.children);
    }
  };

  sortNodes(root.children);
  return root.children;
}

function resolveSymlinkRelativePath(
  file: NginxConfigFileItemDto,
  allFiles: NginxConfigFileItemDto[]
): string | null {
  if (!file.isSymlink || !file.symlinkTarget) return null;
  let target = file.symlinkTarget.replace(/\\/g, '/').trim();
  if (target.startsWith('/etc/nginx/')) {
    target = target.slice('/etc/nginx/'.length);
  } else if (!target.startsWith('/')) {
    const baseParts = file.directory ? file.directory.split('/') : [];
    for (const seg of target.split('/')) {
      if (!seg || seg === '.') continue;
      if (seg === '..') {
        baseParts.pop();
      } else {
        baseParts.push(seg);
      }
    }
    target = baseParts.join('/');
  } else {
    return null;
  }

  return allFiles.some((f) => f.relativePath === target && !f.isSymlink) ? target : null;
}

export function NginxPage() {
  const [searchParams, setSearchParams] = useSearchParams();
  const queryClient = useQueryClient();
  const { openJournal } = useAppStore();

  const hostsQuery = useQuery({ queryKey: ['hosts'], queryFn: hostsApi.list });
  const hosts = hostsQuery.data ?? [];

  const paramHostId = Number(searchParams.get('hostId'));
  const [selectedHostId, setSelectedHostId] = useState<number>(
    Number.isFinite(paramHostId) && paramHostId > 0 ? paramHostId : 0
  );

  useEffect(() => {
    if (selectedHostId === 0 && hosts.length > 0) {
      setSelectedHostId(hosts[0].id);
    }
  }, [hosts, selectedHostId]);

  const overviewQuery = useQuery({
    queryKey: ['nginx-overview', selectedHostId],
    queryFn: () => nginxApi.overview(selectedHostId),
    enabled: selectedHostId > 0,
    retry: false,
  });

  const overview = overviewQuery.data;

  // Navigation & Editor state
  const [navView, setNavView] = useState<'grouped' | 'tree'>('grouped');
  const [fileSearch, setFileSearch] = useState('');
  const [collapsedGroups, setCollapsedGroups] = useState<Record<string, boolean>>({});
  const [collapsedDirs, setCollapsedDirs] = useState<Record<string, boolean>>({});

  const [selectedPath, setSelectedPath] = useState<string | null>(null);
  const [fileMeta, setFileMeta] = useState<NginxFileContentDto | null>(null);
  const [loadedContent, setLoadedContent] = useState('');
  const [editorContent, setEditorContent] = useState('');
  const [loadingFile, setLoadingFile] = useState(false);
  const [fileLoadError, setFileLoadError] = useState<string | null>(null);

  const [validateBeforeApply, setValidateBeforeApply] = useState(true);
  const [saving, setSaving] = useState(false);
  const [saveFeedback, setSaveFeedback] = useState<SaveNginxFileResultDto | null>(null);
  const [errorLine, setErrorLine] = useState<number | null>(null);
  const [jumpTrigger, setJumpTrigger] = useState(0);
  const [wordWrap, setWordWrap] = useState<'on' | 'off'>('off');
  const [cursorPos, setCursorPos] = useState({ lineNumber: 1, column: 1 });

  // Page-level commands & errors
  const [busyAction, setBusyAction] = useState<string | null>(null);
  const [pageError, setPageError] = useState<string | null>(null);
  const [commandResult, setCommandResult] = useState<NginxCommandResultDto | null>(null);
  const [copiedText, setCopiedText] = useState<string | null>(null);

  // Modals & confirmations
  const [pendingSwitchPath, setPendingSwitchPath] = useState<string | null>(null);
  const [pendingServiceAction, setPendingServiceAction] = useState<'stop' | 'restart' | null>(null);
  const [createOpen, setCreateOpen] = useState(false);
  const [createDirPreset, setCreateDirPreset] = useState<'sites-available' | 'conf.d' | 'snippets' | 'custom'>(
    'sites-available'
  );
  const [renameOpen, setRenameOpen] = useState(false);
  const [deleteConfirmOpen, setDeleteConfirmOpen] = useState(false);
  const [backupsOpen, setBackupsOpen] = useState(false);
  const [logsOpen, setLogsOpen] = useState(false);
  const [dumpOpen, setDumpOpen] = useState(false);

  const isDirty = selectedPath !== null && editorContent !== loadedContent;

  const loadFile = useCallback(
    async (path: string) => {
      if (selectedHostId <= 0) return;
      setSelectedPath(path);
      setLoadingFile(true);
      setFileLoadError(null);
      setSaveFeedback(null);
      setErrorLine(null);
      setCursorPos({ lineNumber: 1, column: 1 });
      try {
        const res = await nginxApi.getFile(selectedHostId, path);
        setFileMeta(res);
        setLoadedContent(res.content);
        setEditorContent(res.content);
      } catch (err) {
        setFileMeta(null);
        setLoadedContent('');
        setEditorContent('');
        setFileLoadError(err instanceof Error ? err.message : '加载配置文件失败');
      } finally {
        setLoadingFile(false);
      }
    },
    [selectedHostId]
  );

  // Auto-select nginx.conf (or first editable file) when overview loads
  useEffect(() => {
    if (!overview?.installed || overview.files.length === 0) return;
    const exists = selectedPath && overview.files.some((f) => f.relativePath === selectedPath && !f.isSymlink);
    if (!exists) {
      const mainFile =
        overview.files.find((f) => f.relativePath === 'nginx.conf') ??
        overview.files.find((f) => !f.isSymlink) ??
        overview.files[0];
      if (mainFile) {
        void loadFile(mainFile.relativePath);
      }
    }
  }, [overview, selectedPath, loadFile]);

  const requestSelectFile = (item: NginxConfigFileItemDto) => {
    const resolved =
      item.isSymlink && overview ? resolveSymlinkRelativePath(item, overview.files) ?? item.relativePath : item.relativePath;
    if (resolved === selectedPath) return;
    if (isDirty) {
      setPendingSwitchPath(resolved);
      return;
    }
    void loadFile(resolved);
  };

  const applyOverviewUpdate = (updated?: NginxCommandResultDto['updatedOverview']) => {
    if (updated) {
      queryClient.setQueryData(['nginx-overview', selectedHostId], updated);
    } else {
      void queryClient.invalidateQueries({ queryKey: ['nginx-overview', selectedHostId] });
    }
  };

  const handleCopy = async (text: string) => {
    try {
      await navigator.clipboard.writeText(text);
      setCopiedText(text);
      setTimeout(() => setCopiedText((prev) => (prev === text ? null : prev)), 1800);
    } catch {
      // ignore
    }
  };

  const handleSave = useCallback(
    async (reloadAfterSave: boolean) => {
      if (!selectedPath || selectedHostId <= 0) return;

      // If user clicked "保存并重载" while content is unchanged, run test (optional) + reload directly
      if (!isDirty && reloadAfterSave) {
        setSaving(true);
        setPageError(null);
        setSaveFeedback(null);
        setErrorLine(null);
        try {
          if (validateBeforeApply) {
            const testRes = await nginxApi.testConfig(selectedHostId);
            applyOverviewUpdate(testRes.updatedOverview);
            if (!testRes.success) {
              setSaveFeedback({
                success: false,
                relativePath: selectedPath,
                rolledBack: false,
                validated: true,
                reloaded: false,
                output: testRes.output,
                message: 'nginx -t 语法校验未通过，已取消重载',
              });
              return;
            }
          }
          const reloadRes = await nginxApi.serviceAction(selectedHostId, { action: 'reload' });
          applyOverviewUpdate(reloadRes.updatedOverview);
          setSaveFeedback({
            success: reloadRes.success,
            relativePath: selectedPath,
            rolledBack: false,
            validated: validateBeforeApply,
            reloaded: reloadRes.success,
            output: reloadRes.output,
            message: reloadRes.success ? '配置校验通过，已平滑重载 Nginx' : `重载 Nginx 失败: ${reloadRes.output}`,
          });
        } catch (err) {
          setPageError(err instanceof Error ? err.message : '重载 Nginx 失败');
        } finally {
          setSaving(false);
        }
        return;
      }

      setSaving(true);
      setPageError(null);
      setSaveFeedback(null);
      setErrorLine(null);
      try {
        const res = await nginxApi.saveFile(selectedHostId, {
          relativePath: selectedPath,
          content: editorContent,
          validateBeforeApply,
          reloadAfterSave,
        });
        setSaveFeedback(res);

        if (res.success) {
          setLoadedContent(editorContent);
          setFileMeta((prev) =>
            prev
              ? {
                  ...prev,
                  backupCount: res.backupId ? Math.min(20, prev.backupCount + 1) : prev.backupCount,
                }
              : prev
          );
          void queryClient.invalidateQueries({ queryKey: ['nginx-overview', selectedHostId] });
        } else if (res.errorLine) {
          setErrorLine(res.errorLine);
          setJumpTrigger((n) => n + 1);
        } else if (!res.rolledBack) {
          // Saved & validated, only reload failed -> mark clean so editor matches disk
          setLoadedContent(editorContent);
          void queryClient.invalidateQueries({ queryKey: ['nginx-overview', selectedHostId] });
        }
      } catch (err) {
        setPageError(err instanceof Error ? err.message : '保存配置失败');
      } finally {
        setSaving(false);
      }
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [selectedPath, selectedHostId, isDirty, editorContent, validateBeforeApply]
  );

  const handleServiceAction = async (
    action: 'start' | 'stop' | 'restart' | 'reload' | 'enable' | 'disable',
    confirm = false
  ) => {
    setBusyAction(`svc:${action}`);
    setPageError(null);
    try {
      const res = await nginxApi.serviceAction(selectedHostId, { action, confirm });
      setCommandResult(res);
      applyOverviewUpdate(res.updatedOverview);
      setPendingServiceAction(null);
    } catch (err) {
      setPageError(err instanceof Error ? err.message : `执行 ${action} 失败`);
    } finally {
      setBusyAction(null);
    }
  };

  const handleTestConfig = async () => {
    setBusyAction('test');
    setPageError(null);
    try {
      const res = await nginxApi.testConfig(selectedHostId);
      setCommandResult(res);
      applyOverviewUpdate(res.updatedOverview);
    } catch (err) {
      setPageError(err instanceof Error ? err.message : '执行 nginx -t 失败');
    } finally {
      setBusyAction(null);
    }
  };

  const handleInstallNginx = async () => {
    setBusyAction('install');
    setPageError(null);
    try {
      const res = await nginxApi.install(selectedHostId);
      setCommandResult(res);
      applyOverviewUpdate(res.updatedOverview);
      if (!res.success) {
        setPageError('Nginx 安装命令返回非零退出码，请查看下方输出排查原因。');
      }
    } catch (err) {
      setPageError(err instanceof Error ? err.message : '一键安装 Nginx 失败');
    } finally {
      setBusyAction(null);
    }
  };

  const handleToggleSite = async (enabled: boolean) => {
    if (!selectedPath) return;
    setBusyAction('toggle-site');
    setPageError(null);
    setSaveFeedback(null);
    try {
      const res = await nginxApi.toggleSite(selectedHostId, {
        relativePath: selectedPath,
        enabled,
        validateBeforeApply: true,
        reloadAfterToggle: overview?.activeState === 'active',
      });
      setSaveFeedback(res);
      if (res.success) {
        setFileMeta((prev) => (prev ? { ...prev, isSiteEnabled: enabled } : prev));
        void queryClient.invalidateQueries({ queryKey: ['nginx-overview', selectedHostId] });
      }
    } catch (err) {
      setPageError(err instanceof Error ? err.message : '切换站点启用状态失败');
    } finally {
      setBusyAction(null);
    }
  };

  const handleDeleteConfirm = async () => {
    if (!selectedPath) return;
    setBusyAction('delete-file');
    setPageError(null);
    try {
      const res = await nginxApi.deleteFile(
        selectedHostId,
        selectedPath,
        selectedPath,
        validateBeforeApply,
        false
      );
      setDeleteConfirmOpen(false);
      if (!res.success) {
        setSaveFeedback(res);
        return;
      }
      setCommandResult({
        success: true,
        commandSummary: `delete /etc/nginx/${selectedPath}`,
        output: res.output || res.message,
      });
      setSelectedPath(null);
      setFileMeta(null);
      setLoadedContent('');
      setEditorContent('');
      await queryClient.invalidateQueries({ queryKey: ['nginx-overview', selectedHostId] });
    } catch (err) {
      setDeleteConfirmOpen(false);
      setPageError(err instanceof Error ? err.message : '删除配置文件失败');
    } finally {
      setBusyAction(null);
    }
  };

  // Filtered files for sidebar
  const filteredFiles = useMemo(() => {
    const files = overview?.files ?? [];
    const kw = fileSearch.trim().toLowerCase();
    if (!kw) return files;
    return files.filter(
      (f) =>
        f.relativePath.toLowerCase().includes(kw) ||
        f.name.toLowerCase().includes(kw) ||
        f.serverNames.some((s) => s.toLowerCase().includes(kw))
    );
  }, [overview?.files, fileSearch]);

  const groupedSections = useMemo(() => {
    const main = filteredFiles.filter((f) => f.category === 'main' && !f.isSymlink);
    const sites = filteredFiles.filter(
      (f) => f.category === 'site' && !(f.directory === 'sites-enabled' && f.isSymlink)
    );
    const snippets = filteredFiles.filter((f) => f.category === 'snippet' && !f.isSymlink);
    const params = filteredFiles.filter((f) => f.category === 'params' && !f.isSymlink);
    const other = filteredFiles.filter((f) => f.category === 'other' && !f.isSymlink);

    return [
      { key: 'main', title: '主配置 (nginx.conf)', items: main, createPreset: null },
      { key: 'site', title: '站点配置 (sites / conf.d)', items: sites, createPreset: 'sites-available' as const },
      { key: 'snippet', title: '配置片段 (snippets)', items: snippets, createPreset: 'snippets' as const },
      { key: 'params', title: '公共参数与类型', items: params, createPreset: 'custom' as const },
      { key: 'other', title: '其他自定义配置', items: other, createPreset: 'custom' as const },
    ];
  }, [filteredFiles]);

  const treeNodes = useMemo(() => buildFileTree(filteredFiles), [filteredFiles]);

  const activeFileItem = useMemo(
    () => (selectedPath ? overview?.files.find((f) => f.relativePath === selectedPath) ?? null : null),
    [overview?.files, selectedPath]
  );

  const installPreviewCmd = 'sudo apt update && sudo apt install -y nginx && sudo systemctl enable --now nginx';
  const isBootEnabled = overview?.unitFileState === 'enabled';

  const renderTreeNodes = (nodes: TreeNode[], depth = 0) =>
    nodes.map((node) => {
      if (!node.file) {
        const isCollapsed = Boolean(collapsedDirs[node.path]) && !fileSearch.trim();
        return (
          <div key={`dir:${node.path}`}>
            <button
              type="button"
              onClick={() => setCollapsedDirs((prev) => ({ ...prev, [node.path]: !prev[node.path] }))}
              style={{ paddingLeft: `${8 + depth * 12}px` }}
              className="w-full flex items-center gap-1.5 py-1.5 pr-2 text-xs font-medium text-slate-600 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800/60 rounded-md"
            >
              {isCollapsed ? (
                <ChevronRight className="w-3.5 h-3.5 text-slate-400 shrink-0" />
              ) : (
                <ChevronDown className="w-3.5 h-3.5 text-slate-400 shrink-0" />
              )}
              {isCollapsed ? (
                <Folder className="w-3.5 h-3.5 text-amber-500 shrink-0" />
              ) : (
                <FolderOpen className="w-3.5 h-3.5 text-amber-500 shrink-0" />
              )}
              <span className="truncate font-mono">{node.name}</span>
            </button>
            {!isCollapsed && <div>{renderTreeNodes(node.children, depth + 1)}</div>}
          </div>
        );
      }

      const f = node.file;
      const isSelected = selectedPath === f.relativePath;
      return (
        <button
          key={f.relativePath}
          type="button"
          onClick={() => requestSelectFile(f)}
          style={{ paddingLeft: `${22 + depth * 12}px` }}
          className={`w-full flex items-center justify-between gap-1.5 py-1.5 pr-2 text-xs rounded-md text-left transition-colors ${
            isSelected
              ? 'bg-indigo-500/15 text-indigo-700 dark:text-indigo-300 font-medium'
              : 'text-slate-700 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800/60'
          }`}
          title={f.isSymlink && f.symlinkTarget ? `软链接 -> ${f.symlinkTarget}` : f.fullPath}
        >
          <div className="flex items-center gap-1.5 min-w-0">
            {f.isSymlink ? (
              <Link2 className="w-3.5 h-3.5 text-sky-500 shrink-0" />
            ) : (
              <FileCode2 className="w-3.5 h-3.5 text-slate-400 shrink-0" />
            )}
            <span className="font-mono truncate">{f.name}</span>
          </div>
          {f.isSiteAvailable && (
            <span
              className={`w-2 h-2 rounded-full shrink-0 ${f.isSiteEnabled ? 'bg-emerald-500' : 'bg-slate-400'}`}
              title={f.isSiteEnabled ? '已启用' : '未启用'}
            />
          )}
        </button>
      );
    });

  return (
    <div className="space-y-4">
      {/* Page Header */}
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold tracking-tight">Nginx 服务与配置管理</h1>
          <p className="text-sm text-slate-500 dark:text-slate-400 mt-1">
            管理远端 Nginx 生命周期、站点配置、配置片段 (snippets) 与公共参数文件，内置语法高亮、校验与自动回滚
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <CustomSelect<number>
            value={selectedHostId}
            onChange={(id) => {
              setSelectedHostId(id);
              setSearchParams({ hostId: String(id) });
              setSelectedPath(null);
              setFileMeta(null);
              setLoadedContent('');
              setEditorContent('');
              setSaveFeedback(null);
              setErrorLine(null);
              setCommandResult(null);
              setPageError(null);
            }}
            placeholder="选择服务器"
            emptyText="暂无服务器"
            icon={<Server className="w-3.5 h-3.5" />}
            className="min-w-[220px]"
            menuMinWidth={260}
            options={hosts.map((h) => ({
              value: h.id,
              label: h.name,
              description: `${h.username}@${h.address}:${h.port}`,
              dotClass: h.lastProbe?.sshConnected ? 'bg-emerald-500' : 'bg-slate-400',
            }))}
          />

          <button
            type="button"
            disabled={selectedHostId <= 0 || overviewQuery.isFetching}
            onClick={() => void overviewQuery.refetch()}
            className="p-2 rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
            title="刷新 Nginx 状态与文件列表"
          >
            <RefreshCw className={`w-4 h-4 ${overviewQuery.isFetching ? 'animate-spin' : ''}`} />
          </button>
        </div>
      </div>

      {/* Errors */}
      {(pageError || overviewQuery.error) && (
        <div className="p-3.5 rounded-xl bg-rose-500/10 border border-rose-500/30 text-sm text-rose-500 flex items-center justify-between gap-3">
          <span className="whitespace-pre-wrap">
            {pageError || (overviewQuery.error instanceof Error ? overviewQuery.error.message : '探测远端 Nginx 状态失败')}
          </span>
          <button type="button" onClick={() => setPageError(null)} className="text-xs underline shrink-0">
            关闭
          </button>
        </div>
      )}

      {/* Main Content */}
      {selectedHostId <= 0 ? (
        <div className="rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 p-12 text-center text-sm text-slate-400">
          请先添加远端服务器后再管理 Nginx 服务与配置文件。
        </div>
      ) : overviewQuery.isLoading ? (
        <div className="rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 p-12 text-center text-sm text-slate-400 flex items-center justify-center gap-2">
          <Loader2 className="w-4 h-4 animate-spin" /> 正在连接远端服务器探测 Nginx 环境与配置文件...
        </div>
      ) : overview && !overview.installed ? (
        <div className="space-y-4">
          <div className="p-5 rounded-xl border border-amber-500/30 bg-amber-500/10 space-y-3">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="flex items-center gap-2 text-sm font-semibold text-amber-600 dark:text-amber-400">
                <AlertTriangle className="w-4 h-4" />
                <span>目标服务器尚未安装 Nginx</span>
              </div>

              <button
                type="button"
                disabled={Boolean(busyAction) || !overview.hasApt}
                onClick={() => void handleInstallNginx()}
                className="inline-flex items-center gap-1.5 px-4 py-2 text-xs font-semibold rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50"
              >
                {busyAction === 'install' ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Download className="w-3.5 h-3.5" />}
                {busyAction === 'install' ? '正在安装 Nginx...' : '一键安装 Nginx (APT)'}
              </button>
            </div>

            <div className="flex items-center justify-between gap-2 px-3 py-2 rounded-lg bg-slate-950 text-slate-100 font-mono text-xs border border-slate-800">
              <span className="truncate">{installPreviewCmd}</span>
              <button
                type="button"
                onClick={() => void handleCopy(installPreviewCmd)}
                className="inline-flex items-center gap-1 px-2 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 shrink-0"
              >
                {copiedText === installPreviewCmd ? (
                  <>
                    <Check className="w-3 h-3 text-emerald-400" /> 已复制
                  </>
                ) : (
                  <>
                    <Copy className="w-3 h-3" /> 复制
                  </>
                )}
              </button>
            </div>
          </div>

          {commandResult && (
            <div className="rounded-xl border border-slate-700 bg-slate-950 text-slate-100 overflow-hidden shadow-lg">
              <div className="px-4 py-2 bg-slate-900 border-b border-slate-800 flex items-center justify-between">
                <div className="flex items-center gap-2 text-xs font-mono text-slate-300">
                  {commandResult.success ? (
                    <CheckCircle2 className="w-4 h-4 text-emerald-400" />
                  ) : (
                    <XCircle className="w-4 h-4 text-rose-400" />
                  )}
                  <span>$ {commandResult.commandSummary}</span>
                </div>
                <button
                  type="button"
                  onClick={() => setCommandResult(null)}
                  className="p-1 rounded text-slate-400 hover:text-slate-200"
                >
                  <X className="w-3.5 h-3.5" />
                </button>
              </div>
              <pre className="p-4 text-xs font-mono whitespace-pre-wrap max-h-60 overflow-y-auto text-slate-200">
                {commandResult.output}
              </pre>
            </div>
          )}
        </div>
      ) : overview ? (
        <>
          {/* Service Status & Operations Bar */}
          <div className="p-3.5 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 flex flex-wrap items-center justify-between gap-3">
            <div className="flex flex-wrap items-center gap-3 text-xs">
              <div className="flex items-center gap-2">
                <span className={`w-2.5 h-2.5 rounded-full ${getServiceStatusDotClass(overview.activeState)}`} />
                <span className="font-semibold text-sm text-slate-900 dark:text-slate-100">
                  {overview.activeState === 'active'
                    ? '运行中'
                    : overview.activeState === 'failed'
                    ? '运行异常'
                    : '未运行'}
                </span>
                <span className="font-mono text-slate-400">
                  ({overview.activeState}/{overview.subState})
                </span>
              </div>

              {overview.version && (
                <span className="px-2 py-0.5 rounded-md bg-slate-100 dark:bg-slate-800 font-mono text-slate-600 dark:text-slate-300">
                  {overview.version.replace(/^nginx version:\s*/i, '')}
                </span>
              )}

              <span className="text-slate-500 font-mono">
                {overview.mainPid ? `PID ${overview.mainPid}` : 'PID -'} · {overview.workerCount} workers
              </span>

              <span
                className={`px-2 py-0.5 rounded-full border text-[11px] font-medium ${
                  isBootEnabled
                    ? 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border-emerald-500/30'
                    : 'bg-slate-500/10 text-slate-500 border-slate-500/30'
                }`}
              >
                {isBootEnabled ? '开机自启' : `自启: ${overview.unitFileState}`}
              </span>

              {overview.configValid !== null && overview.configValid !== undefined && (
                <span
                  className={`inline-flex items-center gap-1 px-2 py-0.5 rounded-full border text-[11px] font-medium ${
                    overview.configValid
                      ? 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border-emerald-500/30'
                      : 'bg-rose-500/10 text-rose-500 border-rose-500/30'
                  }`}
                  title={overview.configTestOutput ?? ''}
                >
                  {overview.configValid ? <ShieldCheck className="w-3 h-3" /> : <ShieldAlert className="w-3 h-3" />}
                  {overview.configValid ? 'nginx -t 正常' : 'nginx -t 异常'}
                </span>
              )}
            </div>

            <div className="flex flex-wrap items-center gap-1.5">
              {overview.activeState !== 'active' ? (
                <button
                  type="button"
                  disabled={Boolean(busyAction)}
                  onClick={() => void handleServiceAction('start')}
                  className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg bg-emerald-600 text-white hover:bg-emerald-500 disabled:opacity-40"
                >
                  <Play className="w-3.5 h-3.5" /> 启动
                </button>
              ) : (
                <>
                  <button
                    type="button"
                    disabled={Boolean(busyAction)}
                    onClick={() => setPendingServiceAction('stop')}
                    className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-rose-500/40 bg-rose-500/10 text-rose-600 dark:text-rose-400 hover:bg-rose-500/20 disabled:opacity-40"
                  >
                    <Square className="w-3.5 h-3.5" /> 停止
                  </button>
                  <button
                    type="button"
                    disabled={Boolean(busyAction)}
                    onClick={() => setPendingServiceAction('restart')}
                    className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-amber-500/40 bg-amber-500/10 text-amber-600 dark:text-amber-400 hover:bg-amber-500/20 disabled:opacity-40"
                  >
                    <RotateCw className="w-3.5 h-3.5" /> 重启
                  </button>
                  <button
                    type="button"
                    disabled={Boolean(busyAction)}
                    onClick={() => void handleServiceAction('reload')}
                    className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-sky-500/40 bg-sky-500/10 text-sky-600 dark:text-sky-400 hover:bg-sky-500/20 disabled:opacity-40"
                    title="平滑重载配置不中断现有连接 (systemctl reload nginx)"
                  >
                    <RefreshCcw className={`w-3.5 h-3.5 ${busyAction === 'svc:reload' ? 'animate-spin' : ''}`} />
                    平滑重载
                  </button>
                </>
              )}

              <button
                type="button"
                disabled={Boolean(busyAction)}
                onClick={() => void handleServiceAction(isBootEnabled ? 'disable' : 'enable')}
                className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
                title={isBootEnabled ? '取消开机自启' : '设为开机自启'}
              >
                {isBootEnabled ? <Power className="w-3.5 h-3.5 text-indigo-500" /> : <PowerOff className="w-3.5 h-3.5 text-slate-400" />}
                {isBootEnabled ? '自启中' : '开启自启'}
              </button>

              <div className="h-5 w-px bg-slate-200 dark:bg-slate-700 mx-0.5 hidden sm:block" />

              <button
                type="button"
                disabled={Boolean(busyAction)}
                onClick={() => void handleTestConfig()}
                className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
              >
                {busyAction === 'test' ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <ShieldCheck className="w-3.5 h-3.5 text-emerald-500" />}
                测试 (nginx -t)
              </button>

              <button
                type="button"
                onClick={() => setDumpOpen(true)}
                className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                <FileCode2 className="w-3.5 h-3.5 text-indigo-500" />
                总配置 (nginx -T)
              </button>

              <button
                type="button"
                onClick={() => setLogsOpen(true)}
                className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                <FileText className="w-3.5 h-3.5 text-amber-500" />
                Nginx 日志
              </button>

              <button
                type="button"
                onClick={() => openJournal(selectedHostId, 'nginx.service')}
                className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                <Terminal className="w-3.5 h-3.5" />
                journalctl
              </button>
            </div>
          </div>

          {/* Collapsible Command Output */}
          {commandResult && (
            <div className="rounded-xl border border-slate-700 bg-slate-950 text-slate-100 overflow-hidden shadow-sm">
              <div className="px-4 py-2 bg-slate-900 border-b border-slate-800 flex items-center justify-between gap-2">
                <div className="flex items-center gap-2 min-w-0">
                  {commandResult.success ? (
                    <CheckCircle2 className="w-4 h-4 text-emerald-400 shrink-0" />
                  ) : (
                    <XCircle className="w-4 h-4 text-rose-400 shrink-0" />
                  )}
                  <span className="text-xs font-mono text-slate-300 truncate">$ {commandResult.commandSummary}</span>
                </div>
                <button
                  type="button"
                  onClick={() => setCommandResult(null)}
                  className="p-1 rounded text-slate-400 hover:text-slate-200 hover:bg-slate-800"
                >
                  <X className="w-3.5 h-3.5" />
                </button>
              </div>
              <pre className="px-4 py-3 text-xs font-mono whitespace-pre-wrap max-h-44 overflow-y-auto text-slate-200">
                {commandResult.output}
              </pre>
            </div>
          )}

          {/* Split-pane Workbench */}
          <div className="flex flex-col lg:flex-row gap-4 min-h-[600px] lg:h-[calc(100vh-290px)]">
            {/* Left Sidebar: Config Files Navigator */}
            <div className="w-full lg:w-72 xl:w-80 shrink-0 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 flex flex-col overflow-hidden max-h-[360px] lg:max-h-none">
              <div className="p-3 border-b border-slate-200 dark:border-slate-800 space-y-2.5 shrink-0">
                <div className="flex items-center justify-between gap-2">
                  <div className="flex rounded-lg border border-slate-200 dark:border-slate-700 p-0.5 bg-slate-100 dark:bg-slate-950 text-xs">
                    <button
                      type="button"
                      onClick={() => setNavView('grouped')}
                      className={`px-2.5 py-1 rounded-md font-medium transition-colors ${
                        navView === 'grouped'
                          ? 'bg-white dark:bg-slate-800 text-indigo-600 dark:text-indigo-400 shadow-xs'
                          : 'text-slate-500'
                      }`}
                    >
                      用途分组
                    </button>
                    <button
                      type="button"
                      onClick={() => setNavView('tree')}
                      className={`px-2.5 py-1 rounded-md font-medium transition-colors ${
                        navView === 'tree'
                          ? 'bg-white dark:bg-slate-800 text-indigo-600 dark:text-indigo-400 shadow-xs'
                          : 'text-slate-500'
                      }`}
                    >
                      目录树
                    </button>
                  </div>

                  <button
                    type="button"
                    onClick={() => {
                      setCreateDirPreset('sites-available');
                      setCreateOpen(true);
                    }}
                    className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
                  >
                    <Plus className="w-3.5 h-3.5" />
                    新建
                  </button>
                </div>

                <div className="relative">
                  <Search className="w-3.5 h-3.5 text-slate-400 absolute left-2.5 top-1/2 -translate-y-1/2" />
                  <input
                    type="text"
                    value={fileSearch}
                    onChange={(e) => setFileSearch(e.target.value)}
                    placeholder="过滤文件名、路径或域名..."
                    className="w-full pl-8 pr-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 focus:outline-none focus:border-indigo-500"
                  />
                </div>
              </div>

              <div className="flex-1 overflow-y-auto p-2 space-y-2">
                {filteredFiles.length === 0 ? (
                  <div className="py-8 text-center text-xs text-slate-400">未找到匹配的配置文件</div>
                ) : navView === 'grouped' ? (
                  groupedSections.map((group) => {
                    if (group.items.length === 0 && fileSearch.trim()) return null;
                    const isCollapsed = Boolean(collapsedGroups[group.key]) && !fileSearch.trim();
                    return (
                      <div key={group.key} className="space-y-0.5">
                        <div className="flex items-center justify-between px-1.5 py-1">
                          <button
                            type="button"
                            onClick={() =>
                              setCollapsedGroups((prev) => ({ ...prev, [group.key]: !prev[group.key] }))
                            }
                            className="flex items-center gap-1 text-[11px] font-semibold uppercase tracking-wider text-slate-500 hover:text-slate-800 dark:hover:text-slate-200"
                          >
                            {isCollapsed ? (
                              <ChevronRight className="w-3 h-3" />
                            ) : (
                              <ChevronDown className="w-3 h-3" />
                            )}
                            <span>{group.title}</span>
                            <span className="text-[10px] font-mono text-slate-400">({group.items.length})</span>
                          </button>
                          {group.createPreset && (
                            <button
                              type="button"
                              onClick={() => {
                                setCreateDirPreset(group.createPreset!);
                                setCreateOpen(true);
                              }}
                              className="p-0.5 rounded text-slate-400 hover:text-indigo-500 hover:bg-indigo-500/10"
                              title={`在 ${group.title} 下新建`}
                            >
                              <Plus className="w-3.5 h-3.5" />
                            </button>
                          )}
                        </div>

                        {!isCollapsed &&
                          (group.items.length === 0 ? (
                            <div className="px-3 py-1.5 text-[11px] text-slate-400">暂无文件</div>
                          ) : (
                            group.items.map((f) => {
                              const isSelected = selectedPath === f.relativePath;
                              return (
                                <button
                                  key={f.relativePath}
                                  type="button"
                                  onClick={() => requestSelectFile(f)}
                                  className={`w-full px-2.5 py-1.5 rounded-lg text-left transition-colors ${
                                    isSelected
                                      ? 'bg-indigo-500/15 text-indigo-700 dark:text-indigo-300'
                                      : 'text-slate-700 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800/60'
                                  }`}
                                  title={f.fullPath}
                                >
                                  <div className="flex items-center justify-between gap-2">
                                    <div className="flex items-center gap-1.5 min-w-0">
                                      <FileCode2 className="w-3.5 h-3.5 shrink-0 opacity-75" />
                                      <span className="text-xs font-mono font-medium truncate">
                                        {group.key === 'other' ? f.relativePath : f.name}
                                      </span>
                                    </div>
                                    <div className="flex items-center gap-1 shrink-0">
                                      {f.isSiteAvailable && (
                                        <span
                                          className={`w-2 h-2 rounded-full ${
                                            f.isSiteEnabled ? 'bg-emerald-500' : 'bg-slate-400'
                                          }`}
                                          title={f.isSiteEnabled ? '已启用 (sites-enabled)' : '未启用'}
                                        />
                                      )}
                                      {f.directory === 'conf.d' && (
                                        <span className="text-[10px] px-1 rounded bg-slate-200/70 dark:bg-slate-800 text-slate-500 font-mono">
                                          conf.d
                                        </span>
                                      )}
                                    </div>
                                  </div>
                                  {f.serverNames.length > 0 && (
                                    <div className="mt-0.5 pl-5 text-[11px] font-mono text-slate-400 truncate">
                                      {f.serverNames.join(', ')}
                                    </div>
                                  )}
                                </button>
                              );
                            })
                          ))}
                      </div>
                    );
                  })
                ) : (
                  <div className="space-y-0.5">{renderTreeNodes(treeNodes)}</div>
                )}
              </div>
            </div>

            {/* Right Workbench: Monaco Editor + Toolbar */}
            <div className="flex-1 min-w-0 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 flex flex-col overflow-hidden">
              {!selectedPath ? (
                <div className="flex-1 flex flex-col items-center justify-center p-8 text-center text-slate-400 space-y-2">
                  <Globe className="w-8 h-8 opacity-40" />
                  <div className="text-sm">请在左侧选择 Nginx 配置文件、配置片段或公共参数文件进行编辑</div>
                </div>
              ) : (
                <>
                  {/* File Header Toolbar */}
                  <div className="px-4 py-2.5 border-b border-slate-200 dark:border-slate-800 bg-slate-50/70 dark:bg-slate-950/40 flex flex-wrap items-center justify-between gap-2 shrink-0">
                    <div className="flex flex-wrap items-center gap-2 min-w-0">
                      <span className="font-mono text-xs font-semibold text-slate-800 dark:text-slate-100 truncate">
                        /etc/nginx/{selectedPath}
                      </span>
                      {activeFileItem && (
                        <span className="px-1.5 py-0.5 text-[10px] font-medium rounded bg-indigo-500/10 text-indigo-600 dark:text-indigo-400 border border-indigo-500/20">
                          {CATEGORY_LABELS[activeFileItem.category]}
                        </span>
                      )}
                      {isDirty && (
                        <span className="inline-flex items-center gap-1 px-1.5 py-0.5 text-[10px] font-medium rounded bg-amber-500/15 text-amber-600 dark:text-amber-400">
                          <span className="w-1.5 h-1.5 rounded-full bg-amber-500" />
                          未保存
                        </span>
                      )}
                      {fileMeta?.isProtected && (
                        <span
                          className="inline-flex items-center gap-1 px-1.5 py-0.5 text-[10px] rounded bg-slate-200 dark:bg-slate-800 text-slate-500"
                          title="核心系统配置文件允许编辑和备份恢复，但禁止重命名或删除"
                        >
                          核心文件
                        </span>
                      )}
                      {fileMeta && (
                        <span className="text-[11px] font-mono text-slate-400 hidden sm:inline">
                          {formatBytes(fileMeta.sizeBytes)}
                        </span>
                      )}
                    </div>

                    <div className="flex flex-wrap items-center gap-1.5 shrink-0">
                      {fileMeta?.isSiteAvailable && (
                        <button
                          type="button"
                          disabled={Boolean(busyAction) || loadingFile}
                          onClick={() => void handleToggleSite(!fileMeta.isSiteEnabled)}
                          className={`inline-flex items-center gap-1.5 px-2.5 py-1 text-xs font-medium rounded-lg border transition-colors disabled:opacity-40 ${
                            fileMeta.isSiteEnabled
                              ? 'border-emerald-500/40 bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 hover:bg-emerald-500/20'
                              : 'border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900 text-slate-600 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800'
                          }`}
                          title={
                            fileMeta.isSiteEnabled
                              ? '当前已创建 sites-enabled 软链接，点击停用该站点'
                              : '点击创建 sites-enabled 软链接启用该站点'
                          }
                        >
                          <span
                            className={`w-2 h-2 rounded-full ${
                              fileMeta.isSiteEnabled ? 'bg-emerald-500' : 'bg-slate-400'
                            }`}
                          />
                          {fileMeta.isSiteEnabled ? '已启用 (点击停用)' : '已停用 (点击启用)'}
                        </button>
                      )}

                      <button
                        type="button"
                        onClick={() => setWordWrap((prev) => (prev === 'on' ? 'off' : 'on'))}
                        className={`inline-flex items-center gap-1 px-2 py-1 text-xs rounded-lg border transition-colors ${
                          wordWrap === 'on'
                            ? 'border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400'
                            : 'border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800'
                        }`}
                        title="切换自动换行"
                      >
                        <WrapText className="w-3.5 h-3.5" />
                        换行
                      </button>

                      <button
                        type="button"
                        disabled={Boolean(fileMeta?.isProtected) || loadingFile}
                        onClick={() => setRenameOpen(true)}
                        title={fileMeta?.isProtected ? '核心文件禁止重命名' : '重命名或移动文件'}
                        className="inline-flex items-center gap-1 px-2 py-1 text-xs rounded-lg border border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40 disabled:cursor-not-allowed"
                      >
                        <Pencil className="w-3.5 h-3.5" />
                        重命名
                      </button>

                      <button
                        type="button"
                        disabled={loadingFile}
                        onClick={() => setBackupsOpen(true)}
                        className="inline-flex items-center gap-1 px-2 py-1 text-xs rounded-lg border border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
                        title="查看远端历史备份并一键恢复"
                      >
                        <History className="w-3.5 h-3.5" />
                        备份 ({fileMeta?.backupCount ?? 0})
                      </button>

                      <button
                        type="button"
                        disabled={Boolean(fileMeta?.isProtected) || loadingFile || Boolean(busyAction)}
                        onClick={() => setDeleteConfirmOpen(true)}
                        title={fileMeta?.isProtected ? '核心文件禁止删除' : '删除配置文件（删除前自动备份）'}
                        className="inline-flex items-center gap-1 px-2 py-1 text-xs rounded-lg border border-rose-500/30 bg-rose-500/10 text-rose-600 dark:text-rose-400 hover:bg-rose-500/20 disabled:opacity-40 disabled:cursor-not-allowed"
                      >
                        <Trash2 className="w-3.5 h-3.5" />
                        删除
                      </button>
                    </div>
                  </div>

                  {/* File Load Error or Save Feedback */}
                  {fileLoadError && (
                    <div className="mx-4 mt-3 p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500">
                      {fileLoadError}
                    </div>
                  )}

                  {saveFeedback && (
                    <div
                      className={`mx-4 mt-3 p-3 rounded-lg border text-xs space-y-1.5 shrink-0 ${
                        saveFeedback.success
                          ? 'bg-emerald-500/10 border-emerald-500/30 text-emerald-700 dark:text-emerald-300'
                          : 'bg-rose-500/10 border-rose-500/30 text-rose-600 dark:text-rose-400'
                      }`}
                    >
                      <div className="flex flex-wrap items-center justify-between gap-2">
                        <div className="flex items-center gap-2 font-medium">
                          {saveFeedback.success ? (
                            <CheckCircle2 className="w-4 h-4 shrink-0" />
                          ) : (
                            <XCircle className="w-4 h-4 shrink-0" />
                          )}
                          <span>{saveFeedback.message}</span>
                          {saveFeedback.rolledBack && (
                            <span className="px-1.5 py-0.5 text-[10px] rounded bg-amber-500/20 text-amber-600 dark:text-amber-300 border border-amber-500/30">
                              已自动回滚原文件
                            </span>
                          )}
                        </div>
                        <div className="flex items-center gap-2">
                          {saveFeedback.errorLine && (
                            <button
                              type="button"
                              onClick={() => {
                                setErrorLine(saveFeedback.errorLine ?? null);
                                setJumpTrigger((n) => n + 1);
                              }}
                              className="px-2 py-0.5 text-[11px] font-medium rounded bg-rose-500 text-white hover:bg-rose-400"
                            >
                              定位到第 {saveFeedback.errorLine} 行
                            </button>
                          )}
                          <button
                            type="button"
                            onClick={() => setSaveFeedback(null)}
                            className="p-0.5 rounded hover:bg-black/10 dark:hover:bg-white/10"
                          >
                            <X className="w-3.5 h-3.5" />
                          </button>
                        </div>
                      </div>
                      {!saveFeedback.success && saveFeedback.output && (
                        <pre className="p-2.5 rounded bg-slate-950 text-slate-200 font-mono text-[11px] whitespace-pre-wrap max-h-28 overflow-y-auto">
                          {saveFeedback.output}
                        </pre>
                      )}
                    </div>
                  )}

                  {/* Monaco Editor */}
                  <div className="flex-1 min-h-0 bg-white dark:bg-[#0b1120]">
                    {loadingFile ? (
                      <div className="h-full flex items-center justify-center text-sm text-slate-400 gap-2">
                        <Loader2 className="w-4 h-4 animate-spin" /> 正在读取 /etc/nginx/{selectedPath}...
                      </div>
                    ) : (
                      <NginxCodeEditor
                        value={editorContent}
                        onChange={(val) => {
                          setEditorContent(val);
                          if (errorLine !== null) setErrorLine(null);
                        }}
                        onSave={() => {
                          if (!saving && isDirty) {
                            void handleSave(false);
                          }
                        }}
                        onCursorChange={setCursorPos}
                        wordWrap={wordWrap}
                        errorLine={errorLine}
                        jumpTrigger={jumpTrigger}
                      />
                    )}
                  </div>

                  {/* Editor Footer Bar */}
                  <div className="px-4 py-2.5 border-t border-slate-200 dark:border-slate-800 bg-slate-50/70 dark:bg-slate-950/40 flex flex-wrap items-center justify-between gap-3 shrink-0">
                    <div className="flex flex-wrap items-center gap-3 text-xs">
                      <label className="inline-flex items-center gap-1.5 text-slate-600 dark:text-slate-300 cursor-pointer select-none">
                        <input
                          type="checkbox"
                          checked={validateBeforeApply}
                          onChange={(e) => setValidateBeforeApply(e.target.checked)}
                          className="rounded border-slate-300 text-indigo-600"
                        />
                        <span>保存后自动执行 nginx -t 校验（失败自动回滚）</span>
                      </label>
                      {!validateBeforeApply && (
                        <span className="text-[11px] text-amber-500">
                          仅保存不校验，适用于跨文件分步修改
                        </span>
                      )}
                      <span className="hidden md:inline text-[11px] font-mono text-slate-400">
                        Ln {cursorPos.lineNumber}, Col {cursorPos.column} · Ctrl+S 保存
                      </span>
                    </div>

                    <div className="flex flex-wrap items-center gap-2">
                      <button
                        type="button"
                        disabled={!isDirty || saving}
                        onClick={() => {
                          setEditorContent(loadedContent);
                          setErrorLine(null);
                          setSaveFeedback(null);
                        }}
                        className="inline-flex items-center gap-1 px-3 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
                      >
                        <Undo2 className="w-3.5 h-3.5" />
                        放弃修改
                      </button>

                      <button
                        type="button"
                        disabled={Boolean(busyAction) || saving}
                        onClick={() => void handleTestConfig()}
                        className="inline-flex items-center gap-1 px-3 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
                      >
                        <ShieldCheck className="w-3.5 h-3.5 text-emerald-500" />
                        测试 (nginx -t)
                      </button>

                      <button
                        type="button"
                        disabled={!isDirty || saving || loadingFile}
                        onClick={() => void handleSave(false)}
                        className="inline-flex items-center gap-1.5 px-3.5 py-1.5 text-xs font-medium rounded-lg border border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400 hover:bg-indigo-500/20 disabled:opacity-40"
                      >
                        {saving ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Save className="w-3.5 h-3.5" />}
                        保存 (Ctrl+S)
                      </button>

                      <button
                        type="button"
                        disabled={saving || loadingFile}
                        onClick={() => void handleSave(true)}
                        className="inline-flex items-center gap-1.5 px-3.5 py-1.5 text-xs font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-40"
                      >
                        {saving ? (
                          <Loader2 className="w-3.5 h-3.5 animate-spin" />
                        ) : (
                          <RotateCcw className="w-3.5 h-3.5" />
                        )}
                        保存并重载 (Reload)
                      </button>
                    </div>
                  </div>
                </>
              )}
            </div>
          </div>
        </>
      ) : null}

      {/* Modals */}
      {selectedHostId > 0 && (
        <>
          <NginxCreateFileModal
            open={createOpen}
            hostId={selectedHostId}
            initialDirPreset={createDirPreset}
            onClose={() => setCreateOpen(false)}
            onCreated={(newRelPath, res) => {
              void queryClient.invalidateQueries({ queryKey: ['nginx-overview', selectedHostId] });
              void loadFile(newRelPath).then(() => setSaveFeedback(res));
            }}
          />

          <NginxRenameModal
            open={renameOpen}
            hostId={selectedHostId}
            oldRelativePath={selectedPath}
            onClose={() => setRenameOpen(false)}
            onRenamed={(newPath, res) => {
              void queryClient.invalidateQueries({ queryKey: ['nginx-overview', selectedHostId] });
              void loadFile(newPath).then(() => setSaveFeedback(res));
            }}
          />

          <NginxBackupsModal
            open={backupsOpen}
            hostId={selectedHostId}
            relativePath={selectedPath}
            onClose={() => setBackupsOpen(false)}
            onRestored={(res) => {
              void queryClient.invalidateQueries({ queryKey: ['nginx-overview', selectedHostId] });
              if (selectedPath) {
                void loadFile(selectedPath).then(() => setSaveFeedback(res));
              }
            }}
          />

          <NginxLogsModal
            open={logsOpen}
            hostId={selectedHostId}
            logFiles={overview?.logFiles ?? []}
            onClose={() => setLogsOpen(false)}
            onOpenJournal={() => openJournal(selectedHostId, 'nginx.service')}
          />

          <NginxFullDumpModal
            open={dumpOpen}
            hostId={selectedHostId}
            onClose={() => setDumpOpen(false)}
          />
        </>
      )}

      {/* Unsaved changes confirm modal */}
      <ConfirmModal
        open={Boolean(pendingSwitchPath)}
        title="当前文件有未保存的修改"
        description={`配置文件 [${selectedPath ?? ''}] 存在尚未保存的编辑内容。切换到 [${pendingSwitchPath ?? ''}] 将丢失未保存的修改，确定继续吗？`}
        confirmLabel="放弃修改并切换"
        danger
        onCancel={() => setPendingSwitchPath(null)}
        onConfirm={() => {
          const target = pendingSwitchPath;
          setPendingSwitchPath(null);
          if (target) void loadFile(target);
        }}
      />

      {/* Stop / Restart Nginx confirm modal */}
      <ConfirmModal
        open={Boolean(pendingServiceAction)}
        title={`确认${pendingServiceAction === 'stop' ? '停止' : '重启'} Nginx 服务`}
        description={
          pendingServiceAction === 'stop'
            ? '停止 Nginx 将导致服务器上所有依赖 Nginx 的网站和反代服务中断访问，确定要执行 systemctl stop nginx 吗？（若仅需应用配置变更，建议使用“平滑重载”。）'
            : '重启 Nginx 将短暂中断现有连接并重新启动进程，确定要执行 systemctl restart nginx 吗？'
        }
        confirmLabel={pendingServiceAction === 'stop' ? '确认停止 Nginx' : '确认重启 Nginx'}
        danger={pendingServiceAction === 'stop'}
        loading={Boolean(busyAction?.startsWith('svc:'))}
        onCancel={() => setPendingServiceAction(null)}
        onConfirm={() => {
          if (pendingServiceAction) {
            void handleServiceAction(pendingServiceAction, true);
          }
        }}
      />

      {/* Delete Nginx config file confirm modal */}
      <ConfirmModal
        open={deleteConfirmOpen}
        title={`确认删除配置文件 [${selectedPath ?? ''}]`}
        description={`确定要永久删除远端 Nginx 配置文件 [/etc/nginx/${selectedPath ?? ''}] 吗？\n\n删除前系统会自动创建一份备份至 /var/backups/deployops-nginx；若为 sites-available 下的站点将同步移除 sites-enabled 软链接，并执行 nginx -t 校验（若其他配置仍在 include 该文件导致校验失败，将自动恢复原文件）。`}
        confirmLabel="确认删除"
        danger
        requireTypedText={selectedPath ?? undefined}
        loading={busyAction === 'delete-file'}
        onCancel={() => {
          if (busyAction !== 'delete-file') setDeleteConfirmOpen(false);
        }}
        onConfirm={() => void handleDeleteConfirm()}
      />
    </div>
  );
}
