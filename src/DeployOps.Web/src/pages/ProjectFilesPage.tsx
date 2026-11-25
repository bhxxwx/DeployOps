import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link, useParams } from 'react-router-dom';
import {
  Archive,
  ArrowLeft,
  Check,
  ChevronDown,
  ChevronRight,
  Download,
  File,
  FileCode2,
  FilePlus,
  Folder,
  FolderOpen,
  FolderPlus,
  Loader2,
  Pencil,
  RefreshCw,
  RotateCw,
  Save,
  Search,
  ShieldAlert,
  ShieldCheck,
  Trash2,
  Upload,
  WrapText,
  X,
} from 'lucide-react';
import { ApiError, projectFilesApi, projectsApi } from '../api/client';
import type { ProjectFileContentDto, ProjectFileEntryDto } from '../api/types';
import { ConfirmModal } from '../components/ConfirmModal';
import { detectMonacoLanguage, ProjectCodeEditor } from '../components/ProjectCodeEditor';
import { useAppStore } from '../stores/appStore';
import { formatBytes } from '../utils/format';

function getParentPath(relativePath: string): string {
  const idx = relativePath.lastIndexOf('/');
  return idx >= 0 ? relativePath.slice(0, idx) : '';
}

function formatUnixTime(unixSeconds: number): string {
  if (!unixSeconds || unixSeconds <= 0) return '-';
  return new Date(unixSeconds * 1000).toLocaleString('zh-CN', {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
  });
}

function triggerBrowserDownload(url: string) {
  const a = document.createElement('a');
  a.href = url;
  a.style.display = 'none';
  document.body.appendChild(a);
  a.click();
  a.remove();
}

export function ProjectFilesPage() {
  const { id } = useParams();
  const projectId = Number(id);
  const { openJournal } = useAppStore();

  const projectQuery = useQuery({
    queryKey: ['project', projectId],
    queryFn: () => projectsApi.get(projectId),
    enabled: Number.isFinite(projectId) && projectId > 0,
  });
  const project = projectQuery.data;

  const [dirCache, setDirCache] = useState<Record<string, ProjectFileEntryDto[]>>({});
  const [rootExists, setRootExists] = useState(true);
  const [expandedDirs, setExpandedDirs] = useState<Set<string>>(() => new Set(['']));
  const [loadingDirs, setLoadingDirs] = useState<Set<string>>(() => new Set());
  const [activeDir, setActiveDir] = useState('');
  const [treeSearch, setTreeSearch] = useState('');

  const [selectedFile, setSelectedFile] = useState<ProjectFileContentDto | null>(null);
  const [draftContent, setDraftContent] = useState('');
  const [fileLoading, setFileLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [wordWrap, setWordWrap] = useState<'on' | 'off'>('off');
  const [cursorPos, setCursorPos] = useState({ lineNumber: 1, column: 1 });

  const [busyAction, setBusyAction] = useState(false);
  const [pageError, setPageError] = useState<string | null>(null);
  const [statusNotice, setStatusNotice] = useState<{ kind: 'success' | 'warning'; text: string } | null>(null);

  const [pendingOpenPath, setPendingOpenPath] = useState<string | null>(null);
  const [createModal, setCreateModal] = useState<{ isDirectory: boolean; parentPath: string } | null>(null);
  const [createName, setCreateName] = useState('');
  const [createInitialContent, setCreateInitialContent] = useState('');
  const [renameTarget, setRenameTarget] = useState<{ relativePath: string; name: string } | null>(null);
  const [renameValue, setRenameValue] = useState('');
  const [deleteTarget, setDeleteTarget] = useState<{
    relativePath: string;
    name: string;
    isDirectory: boolean;
    isProtected: boolean;
  } | null>(null);
  const [restartConfirmOpen, setRestartConfirmOpen] = useState(false);
  const [overwriteUpload, setOverwriteUpload] = useState<{ file: File; parentPath: string } | null>(null);

  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const isDirty = Boolean(selectedFile?.isEditable && draftContent !== (selectedFile.content ?? ''));

  const loadDirectory = useCallback(
    async (relPath: string) => {
      if (!Number.isFinite(projectId) || projectId <= 0) return;
      setLoadingDirs((prev) => new Set(prev).add(relPath));
      setPageError(null);
      try {
        const res = await projectFilesApi.list(projectId, relPath || undefined);
        if (relPath === '') {
          setRootExists(res.rootExists);
        }
        setDirCache((prev) => ({ ...prev, [relPath]: res.entries }));
      } catch (err) {
        setPageError(err instanceof Error ? err.message : '读取项目目录失败');
      } finally {
        setLoadingDirs((prev) => {
          const next = new Set(prev);
          next.delete(relPath);
          return next;
        });
      }
    },
    [projectId]
  );

  useEffect(() => {
    if (Number.isFinite(projectId) && projectId > 0) {
      setDirCache({});
      setExpandedDirs(new Set(['']));
      setActiveDir('');
      setSelectedFile(null);
      setDraftContent('');
      void loadDirectory('');
    }
  }, [projectId, loadDirectory]);

  const openFileNow = useCallback(
    async (relativePath: string) => {
      setFileLoading(true);
      setPageError(null);
      try {
        const fileDto = await projectFilesApi.readContent(projectId, relativePath);
        setSelectedFile(fileDto);
        setDraftContent(fileDto.content ?? '');
        setCursorPos({ lineNumber: 1, column: 1 });
        setActiveDir(getParentPath(relativePath));
      } catch (err) {
        setPageError(err instanceof Error ? err.message : '读取文件内容失败');
      } finally {
        setFileLoading(false);
      }
    },
    [projectId]
  );

  const requestOpenFile = (relativePath: string) => {
    if (selectedFile?.relativePath === relativePath && !isDirty) return;
    if (isDirty) {
      setPendingOpenPath(relativePath);
      return;
    }
    void openFileNow(relativePath);
  };

  const toggleDirectory = (dirRelPath: string) => {
    setActiveDir(dirRelPath);
    const willExpand = !expandedDirs.has(dirRelPath);
    setExpandedDirs((prev) => {
      const next = new Set(prev);
      if (willExpand) next.add(dirRelPath);
      else next.delete(dirRelPath);
      return next;
    });
    if (willExpand && !dirCache[dirRelPath]) {
      void loadDirectory(dirRelPath);
    }
  };

  const refreshLoadedTree = async () => {
    const dirsToRefresh = Array.from(new Set(['', ...expandedDirs]));
    await Promise.all(dirsToRefresh.map((d) => loadDirectory(d)));
  };

  const handleSave = useCallback(
    async (restartBoundService: boolean) => {
      if (!selectedFile || !selectedFile.isEditable || saving) return;
      setSaving(true);
      setPageError(null);
      setStatusNotice(null);
      try {
        const res = await projectFilesApi.saveContent(projectId, {
          relativePath: selectedFile.relativePath,
          content: draftContent,
          restartBoundService,
        });
        setSelectedFile((prev) =>
          prev
            ? {
                ...prev,
                content: draftContent,
                sizeBytes: res.sizeBytes,
                modifiedAtUnix: res.modifiedAtUnix,
              }
            : prev
        );
        setStatusNotice({
          kind: restartBoundService && !res.serviceRestarted ? 'warning' : 'success',
          text: res.message,
        });
        setRestartConfirmOpen(false);
        void loadDirectory(getParentPath(selectedFile.relativePath));
      } catch (err) {
        setPageError(err instanceof Error ? err.message : '保存文件失败');
        setRestartConfirmOpen(false);
      } finally {
        setSaving(false);
      }
    },
    [selectedFile, saving, projectId, draftContent, loadDirectory]
  );

  const handleCreateSubmit = async () => {
    if (!createModal || !createName.trim()) return;
    setBusyAction(true);
    setPageError(null);
    try {
      const res = await projectFilesApi.createEntry(projectId, {
        parentRelativePath: createModal.parentPath || null,
        name: createName.trim(),
        isDirectory: createModal.isDirectory,
        initialContent: createModal.isDirectory ? null : createInitialContent,
      });
      const parent = createModal.parentPath;
      const createdWasDir = createModal.isDirectory;
      setCreateModal(null);
      setCreateName('');
      setCreateInitialContent('');
      setStatusNotice({ kind: 'success', text: res.message });
      setExpandedDirs((prev) => new Set(prev).add(parent));
      await loadDirectory(parent);
      if (!createdWasDir) {
        void openFileNow(res.relativePath);
      }
    } catch (err) {
      setPageError(err instanceof Error ? err.message : '创建失败');
    } finally {
      setBusyAction(false);
    }
  };

  const handleRenameSubmit = async () => {
    if (!renameTarget || !renameValue.trim()) return;
    setBusyAction(true);
    setPageError(null);
    try {
      const res = await projectFilesApi.renameEntry(projectId, {
        relativePath: renameTarget.relativePath,
        newName: renameValue.trim(),
      });
      const oldRel = renameTarget.relativePath;
      const parent = getParentPath(oldRel);
      setRenameTarget(null);
      setStatusNotice({ kind: 'success', text: res.message });

      if (selectedFile?.relativePath === oldRel) {
        await openFileNow(res.relativePath);
      } else if (selectedFile && selectedFile.relativePath.startsWith(`${oldRel}/`)) {
        setSelectedFile(null);
        setDraftContent('');
      }

      if (activeDir === oldRel || activeDir.startsWith(`${oldRel}/`)) {
        setActiveDir(res.relativePath);
      }
      await loadDirectory(parent);
    } catch (err) {
      setPageError(err instanceof Error ? err.message : '重命名失败');
    } finally {
      setBusyAction(false);
    }
  };

  const handleDeleteConfirm = async () => {
    if (!deleteTarget) return;
    setBusyAction(true);
    setPageError(null);
    try {
      const res = await projectFilesApi.deleteEntry(projectId, deleteTarget.relativePath);
      const deletedRel = deleteTarget.relativePath;
      const parent = getParentPath(deletedRel);
      setDeleteTarget(null);
      setStatusNotice({ kind: 'success', text: res.message });

      if (
        selectedFile &&
        (selectedFile.relativePath === deletedRel || selectedFile.relativePath.startsWith(`${deletedRel}/`))
      ) {
        setSelectedFile(null);
        setDraftContent('');
      }
      if (activeDir === deletedRel || activeDir.startsWith(`${deletedRel}/`)) {
        setActiveDir(parent);
      }
      await loadDirectory(parent);
    } catch (err) {
      setPageError(err instanceof Error ? err.message : '删除失败');
      setDeleteTarget(null);
    } finally {
      setBusyAction(false);
    }
  };

  const performUpload = async (file: File, parentPath: string, overwrite: boolean) => {
    setBusyAction(true);
    setPageError(null);
    try {
      const res = await projectFilesApi.uploadFile(projectId, parentPath, file, overwrite);
      setOverwriteUpload(null);
      setStatusNotice({ kind: 'success', text: res.message });
      setExpandedDirs((prev) => new Set(prev).add(parentPath));
      await loadDirectory(parentPath);
    } catch (err) {
      if (err instanceof ApiError && err.code === 'ENTRY_ALREADY_EXISTS' && !overwrite) {
        setOverwriteUpload({ file, parentPath });
      } else {
        setOverwriteUpload(null);
        setPageError(err instanceof Error ? err.message : '上传文件失败');
      }
    } finally {
      setBusyAction(false);
    }
  };

  const searchLower = treeSearch.trim().toLowerCase();

  const matchesTreeFilter = useCallback(
    (entry: ProjectFileEntryDto): boolean => {
      if (!searchLower) return true;
      if (entry.name.toLowerCase().includes(searchLower) || entry.relativePath.toLowerCase().includes(searchLower)) {
        return true;
      }
      if (entry.isDirectory) {
        const children = dirCache[entry.relativePath];
        if (children) {
          return children.some((c) => matchesTreeFilter(c));
        }
      }
      return false;
    },
    [searchLower, dirCache]
  );

  const rootEntries = useMemo(() => {
    const entries = dirCache[''] ?? [];
    return searchLower ? entries.filter(matchesTreeFilter) : entries;
  }, [dirCache, searchLower, matchesTreeFilter]);

  const renderTreeNodes = (entries: ProjectFileEntryDto[], depth: number) => {
    return entries.map((entry) => {
      if (entry.isDirectory) {
        const isExpanded = expandedDirs.has(entry.relativePath);
        const isLoadingDir = loadingDirs.has(entry.relativePath);
        const isActive = activeDir === entry.relativePath;
        const childEntries = (dirCache[entry.relativePath] ?? []).filter(matchesTreeFilter);

        return (
          <div key={entry.relativePath}>
            <div
              onClick={() => toggleDirectory(entry.relativePath)}
              style={{ paddingLeft: `${depth * 14 + 8}px` }}
              className={`group flex items-center justify-between gap-1.5 pr-2 py-1.5 rounded-lg text-xs cursor-pointer transition-colors ${
                isActive
                  ? 'bg-indigo-500/10 text-indigo-600 dark:text-indigo-300'
                  : 'text-slate-700 dark:text-slate-200 hover:bg-slate-100 dark:hover:bg-slate-800/60'
              }`}
            >
              <div className="flex items-center gap-1.5 min-w-0">
                {isLoadingDir ? (
                  <Loader2 className="w-3.5 h-3.5 animate-spin text-slate-400 shrink-0" />
                ) : isExpanded ? (
                  <ChevronDown className="w-3.5 h-3.5 text-slate-400 shrink-0" />
                ) : (
                  <ChevronRight className="w-3.5 h-3.5 text-slate-400 shrink-0" />
                )}
                {isExpanded ? (
                  <FolderOpen className="w-4 h-4 text-amber-500 shrink-0" />
                ) : (
                  <Folder className="w-4 h-4 text-amber-500 shrink-0" />
                )}
                <span className="font-mono truncate" title={entry.relativePath}>
                  {entry.name}
                </span>
                {entry.isProtected && (
                  <span title="命中项目保护规则">
                    <ShieldCheck className="w-3 h-3 text-emerald-500 shrink-0" />
                  </span>
                )}
              </div>

              <div
                className="flex items-center gap-0.5 opacity-0 group-hover:opacity-100 transition-opacity shrink-0"
                onClick={(e) => e.stopPropagation()}
              >
                <button
                  type="button"
                  onClick={() => triggerBrowserDownload(projectFilesApi.getDownloadUrl(projectId, entry.relativePath, true))}
                  className="p-1 rounded hover:bg-slate-200 dark:hover:bg-slate-700 text-slate-500"
                  title="打包下载文件夹 (.tar.gz)"
                >
                  <Archive className="w-3 h-3" />
                </button>
                <button
                  type="button"
                  onClick={() => {
                    setRenameTarget({ relativePath: entry.relativePath, name: entry.name });
                    setRenameValue(entry.name);
                  }}
                  className="p-1 rounded hover:bg-slate-200 dark:hover:bg-slate-700 text-slate-500"
                  title="重命名"
                >
                  <Pencil className="w-3 h-3" />
                </button>
                <button
                  type="button"
                  onClick={() =>
                    setDeleteTarget({
                      relativePath: entry.relativePath,
                      name: entry.name,
                      isDirectory: true,
                      isProtected: entry.isProtected,
                    })
                  }
                  className="p-1 rounded hover:bg-rose-500/15 text-slate-500 hover:text-rose-500"
                  title="删除文件夹"
                >
                  <Trash2 className="w-3 h-3" />
                </button>
              </div>
            </div>

            {isExpanded && (
              <div>
                {childEntries.length === 0 && !isLoadingDir ? (
                  <div
                    style={{ paddingLeft: `${(depth + 1) * 14 + 26}px` }}
                    className="py-1 text-[11px] text-slate-400 italic"
                  >
                    空目录
                  </div>
                ) : (
                  renderTreeNodes(childEntries, depth + 1)
                )}
              </div>
            )}
          </div>
        );
      }

      const isSelected = selectedFile?.relativePath === entry.relativePath;
      return (
        <div
          key={entry.relativePath}
          onClick={() => requestOpenFile(entry.relativePath)}
          style={{ paddingLeft: `${depth * 14 + 24}px` }}
          className={`group flex items-center justify-between gap-1.5 pr-2 py-1.5 rounded-lg text-xs cursor-pointer transition-colors ${
            isSelected
              ? 'bg-indigo-600/15 text-indigo-700 dark:text-indigo-300 font-medium'
              : 'text-slate-700 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800/60'
          }`}
        >
          <div className="flex items-center gap-1.5 min-w-0">
            <File className="w-3.5 h-3.5 text-slate-400 shrink-0" />
            <span className="font-mono truncate" title={`${entry.relativePath} (${formatBytes(entry.sizeBytes)})`}>
              {entry.name}
            </span>
            {entry.isProtected && (
              <span title="命中项目保护规则">
                <ShieldCheck className="w-3 h-3 text-emerald-500 shrink-0" />
              </span>
            )}
          </div>

          <div
            className="flex items-center gap-0.5 opacity-0 group-hover:opacity-100 transition-opacity shrink-0"
            onClick={(e) => e.stopPropagation()}
          >
            <button
              type="button"
              onClick={() => triggerBrowserDownload(projectFilesApi.getDownloadUrl(projectId, entry.relativePath, false))}
              className="p-1 rounded hover:bg-slate-200 dark:hover:bg-slate-700 text-slate-500"
              title="下载文件"
            >
              <Download className="w-3 h-3" />
            </button>
            <button
              type="button"
              onClick={() => {
                setRenameTarget({ relativePath: entry.relativePath, name: entry.name });
                setRenameValue(entry.name);
              }}
              className="p-1 rounded hover:bg-slate-200 dark:hover:bg-slate-700 text-slate-500"
              title="重命名"
            >
              <Pencil className="w-3 h-3" />
            </button>
            <button
              type="button"
              onClick={() =>
                setDeleteTarget({
                  relativePath: entry.relativePath,
                  name: entry.name,
                  isDirectory: false,
                  isProtected: entry.isProtected,
                })
              }
              className="p-1 rounded hover:bg-rose-500/15 text-slate-500 hover:text-rose-500"
              title="删除文件"
            >
              <Trash2 className="w-3 h-3" />
            </button>
          </div>
        </div>
      );
    });
  };

  if (projectQuery.isLoading) {
    return <div className="py-12 text-center text-sm text-slate-400">正在加载项目信息...</div>;
  }

  if (!project) {
    return (
      <div className="py-12 text-center space-y-3">
        <div className="text-sm text-rose-500">找不到该项目配置</div>
        <Link to="/projects" className="text-xs text-indigo-500 underline">
          返回项目列表
        </Link>
      </div>
    );
  }

  return (
    <div className="flex flex-col h-[calc(100vh-7rem)] min-h-[560px] gap-4">
      {/* Header */}
      <div className="space-y-1.5 shrink-0">
        <div>
          <Link to={`/projects/${project.id}`} className="inline-flex items-center gap-1 text-xs text-slate-500 hover:text-indigo-500">
            <ArrowLeft className="w-3.5 h-3.5" /> 返回项目详情
          </Link>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex flex-wrap items-center gap-2.5 min-w-0">
            <h1 className="text-xl font-bold tracking-tight">项目文件管理 — {project.name}</h1>
            <span className="px-2 py-0.5 text-xs rounded-full bg-slate-100 dark:bg-slate-800 text-slate-600 dark:text-slate-300 shrink-0">
              {project.hostName}
            </span>
            <span
              className="px-2 py-0.5 text-xs font-mono rounded bg-slate-100 dark:bg-slate-900 border border-slate-200 dark:border-slate-800 text-slate-600 dark:text-slate-300 truncate max-w-[280px]"
              title={project.remoteWorkDir}
            >
              {project.remoteWorkDir}
            </span>
          </div>

          <div className="flex flex-wrap items-center gap-2 shrink-0">
            {project.boundServiceUnit && (
              <button
                type="button"
                onClick={() => openJournal(project.hostId, project.boundServiceUnit!)}
                className="inline-flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                <FileCode2 className="w-3.5 h-3.5" />
                journalctl ({project.boundServiceUnit})
              </button>
            )}
            <button
              type="button"
              disabled={!rootExists}
              onClick={() => triggerBrowserDownload(projectFilesApi.getDownloadUrl(projectId, '', true))}
              className="inline-flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
            >
              <Archive className="w-3.5 h-3.5 text-indigo-500" />
              打包下载根目录 (.tar.gz)
            </button>
            <button
              type="button"
              onClick={() => void refreshLoadedTree()}
              className="inline-flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
            >
              <RefreshCw className={`w-3.5 h-3.5 ${loadingDirs.size > 0 ? 'animate-spin' : ''}`} />
              刷新目录
            </button>
          </div>
        </div>
      </div>

      {pageError && (
        <div className="p-3 rounded-xl bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500 flex items-center justify-between gap-2 shrink-0">
          <span>{pageError}</span>
          <button type="button" onClick={() => setPageError(null)} className="underline shrink-0">
            关闭
          </button>
        </div>
      )}

      {statusNotice && (
        <div
          className={`p-3 rounded-xl border text-xs flex items-center justify-between gap-2 shrink-0 ${
            statusNotice.kind === 'warning'
              ? 'bg-amber-500/10 border-amber-500/30 text-amber-600 dark:text-amber-400'
              : 'bg-emerald-500/10 border-emerald-500/30 text-emerald-600 dark:text-emerald-400'
          }`}
        >
          <span className="flex items-center gap-1.5">
            <Check className="w-3.5 h-3.5" />
            {statusNotice.text}
          </span>
          <button type="button" onClick={() => setStatusNotice(null)} className="underline shrink-0">
            关闭
          </button>
        </div>
      )}

      {!rootExists ? (
        <div className="flex-1 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 flex flex-col items-center justify-center p-12 text-center space-y-2">
          <FolderOpen className="w-10 h-10 text-slate-400" />
          <div className="text-sm font-medium">远端工作目录尚未创建</div>
          <div className="text-xs text-slate-400 font-mono">{project.remoteWorkDir}</div>
          <p className="text-xs text-slate-500">请先执行一次项目部署，或在远端服务器上初始化该目录。</p>
        </div>
      ) : (
        <div className="flex-1 min-h-0 flex flex-col lg:flex-row gap-4">
          {/* Left Tree Pane */}
          <div className="w-full lg:w-80 shrink-0 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 flex flex-col min-h-[260px] lg:min-h-0 overflow-hidden">
            <div className="p-3 border-b border-slate-200 dark:border-slate-800 space-y-2 shrink-0">
              <div className="relative">
                <Search className="w-3.5 h-3.5 text-slate-400 absolute left-2.5 top-1/2 -translate-y-1/2" />
                <input
                  value={treeSearch}
                  onChange={(e) => setTreeSearch(e.target.value)}
                  placeholder="过滤已展开目录中的文件..."
                  className="w-full pl-8 pr-3 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                />
              </div>

              <div className="flex items-center justify-between gap-1 text-[11px]">
                <span className="text-slate-400 truncate font-mono" title={activeDir || '/'}>
                  目标: {activeDir ? `/${activeDir}` : '/ (根目录)'}
                </span>
                <div className="flex items-center gap-1 shrink-0">
                  <button
                    type="button"
                    disabled={busyAction}
                    onClick={() => {
                      setCreateName('');
                      setCreateInitialContent('');
                      setCreateModal({ isDirectory: false, parentPath: activeDir });
                    }}
                    className="p-1.5 rounded-md border border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                    title="在当前目标目录新建文件"
                  >
                    <FilePlus className="w-3.5 h-3.5 text-indigo-500" />
                  </button>
                  <button
                    type="button"
                    disabled={busyAction}
                    onClick={() => {
                      setCreateName('');
                      setCreateInitialContent('');
                      setCreateModal({ isDirectory: true, parentPath: activeDir });
                    }}
                    className="p-1.5 rounded-md border border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                    title="在当前目标目录新建文件夹"
                  >
                    <FolderPlus className="w-3.5 h-3.5 text-amber-500" />
                  </button>
                  <button
                    type="button"
                    disabled={busyAction}
                    onClick={() => fileInputRef.current?.click()}
                    className="p-1.5 rounded-md border border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                    title="上传文件到当前目标目录"
                  >
                    <Upload className="w-3.5 h-3.5 text-emerald-500" />
                  </button>
                  <button
                    type="button"
                    onClick={() => triggerBrowserDownload(projectFilesApi.getDownloadUrl(projectId, activeDir, true))}
                    className="p-1.5 rounded-md border border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                    title="打包下载当前目标目录 (.tar.gz)"
                  >
                    <Archive className="w-3.5 h-3.5 text-slate-500" />
                  </button>
                </div>
              </div>
              <input
                ref={fileInputRef}
                type="file"
                className="hidden"
                onChange={(e) => {
                  const file = e.target.files?.[0];
                  e.target.value = '';
                  if (file) {
                    void performUpload(file, activeDir, false);
                  }
                }}
              />
            </div>

            <div className="flex-1 overflow-y-auto p-2 space-y-0.5">
              <div
                onClick={() => setActiveDir('')}
                className={`flex items-center justify-between px-2 py-1.5 rounded-lg text-xs cursor-pointer ${
                  activeDir === ''
                    ? 'bg-indigo-500/10 text-indigo-600 dark:text-indigo-300 font-medium'
                    : 'text-slate-600 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800/60'
                }`}
              >
                <span className="flex items-center gap-1.5 font-mono truncate">
                  <FolderOpen className="w-4 h-4 text-indigo-500 shrink-0" />
                  / (工作根目录)
                </span>
                {loadingDirs.has('') && <Loader2 className="w-3.5 h-3.5 animate-spin text-slate-400" />}
              </div>

              {rootEntries.length === 0 && !loadingDirs.has('') ? (
                <div className="py-8 text-center text-xs text-slate-400">
                  {searchLower ? '没有匹配的已加载文件' : '目录为空'}
                </div>
              ) : (
                renderTreeNodes(rootEntries, 1)
              )}
            </div>
          </div>

          {/* Right Editor / Preview Pane */}
          <div className="flex-1 min-w-0 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 flex flex-col overflow-hidden">
            {fileLoading ? (
              <div className="flex-1 flex items-center justify-center text-sm text-slate-400 gap-2">
                <Loader2 className="w-4 h-4 animate-spin" />
                正在读取远端文件内容...
              </div>
            ) : !selectedFile ? (
              <div className="flex-1 flex flex-col items-center justify-center p-10 text-center text-slate-400 space-y-2">
                <FileCode2 className="w-10 h-10 opacity-50" />
                <div className="text-sm font-medium text-slate-500 dark:text-slate-300">从左侧目录树选择一个文件</div>
                <div className="text-xs max-w-md">
                  支持在线查看与编辑 ≤ 2 MB 的文本/配置文件（Monaco 语法高亮 + Ctrl+S 保存），也支持单文件与整目录打包下载。
                </div>
              </div>
            ) : (
              <>
                {/* File Toolbar */}
                <div className="px-4 py-2.5 border-b border-slate-200 dark:border-slate-800 bg-slate-50/70 dark:bg-slate-950/50 flex flex-wrap items-center justify-between gap-3 shrink-0">
                  <div className="min-w-0 space-y-0.5">
                    <div className="flex items-center gap-2 flex-wrap">
                      <span className="font-mono text-xs font-semibold text-slate-900 dark:text-slate-100 break-all">
                        {selectedFile.relativePath}
                      </span>
                      {isDirty && (
                        <span className="px-1.5 py-0.5 text-[10px] rounded bg-amber-500/15 text-amber-600 dark:text-amber-400 border border-amber-500/30">
                          未保存
                        </span>
                      )}
                      {selectedFile.isProtected && (
                        <span className="inline-flex items-center gap-1 px-1.5 py-0.5 text-[10px] rounded bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border border-emerald-500/30">
                          <ShieldCheck className="w-3 h-3" />
                          受保护规则匹配
                        </span>
                      )}
                    </div>
                    <div className="text-[11px] font-mono text-slate-400 flex flex-wrap items-center gap-3">
                      <span>{formatBytes(selectedFile.sizeBytes)}</span>
                      <span>修改于 {formatUnixTime(selectedFile.modifiedAtUnix)}</span>
                      {selectedFile.permissions && <span>权限 {selectedFile.permissions}</span>}
                    </div>
                  </div>

                  <div className="flex flex-wrap items-center gap-1.5 shrink-0">
                    {selectedFile.isEditable && (
                      <button
                        type="button"
                        onClick={() => setWordWrap((prev) => (prev === 'on' ? 'off' : 'on'))}
                        className={`inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border transition-colors ${
                          wordWrap === 'on'
                            ? 'border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400'
                            : 'border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800'
                        }`}
                        title="切换自动换行"
                      >
                        <WrapText className="w-3.5 h-3.5" />
                        换行
                      </button>
                    )}

                    <button
                      type="button"
                      onClick={() =>
                        triggerBrowserDownload(projectFilesApi.getDownloadUrl(projectId, selectedFile.relativePath, false))
                      }
                      className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                    >
                      <Download className="w-3.5 h-3.5" />
                      下载
                    </button>

                    <button
                      type="button"
                      disabled={busyAction || saving}
                      onClick={() => {
                        setRenameTarget({ relativePath: selectedFile.relativePath, name: selectedFile.fileName });
                        setRenameValue(selectedFile.fileName);
                      }}
                      className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
                    >
                      <Pencil className="w-3.5 h-3.5" />
                      重命名
                    </button>

                    <button
                      type="button"
                      disabled={busyAction || saving}
                      onClick={() =>
                        setDeleteTarget({
                          relativePath: selectedFile.relativePath,
                          name: selectedFile.fileName,
                          isDirectory: false,
                          isProtected: selectedFile.isProtected,
                        })
                      }
                      className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs rounded-lg border border-rose-500/30 bg-rose-500/10 text-rose-600 dark:text-rose-400 hover:bg-rose-500/20 disabled:opacity-40"
                    >
                      <Trash2 className="w-3.5 h-3.5" />
                      删除
                    </button>

                    {selectedFile.isEditable && (
                      <>
                        <button
                          type="button"
                          disabled={saving || !isDirty}
                          onClick={() => void handleSave(false)}
                          className="inline-flex items-center gap-1 px-3 py-1.5 text-xs font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-40"
                        >
                          {saving ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Save className="w-3.5 h-3.5" />}
                          保存
                        </button>

                        {project.boundServiceUnit && (
                          <button
                            type="button"
                            disabled={saving}
                            onClick={() => setRestartConfirmOpen(true)}
                            className="inline-flex items-center gap-1 px-3 py-1.5 text-xs font-medium rounded-lg bg-amber-600 text-white hover:bg-amber-500 disabled:opacity-40"
                            title={`保存文件并重启关联服务 ${project.boundServiceUnit}`}
                          >
                            <RotateCw className="w-3.5 h-3.5" />
                            保存并重启服务
                          </button>
                        )}
                      </>
                    )}
                  </div>
                </div>

                {selectedFile.isProtected && (
                  <div className="px-4 py-2 bg-amber-500/10 border-b border-amber-500/25 text-xs text-amber-700 dark:text-amber-300 flex items-center gap-2 shrink-0">
                    <ShieldAlert className="w-4 h-4 shrink-0 text-amber-500" />
                    <span>
                      此文件命中项目保护排除规则（部署时会自动跳过覆盖）。线上直接修改或删除将影响正在运行的服务配置，请谨慎操作。
                    </span>
                  </div>
                )}

                {selectedFile.isEditable ? (
                  <>
                    <div className="flex-1 min-h-0 bg-white dark:bg-[#0b1120]">
                      <ProjectCodeEditor
                        value={draftContent}
                        fileName={selectedFile.fileName}
                        onChange={setDraftContent}
                        onSave={() => {
                          if (isDirty) void handleSave(false);
                        }}
                        onCursorChange={setCursorPos}
                        wordWrap={wordWrap}
                      />
                    </div>
                    <div className="px-4 py-1.5 border-t border-slate-200 dark:border-slate-800 bg-slate-50/70 dark:bg-slate-950/40 flex flex-wrap items-center justify-between gap-3 text-[11px] font-mono text-slate-500 dark:text-slate-400 shrink-0">
                      <div className="flex items-center gap-3">
                        <span>{detectMonacoLanguage(selectedFile.fileName)}</span>
                        <span>UTF-8 · LF</span>
                      </div>
                      <div className="flex items-center gap-3">
                        <span>
                          Ln {cursorPos.lineNumber}, Col {cursorPos.column}
                        </span>
                        <span className="hidden sm:inline text-slate-400">Ctrl+S 保存</span>
                      </div>
                    </div>
                  </>
                ) : (
                  <div className="flex-1 flex flex-col items-center justify-center p-10 text-center space-y-3">
                    <File className="w-12 h-12 text-slate-400" />
                    <div className="text-sm font-medium text-slate-700 dark:text-slate-200">{selectedFile.fileName}</div>
                    <p className="text-xs text-slate-500 max-w-md">
                      {selectedFile.nonEditableReason || '该文件不支持在线文本编辑，请下载到本地查看。'}
                    </p>
                    <button
                      type="button"
                      onClick={() =>
                        triggerBrowserDownload(projectFilesApi.getDownloadUrl(projectId, selectedFile.relativePath, false))
                      }
                      className="inline-flex items-center gap-1.5 px-4 py-2 text-xs font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
                    >
                      <Download className="w-3.5 h-3.5" />
                      下载文件 ({formatBytes(selectedFile.sizeBytes)})
                    </button>
                  </div>
                )}
              </>
            )}
          </div>
        </div>
      )}

      {/* Create File / Folder Modal */}
      {createModal && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
          <div className="w-full max-w-md rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl overflow-hidden">
            <div className="flex items-center justify-between px-5 py-4 border-b border-slate-200 dark:border-slate-800">
              <h3 className="font-semibold text-base">
                {createModal.isDirectory ? '新建文件夹' : '新建文件'}
              </h3>
              <button
                type="button"
                onClick={() => setCreateModal(null)}
                className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                <X className="w-4 h-4" />
              </button>
            </div>
            <div className="p-5 space-y-4">
              <div className="text-xs text-slate-500 font-mono">
                所在目录：{createModal.parentPath ? `/${createModal.parentPath}` : '/ (工作根目录)'}
              </div>
              <div>
                <label className="block text-xs font-medium text-slate-500 mb-1">
                  {createModal.isDirectory ? '文件夹名称 *' : '文件名称 *'}
                </label>
                <input
                  autoFocus
                  value={createName}
                  onChange={(e) => setCreateName(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter' && createModal.isDirectory) {
                      e.preventDefault();
                      void handleCreateSubmit();
                    }
                  }}
                  placeholder={createModal.isDirectory ? '例如：configs' : '例如：appsettings.Local.json'}
                  className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                />
              </div>
              {!createModal.isDirectory && (
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">初始内容（可选）</label>
                  <textarea
                    rows={4}
                    value={createInitialContent}
                    onChange={(e) => setCreateInitialContent(e.target.value)}
                    className="w-full px-3 py-2 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              )}
            </div>
            <div className="px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex justify-end gap-2">
              <button
                type="button"
                disabled={busyAction}
                onClick={() => setCreateModal(null)}
                className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                取消
              </button>
              <button
                type="button"
                disabled={busyAction || !createName.trim()}
                onClick={() => void handleCreateSubmit()}
                className="px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-40"
              >
                {busyAction ? '创建中...' : '确认创建'}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Rename Modal */}
      {renameTarget && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
          <div className="w-full max-w-md rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl overflow-hidden">
            <div className="flex items-center justify-between px-5 py-4 border-b border-slate-200 dark:border-slate-800">
              <h3 className="font-semibold text-base">重命名</h3>
              <button
                type="button"
                onClick={() => setRenameTarget(null)}
                className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                <X className="w-4 h-4" />
              </button>
            </div>
            <div className="p-5 space-y-3">
              <div className="text-xs text-slate-500 font-mono break-all">原路径：{renameTarget.relativePath}</div>
              <div>
                <label className="block text-xs font-medium text-slate-500 mb-1">新名称 *</label>
                <input
                  autoFocus
                  value={renameValue}
                  onChange={(e) => setRenameValue(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter') {
                      e.preventDefault();
                      void handleRenameSubmit();
                    }
                  }}
                  className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                />
              </div>
            </div>
            <div className="px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex justify-end gap-2">
              <button
                type="button"
                disabled={busyAction}
                onClick={() => setRenameTarget(null)}
                className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                取消
              </button>
              <button
                type="button"
                disabled={busyAction || !renameValue.trim()}
                onClick={() => void handleRenameSubmit()}
                className="px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-40"
              >
                {busyAction ? '处理中...' : '确认重命名'}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Delete Confirm Modal */}
      <ConfirmModal
        open={Boolean(deleteTarget)}
        title={`确认删除${deleteTarget?.isDirectory ? '文件夹' : '文件'} [${deleteTarget?.name ?? ''}]`}
        description={
          deleteTarget
            ? `确定要从远端目录永久删除 [${deleteTarget.relativePath}] 吗？${
                deleteTarget.isDirectory ? '\n注意：将递归删除该文件夹内的所有内容。' : ''
              }${
                deleteTarget.isProtected
                  ? '\n\n⚠️ 该条目命中了项目保护排除规则（如数据库、生产配置或日志），删除后不可恢复！'
                  : ''
              }`
            : ''
        }
        confirmLabel="确认删除"
        danger
        requireTypedText={deleteTarget?.isProtected ? deleteTarget.name : undefined}
        loading={busyAction}
        onCancel={() => {
          if (!busyAction) setDeleteTarget(null);
        }}
        onConfirm={() => void handleDeleteConfirm()}
      />

      {/* Save & Restart Service Confirm Modal */}
      <ConfirmModal
        open={restartConfirmOpen}
        title={`保存并重启服务 [${project.boundServiceUnit ?? ''}]`}
        description={`确定要保存当前文件 [${selectedFile?.relativePath ?? ''}] 的修改并立即重启关联的 systemd 服务 [${project.boundServiceUnit ?? ''}] 吗？`}
        confirmLabel="确认保存并重启"
        loading={saving}
        onCancel={() => {
          if (!saving) setRestartConfirmOpen(false);
        }}
        onConfirm={() => void handleSave(true)}
      />

      {/* Unsaved Changes Confirm Modal */}
      <ConfirmModal
        open={Boolean(pendingOpenPath)}
        title="放弃未保存的修改？"
        description={`当前文件 [${selectedFile?.relativePath ?? ''}] 有尚未保存的修改。切换文件将丢失这些改动，确定继续吗？`}
        confirmLabel="放弃并切换"
        danger
        onCancel={() => setPendingOpenPath(null)}
        onConfirm={() => {
          const target = pendingOpenPath;
          setPendingOpenPath(null);
          if (target) void openFileNow(target);
        }}
      />

      {/* Overwrite Upload Confirm Modal */}
      <ConfirmModal
        open={Boolean(overwriteUpload)}
        title="覆盖远端同名文件？"
        description={
          overwriteUpload
            ? `目录 [${overwriteUpload.parentPath || '/'}] 中已存在同名文件 [${overwriteUpload.file.name}]，是否覆盖？`
            : ''
        }
        confirmLabel="确认覆盖上传"
        danger
        loading={busyAction}
        onCancel={() => {
          if (!busyAction) setOverwriteUpload(null);
        }}
        onConfirm={() => {
          if (overwriteUpload) {
            void performUpload(overwriteUpload.file, overwriteUpload.parentPath, true);
          }
        }}
      />
    </div>
  );
}
