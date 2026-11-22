import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { Activity, ArrowRight, CheckCircle2, FolderGit2, Rocket, Server, Terminal, AlertTriangle } from 'lucide-react';
import { deploymentsApi, hostsApi, projectsApi } from '../api/client';
import { useAppStore } from '../stores/appStore';
import { formatBytes, formatDateTime, formatDuration, getStatusLabel, getStatusStyles } from '../utils/format';

export function DashboardPage() {
  const { loadHistoricalLog, openJournal } = useAppStore();
  const hostsQuery = useQuery({ queryKey: ['hosts'], queryFn: hostsApi.list });
  const projectsQuery = useQuery({ queryKey: ['projects'], queryFn: projectsApi.list });
  const recentQuery = useQuery({ queryKey: ['deployments', 'recent'], queryFn: () => deploymentsApi.recent(15) });

  const hosts = hostsQuery.data ?? [];
  const projects = projectsQuery.data ?? [];
  const runs = recentQuery.data ?? [];

  const completed = runs.filter((r) => r.status !== 'Running');
  const succeeded = completed.filter((r) => r.status === 'Succeeded').length;
  const successRate = completed.length > 0 ? Math.round((succeeded * 100) / completed.length) : 100;

  const inspectRunLog = async (run: (typeof runs)[number]) => {
    const log = await deploymentsApi.fullLog(run.id);
    loadHistoricalLog({
      runId: run.id,
      projectId: run.projectId,
      projectName: run.projectName,
      hostId: run.hostId,
      boundServiceUnit: run.boundServiceUnit,
      status: run.status,
      content: log.content,
    });
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold tracking-tight">工作台总览</h1>
          <p className="text-sm text-slate-500 dark:text-slate-400 mt-1">
            Windows 本地构建产物至远端 Ubuntu 增量发布与 systemd 生命周期管理中心
          </p>
        </div>
        <div className="flex gap-2.5">
          <Link
            to="/hosts"
            className="inline-flex items-center gap-1.5 px-3.5 py-2 text-sm font-medium rounded-lg border border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
          >
            <Server className="w-4 h-4" />
            管理服务器
          </Link>
          <Link
            to="/projects"
            className="inline-flex items-center gap-1.5 px-3.5 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
          >
            <Rocket className="w-4 h-4" />
            前往发布项目
          </Link>
        </div>
      </div>

      {/* KPI Cards */}
      <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
        <div className="p-5 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60">
          <div className="flex items-center justify-between text-slate-500 text-xs font-medium">
            <span>已托管服务器</span>
            <Server className="w-4 h-4 text-indigo-500" />
          </div>
          <div className="text-3xl font-bold mt-2">{hosts.length}</div>
          <div className="text-xs text-slate-400 mt-1">
            已探测：{hosts.filter((h) => h.lastProbe?.sshConnected).length} 台在线
          </div>
        </div>

        <div className="p-5 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60">
          <div className="flex items-center justify-between text-slate-500 text-xs font-medium">
            <span>应用发布项目</span>
            <FolderGit2 className="w-4 h-4 text-sky-500" />
          </div>
          <div className="text-3xl font-bold mt-2">{projects.length}</div>
          <div className="text-xs text-slate-400 mt-1">
            绑定 systemd：{projects.filter((p) => p.boundServiceUnit).length} 个
          </div>
        </div>

        <div className="p-5 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60">
          <div className="flex items-center justify-between text-slate-500 text-xs font-medium">
            <span>近期发布成功率</span>
            <CheckCircle2 className="w-4 h-4 text-emerald-500" />
          </div>
          <div className="text-3xl font-bold mt-2">{successRate}%</div>
          <div className="text-xs text-slate-400 mt-1">统计近 {completed.length} 次已完成部署</div>
        </div>

        <div className="p-5 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60">
          <div className="flex items-center justify-between text-slate-500 text-xs font-medium">
            <span>累计最近传输</span>
            <Activity className="w-4 h-4 text-amber-500" />
          </div>
          <div className="text-3xl font-bold mt-2">
            {formatBytes(runs.reduce((acc, r) => acc + r.transferredBytes, 0))}
          </div>
          <div className="text-xs text-slate-400 mt-1">Tar.Gz 增量流压缩传输</div>
        </div>
      </div>

      {/* Recent Deployments */}
      <div className="rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 overflow-hidden">
        <div className="px-5 py-4 border-b border-slate-200 dark:border-slate-800 flex items-center justify-between">
          <h2 className="font-semibold text-base">最近部署记录</h2>
          <Link to="/projects" className="text-xs text-indigo-500 hover:underline inline-flex items-center gap-1">
            全部项目 <ArrowRight className="w-3.5 h-3.5" />
          </Link>
        </div>

        {runs.length === 0 ? (
          <div className="p-12 text-center text-sm text-slate-400">
            尚无部署记录。先添加服务器与项目，即可体验实时 SHA-256 增量发布。
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead>
                <tr className="text-left text-xs text-slate-500 bg-slate-50/70 dark:bg-slate-950/50 border-b border-slate-200 dark:border-slate-800">
                  <th className="py-3 px-4">项目 / 服务器</th>
                  <th className="py-3 px-4">状态</th>
                  <th className="py-3 px-4">变更统计</th>
                  <th className="py-3 px-4">传输体积</th>
                  <th className="py-3 px-4">耗时</th>
                  <th className="py-3 px-4">开始时间</th>
                  <th className="py-3 px-4 text-right">操作</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100 dark:divide-slate-800/70">
                {runs.map((run) => (
                  <tr key={run.id} className="hover:bg-slate-50/60 dark:hover:bg-slate-800/30">
                    <td className="py-3 px-4">
                      <Link to={`/projects/${run.projectId}`} className="font-medium hover:text-indigo-500">
                        {run.projectName}
                      </Link>
                      <div className="text-xs text-slate-400">{run.hostName}</div>
                    </td>
                    <td className="py-3 px-4">
                      <span className={`inline-flex items-center gap-1 px-2 py-0.5 text-xs rounded-full border ${getStatusStyles(run.status)}`}>
                        {run.status === 'Warning' && <AlertTriangle className="w-3 h-3" />}
                        {getStatusLabel(run.status)}
                      </span>
                    </td>
                    <td className="py-3 px-4 font-mono text-xs">
                      <span className="text-emerald-500">+{run.addedCount}</span>
                      {' / '}
                      <span className="text-amber-500">~{run.modifiedCount}</span>
                      {' / '}
                      <span className="text-rose-500">-{run.deletedCount}</span>
                      <span className="text-slate-400 ml-1.5">(保护 {run.skippedProtectedCount})</span>
                    </td>
                    <td className="py-3 px-4 font-mono text-xs text-slate-500">{formatBytes(run.transferredBytes)}</td>
                    <td className="py-3 px-4 font-mono text-xs text-slate-500">
                      {formatDuration(run.startedAt, run.finishedAt)}
                    </td>
                    <td className="py-3 px-4 text-xs text-slate-500">{formatDateTime(run.startedAt)}</td>
                    <td className="py-3 px-4 text-right space-x-2">
                      {run.boundServiceUnit && run.hostId > 0 && (
                        <button
                          type="button"
                          onClick={() => openJournal(run.hostId, run.boundServiceUnit!)}
                          className="text-xs text-slate-500 hover:text-indigo-500"
                        >
                          journalctl
                        </button>
                      )}
                      <button
                        type="button"
                        onClick={() => void inspectRunLog(run)}
                        className="inline-flex items-center gap-1 text-xs text-indigo-500 hover:underline"
                      >
                        <Terminal className="w-3.5 h-3.5" />
                        日志
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
}
