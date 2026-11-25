import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useNavigate } from 'react-router-dom';
import {
  ArrowRight,
  FolderGit2,
  FolderOpen,
  GitCompare,
  Pencil,
  Plus,
  Rocket,
  Server,
  ShieldCheck,
  Trash2,
} from 'lucide-react';
import { deploymentsApi, projectsApi } from '../api/client';
import type { ProjectDto, SyncDiffPreviewDto } from '../api/types';
import { ConfirmModal } from '../components/ConfirmModal';
import { DiffPreviewModal } from '../components/DiffPreviewModal';
import { ProjectFormModal } from '../components/ProjectFormModal';
import { useAppStore } from '../stores/appStore';
import { formatDateTime, getStatusLabel, getStatusStyles } from '../utils/format';

export function ProjectsPage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { startTrackingRun } = useAppStore();

  const projectsQuery = useQuery({ queryKey: ['projects'], queryFn: projectsApi.list });
  const projects = projectsQuery.data ?? [];

  const [formOpen, setFormOpen] = useState(false);
  const [editing, setEditing] = useState<ProjectDto | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<ProjectDto | null>(null);

  const [diffOpen, setDiffOpen] = useState(false);
  const [diffLoading, setDiffLoading] = useState(false);
  const [diffData, setDiffData] = useState<SyncDiffPreviewDto | null>(null);
  const [diffProject, setDiffProject] = useState<ProjectDto | null>(null);
  const [diffDeployMode, setDiffDeployMode] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const deleteMutation = useMutation({
    mutationFn: (id: number) => projectsApi.remove(id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['projects'] });
      setDeleteTarget(null);
    },
    onError: (err) => {
      setDeleteTarget(null);
      setErrorMsg(err instanceof Error ? err.message : '删除项目失败');
    },
  });

  const openDiff = async (project: ProjectDto, deployMode: boolean) => {
    setErrorMsg(null);
    setDiffProject(project);
    setDiffDeployMode(deployMode);
    setDiffData(null);
    setDiffOpen(true);
    setDiffLoading(true);
    try {
      const preview = await deploymentsApi.previewDiff(project.id);
      setDiffData(preview);
    } catch (err) {
      setDiffOpen(false);
      setErrorMsg(err instanceof Error ? err.message : '计算差异预览失败');
    } finally {
      setDiffLoading(false);
    }
  };

  const triggerDeploy = async (project: ProjectDto, confirmClean: boolean) => {
    setErrorMsg(null);
    try {
      const { runId } = await deploymentsApi.startDeploy(project.id, {
        confirmCleanExtraFiles: confirmClean,
      });
      setDiffOpen(false);
      startTrackingRun({
        runId,
        projectId: project.id,
        projectName: project.name,
        hostId: project.hostId,
        boundServiceUnit: project.boundServiceUnit,
      });
      navigate(`/projects/${project.id}`);
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : '启动部署失败');
    }
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold tracking-tight">应用与发布管理</h1>
          <p className="text-sm text-slate-500 dark:text-slate-400 mt-1">
            配置本地发布目录、远端部署路径、关键资产保护规则及绑定 systemd 自动化流水线
          </p>
        </div>
        <button
          type="button"
          onClick={() => {
            setEditing(null);
            setFormOpen(true);
          }}
          className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
        >
          <Plus className="w-4 h-4" />
          新建发布项目
        </button>
      </div>

      {errorMsg && (
        <div className="p-3.5 rounded-xl bg-rose-500/10 border border-rose-500/30 text-sm text-rose-500 flex justify-between">
          <span>{errorMsg}</span>
          <button onClick={() => setErrorMsg(null)} className="text-xs underline">关闭</button>
        </div>
      )}

      {projects.length === 0 ? (
        <div className="p-12 rounded-xl border border-dashed border-slate-300 dark:border-slate-700 text-center space-y-3">
          <FolderGit2 className="w-10 h-10 text-slate-400 mx-auto" />
          <div className="text-sm font-medium">尚未创建应用发布项目</div>
          <button
            type="button"
            onClick={() => {
              setEditing(null);
              setFormOpen(true);
            }}
            className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
          >
            <Plus className="w-4 h-4" /> 创建第一个项目
          </button>
        </div>
      ) : (
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
          {projects.map((p) => (
            <div
              key={p.id}
              className="p-5 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 flex flex-col justify-between gap-4"
            >
              <div className="space-y-3">
                <div className="flex items-start justify-between gap-3">
                  <div className="min-w-0">
                    <div className="flex items-center gap-2 flex-wrap">
                      <Link to={`/projects/${p.id}`} className="font-semibold text-base hover:text-indigo-500 truncate">
                        {p.name}
                      </Link>
                      {p.lastDeployment && (
                        <span className={`px-2 py-0.5 text-[11px] rounded-full border ${getStatusStyles(p.lastDeployment.status)}`}>
                          {getStatusLabel(p.lastDeployment.status)}
                        </span>
                      )}
                    </div>
                    <div className="flex items-center gap-2 text-xs text-slate-500 mt-1">
                      <Server className="w-3.5 h-3.5" />
                      <span>{p.hostName}</span>
                      {p.boundServiceUnit && (
                        <span className="px-1.5 py-0.5 rounded bg-indigo-500/10 text-indigo-500 font-mono">
                          {p.boundServiceUnit}
                        </span>
                      )}
                    </div>
                  </div>

                  <div className="flex items-center gap-1 shrink-0">
                    <button
                      type="button"
                      onClick={() => {
                        setEditing(p);
                        setFormOpen(true);
                      }}
                      className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 dark:hover:text-slate-200 hover:bg-slate-100 dark:hover:bg-slate-800"
                      title="编辑项目"
                    >
                      <Pencil className="w-4 h-4" />
                    </button>
                    <button
                      type="button"
                      onClick={() => setDeleteTarget(p)}
                      className="p-1.5 rounded-lg text-slate-400 hover:text-rose-500 hover:bg-rose-500/10"
                      title="删除项目"
                    >
                      <Trash2 className="w-4 h-4" />
                    </button>
                  </div>
                </div>

                <div className="p-3 rounded-lg bg-slate-50 dark:bg-slate-950/60 border border-slate-200/80 dark:border-slate-800 text-xs font-mono space-y-1">
                  <div className="truncate text-slate-600 dark:text-slate-300">本地：{p.localPublishDir}</div>
                  <div className="truncate text-slate-500">远端：{p.remoteWorkDir}</div>
                </div>

                <div className="flex flex-wrap items-center gap-1.5 text-[11px]">
                  <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded bg-emerald-500/10 text-emerald-600 dark:text-emerald-400">
                    <ShieldCheck className="w-3 h-3" />
                    {p.excludeRules.filter((r) => r.enabled).length} 条保护规则
                  </span>
                  {p.buildEnabled && (
                    <span className="px-2 py-0.5 rounded bg-sky-500/10 text-sky-500">前置构建</span>
                  )}
                  {p.cleanRemoteExtraFiles && (
                    <span className="px-2 py-0.5 rounded bg-rose-500/10 text-rose-500">清理远端多余文件</span>
                  )}
                  {p.lastDeployment && (
                    <span className="text-slate-400 ml-auto">最近：{formatDateTime(p.lastDeployment.startedAt)}</span>
                  )}
                </div>
              </div>

              <div className="flex items-center justify-between pt-3 border-t border-slate-100 dark:border-slate-800/70 gap-2">
                <Link
                  to={`/projects/${p.id}`}
                  className="inline-flex items-center gap-1 text-xs font-medium text-slate-600 dark:text-slate-300 hover:text-indigo-500"
                >
                  详情与发布历史 <ArrowRight className="w-3.5 h-3.5" />
                </Link>

                <div className="flex items-center gap-2">
                  <Link
                    to={`/projects/${p.id}/files`}
                    className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                    title="管理远端项目文件"
                  >
                    <FolderOpen className="w-3.5 h-3.5 text-amber-500" />
                    文件管理
                  </Link>
                  <button
                    type="button"
                    onClick={() => void openDiff(p, false)}
                    className="inline-flex items-center gap-1 px-3 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                  >
                    <GitCompare className="w-3.5 h-3.5" />
                    Diff 预览
                  </button>
                  <button
                    type="button"
                    onClick={() => {
                      if (p.cleanRemoteExtraFiles) {
                        void openDiff(p, true);
                      } else {
                        void triggerDeploy(p, false);
                      }
                    }}
                    className="inline-flex items-center gap-1 px-3 py-1.5 text-xs font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
                  >
                    <Rocket className="w-3.5 h-3.5" />
                    立即部署
                  </button>
                </div>
              </div>
            </div>
          ))}
        </div>
      )}

      <ProjectFormModal
        open={formOpen}
        editingProject={editing}
        onClose={() => setFormOpen(false)}
        onSaved={() => {}}
      />

      <DiffPreviewModal
        open={diffOpen}
        preview={diffData}
        loading={diffLoading}
        deployMode={diffDeployMode}
        onClose={() => setDiffOpen(false)}
        onConfirmDeploy={(confirmClean) => {
          if (diffProject) void triggerDeploy(diffProject, confirmClean);
        }}
      />

      <ConfirmModal
        open={Boolean(deleteTarget)}
        title="删除应用发布配置"
        description={`确定删除项目 [${deleteTarget?.name}] 及其本地发布历史记录吗？远端服务器上的应用文件不会被删除。`}
        confirmLabel="确认删除"
        danger
        loading={deleteMutation.isPending}
        onCancel={() => setDeleteTarget(null)}
        onConfirm={() => {
          if (deleteTarget) deleteMutation.mutate(deleteTarget.id);
        }}
      />
    </div>
  );
}
