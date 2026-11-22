import { useEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useSearchParams } from 'react-router-dom';
import {
  FileText,
  FolderPlus,
  Loader2,
  Pencil,
  Play,
  Plus,
  Power,
  PowerOff,
  RefreshCcw,
  RefreshCw,
  RotateCw,
  Search,
  Server,
  ShieldAlert,
  Square,
  TerminalSquare,
} from 'lucide-react';
import { hostsApi, systemdApi } from '../api/client';
import type { SystemdServiceSummaryDto } from '../api/types';
import { ConfirmModal } from '../components/ConfirmModal';
import { CustomSelect } from '../components/CustomSelect';
import { ProjectFormModal, type ProjectInitialPreset } from '../components/ProjectFormModal';
import { SystemdEditorModal } from '../components/SystemdEditorModal';
import { TmuxMigrationModal } from '../components/TmuxMigrationModal';
import { useAppStore } from '../stores/appStore';
import { formatBytes } from '../utils/format';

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

export function ServicesPage() {
  const navigate = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();
  const queryClient = useQueryClient();
  const { openJournal } = useAppStore();

  const hostsQuery = useQuery({ queryKey: ['hosts'], queryFn: hostsApi.list });
  const hosts = hostsQuery.data ?? [];

  const paramHostId = Number(searchParams.get('hostId'));
  const [selectedHostId, setSelectedHostId] = useState<number>(Number.isFinite(paramHostId) && paramHostId > 0 ? paramHostId : 0);

  useEffect(() => {
    if (selectedHostId === 0 && hosts.length > 0) {
      setSelectedHostId(hosts[0].id);
    }
  }, [hosts, selectedHostId]);

  const [scope, setScope] = useState<'custom' | 'all'>('custom');
  const [search, setSearch] = useState('');
  const [stateFilter, setStateFilter] = useState<'all' | 'active' | 'inactive' | 'failed'>('all');

  const servicesQuery = useQuery({
    queryKey: ['systemd-services', selectedHostId, scope],
    queryFn: () => systemdApi.list(selectedHostId, scope),
    enabled: selectedHostId > 0,
    retry: false,
  });

  const [editorOpen, setEditorOpen] = useState(false);
  const [editingUnit, setEditingUnit] = useState<string | null>(null);
  const [tmuxOpen, setTmuxOpen] = useState(false);
  const [takeoverPreset, setTakeoverPreset] = useState<ProjectInitialPreset | null>(null);

  const editingService = useMemo(
    () => (editingUnit ? (servicesQuery.data ?? []).find((s) => s.unitName === editingUnit) ?? null : null),
    [servicesQuery.data, editingUnit]
  );

  const [pendingAction, setPendingAction] = useState<{
    svc: SystemdServiceSummaryDto;
    action: 'start' | 'stop' | 'restart' | 'reload' | 'enable' | 'disable';
  } | null>(null);
  const [actionBusy, setActionBusy] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const filteredServices = useMemo(() => {
    const list = servicesQuery.data ?? [];
    const kw = search.trim().toLowerCase();
    return list.filter((s) => {
      if (stateFilter !== 'all' && s.activeState !== stateFilter) return false;
      if (kw && !s.unitName.toLowerCase().includes(kw) && !(s.description ?? '').toLowerCase().includes(kw)) {
        return false;
      }
      return true;
    });
  }, [servicesQuery.data, search, stateFilter]);

  const runServiceAction = async (
    svc: SystemdServiceSummaryDto,
    action: 'start' | 'stop' | 'restart' | 'reload' | 'enable' | 'disable',
    confirmName?: string
  ) => {
    setActionBusy(`${svc.unitName}:${action}`);
    setActionError(null);
    try {
      await systemdApi.action(selectedHostId, svc.unitName, action, confirmName);
      setPendingAction(null);
      await queryClient.invalidateQueries({ queryKey: ['systemd-services', selectedHostId] });
    } catch (err) {
      setActionError(err instanceof Error ? err.message : `执行 ${action} 失败`);
    } finally {
      setActionBusy(null);
    }
  };

  const handleActionClick = (svc: SystemdServiceSummaryDto, action: 'start' | 'stop' | 'restart' | 'reload' | 'enable' | 'disable') => {
    if (action === 'stop' || action === 'restart' || (svc.isProtected && action === 'disable')) {
      setPendingAction({ svc, action });
      return;
    }
    void runServiceAction(svc, action);
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold tracking-tight">systemd 服务管理与可视化配置</h1>
          <p className="text-sm text-slate-500 dark:text-slate-400 mt-1">
            自发现远端服务、可视化/Monaco 编辑校验 .service 文件、journalctl 日志排查与 tmux 一键迁移
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <CustomSelect<number>
            value={selectedHostId}
            onChange={(id) => {
              setSelectedHostId(id);
              setSearchParams({ hostId: String(id) });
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
            disabled={selectedHostId <= 0}
            onClick={() => setTmuxOpen(true)}
            className="inline-flex items-center gap-1.5 px-3.5 py-2 text-sm font-medium rounded-lg border border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400 hover:bg-indigo-500/20 disabled:opacity-40"
          >
            <TerminalSquare className="w-4 h-4" />
            tmux 迁移向导
          </button>

          <button
            type="button"
            disabled={selectedHostId <= 0}
            onClick={() => {
              setEditingUnit(null);
              setEditorOpen(true);
            }}
            className="inline-flex items-center gap-1.5 px-3.5 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-40"
          >
            <Plus className="w-4 h-4" />
            新建服务
          </button>
        </div>
      </div>

      {/* Filter Bar */}
      <div className="flex flex-wrap items-center justify-between gap-3 p-3 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60">
        <div className="flex items-center gap-2">
          <div className="flex rounded-lg border border-slate-200 dark:border-slate-700 p-0.5 bg-slate-100 dark:bg-slate-950">
            <button
              type="button"
              onClick={() => setScope('custom')}
              className={`px-3 py-1.5 text-xs font-medium rounded-md ${
                scope === 'custom' ? 'bg-white dark:bg-slate-800 text-indigo-600 dark:text-indigo-400 shadow-xs' : 'text-slate-500'
              }`}
            >
              用户自定义与关联服务
            </button>
            <button
              type="button"
              onClick={() => setScope('all')}
              className={`px-3 py-1.5 text-xs font-medium rounded-md ${
                scope === 'all' ? 'bg-white dark:bg-slate-800 text-indigo-600 dark:text-indigo-400 shadow-xs' : 'text-slate-500'
              }`}
            >
              全部系统服务
            </button>
          </div>

          <CustomSelect<'all' | 'active' | 'inactive' | 'failed'>
            size="sm"
            value={stateFilter}
            onChange={(val) => setStateFilter(val)}
            className="min-w-[148px]"
            options={[
              { value: 'all', label: '全部状态', dotClass: 'bg-indigo-500' },
              { value: 'active', label: 'Active (运行中)', dotClass: 'bg-emerald-500' },
              { value: 'inactive', label: 'Inactive (未运行)', dotClass: 'bg-slate-400' },
              { value: 'failed', label: 'Failed (异常)', dotClass: 'bg-rose-500' },
            ]}
          />
        </div>

        <div className="flex items-center gap-2">
          <div className="relative">
            <Search className="w-3.5 h-3.5 text-slate-400 absolute left-2.5 top-1/2 -translate-y-1/2" />
            <input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="搜索服务名或描述..."
              className="pl-8 pr-3 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 w-56"
            />
          </div>
          <button
            type="button"
            onClick={() => void servicesQuery.refetch()}
            className="p-2 rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
            title="刷新列表"
          >
            <RefreshCw className={`w-3.5 h-3.5 ${servicesQuery.isFetching ? 'animate-spin' : ''}`} />
          </button>
        </div>
      </div>

      {(actionError || servicesQuery.error) && (
        <div className="p-3.5 rounded-xl bg-rose-500/10 border border-rose-500/30 text-sm text-rose-500 flex justify-between">
          <span>{actionError || (servicesQuery.error instanceof Error ? servicesQuery.error.message : '读取远端服务失败')}</span>
          <button onClick={() => setActionError(null)} className="text-xs underline">关闭</button>
        </div>
      )}

      {/* Services Table */}
      <div className="rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 overflow-hidden">
        {selectedHostId <= 0 ? (
          <div className="p-12 text-center text-sm text-slate-400">请先添加远端服务器后再管理 systemd 服务。</div>
        ) : servicesQuery.isLoading ? (
          <div className="p-12 text-center text-sm text-slate-400 flex items-center justify-center gap-2">
            <Loader2 className="w-4 h-4 animate-spin" /> 正在自发现远端 systemd 服务...
          </div>
        ) : filteredServices.length === 0 ? (
          <div className="p-12 text-center text-sm text-slate-400">
            当前过滤条件下未发现服务。可切换至“全部系统服务”或点击右上角“新建服务 / tmux 迁移”。
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[700px] table-fixed text-sm">
              <thead>
                <tr className="text-left text-xs text-slate-500 bg-slate-50/70 dark:bg-slate-950/50 border-b border-slate-200 dark:border-slate-800">
                  <th className="py-3 px-3">服务 Unit</th>
                  <th className="py-3 px-2 w-12 text-center whitespace-nowrap">状态</th>
                  <th className="py-3 px-2 w-[72px] whitespace-nowrap">自启</th>
                  <th className="py-3 px-2 w-[92px] whitespace-nowrap">PID / 内存</th>
                  <th className="py-3 px-2.5 w-[332px] text-right whitespace-nowrap">生命周期控制与工具</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100 dark:divide-slate-800/70">
                {filteredServices.map((svc) => {
                  const isEnabled = svc.unitFileState === 'enabled';
                  return (
                    <tr key={svc.unitName} className="hover:bg-slate-50/60 dark:hover:bg-slate-800/30">
                      <td className="py-3 px-3">
                        <div className="flex items-center gap-1.5 min-w-0">
                          <span className="font-mono font-medium truncate" title={svc.unitName}>
                            {svc.unitName}
                          </span>
                          {svc.isProjectBound && (
                            <span className="px-1.5 py-0.5 text-[10px] rounded bg-indigo-500/15 text-indigo-500 shrink-0 whitespace-nowrap">
                              项目绑定
                            </span>
                          )}
                          {svc.isProtected && (
                            <span
                              className="inline-flex items-center gap-0.5 px-1.5 py-0.5 text-[10px] rounded bg-rose-500/10 text-rose-500 shrink-0 whitespace-nowrap"
                              title="受保护关键系统服务"
                            >
                              <ShieldAlert className="w-3 h-3" /> 核心保护
                            </span>
                          )}
                        </div>
                        {svc.description && (
                          <div className="text-xs text-slate-400 truncate mt-0.5" title={svc.description}>
                            {svc.description}
                          </div>
                        )}
                      </td>
                      <td className="py-3 px-2 text-center whitespace-nowrap">
                        <span
                          title={`${svc.activeState} (${svc.subState})`}
                          aria-label={`${svc.activeState} (${svc.subState})`}
                          className="inline-flex items-center justify-center relative group/status cursor-help p-1"
                        >
                          <span className={`w-2.5 h-2.5 rounded-full ${getServiceStatusDotClass(svc.activeState)}`} />
                          <span className="pointer-events-none opacity-0 group-hover/status:opacity-100 transition-opacity absolute left-1/2 -translate-x-1/2 bottom-full mb-1.5 px-2 py-1 rounded-md bg-slate-900 dark:bg-slate-800 text-white border border-slate-700 text-[11px] font-mono whitespace-nowrap shadow-lg z-20">
                            {svc.activeState} ({svc.subState})
                          </span>
                        </span>
                      </td>
                      <td className="py-3 px-2 font-mono text-xs text-slate-500 truncate" title={svc.unitFileState}>
                        {svc.unitFileState}
                      </td>
                      <td className="py-3 px-2 font-mono text-xs whitespace-nowrap">
                        {!svc.mainPid && !svc.memoryBytes ? (
                          <span className="text-slate-400">-</span>
                        ) : (
                          <div className="flex flex-col leading-tight">
                            <span className="text-slate-600 dark:text-slate-300 truncate">
                              {svc.mainPid ? `PID ${svc.mainPid}` : 'PID -'}
                            </span>
                            <span className="text-[11px] text-slate-400 mt-0.5 truncate">
                              {svc.memoryBytes ? formatBytes(svc.memoryBytes) : '-'}
                            </span>
                          </div>
                        )}
                      </td>
                      <td className="py-3 px-2.5">
                        <div className="flex items-center justify-end whitespace-nowrap">
                          <div className="flex items-center gap-0.5">
                            {svc.activeState !== 'active' ? (
                              <button
                                type="button"
                                disabled={Boolean(actionBusy)}
                                onClick={() => handleActionClick(svc, 'start')}
                                className="p-1.5 rounded-lg text-emerald-500 hover:bg-emerald-500/10"
                                title="启动 (Start)"
                              >
                                <Play className="w-4 h-4" />
                              </button>
                            ) : (
                              <button
                                type="button"
                                disabled={Boolean(actionBusy)}
                                onClick={() => handleActionClick(svc, 'stop')}
                                className="p-1.5 rounded-lg text-rose-500 hover:bg-rose-500/10"
                                title="停止 (Stop)"
                              >
                                <Square className="w-4 h-4" />
                              </button>
                            )}

                            <button
                              type="button"
                              disabled={Boolean(actionBusy)}
                              onClick={() => handleActionClick(svc, 'restart')}
                              className="p-1.5 rounded-lg text-amber-500 hover:bg-amber-500/10"
                              title="重启 (Restart)"
                            >
                              <RotateCw className="w-4 h-4" />
                            </button>

                            <button
                              type="button"
                              disabled={Boolean(actionBusy)}
                              onClick={() => handleActionClick(svc, 'reload')}
                              className="p-1.5 rounded-lg text-sky-500 hover:bg-sky-500/10"
                              title="重载配置 (Reload)"
                            >
                              <RefreshCcw className="w-4 h-4" />
                            </button>

                            <button
                              type="button"
                              disabled={Boolean(actionBusy)}
                              onClick={() => handleActionClick(svc, isEnabled ? 'disable' : 'enable')}
                              className={`p-1.5 rounded-lg ${
                                isEnabled ? 'text-indigo-500 hover:bg-indigo-500/10' : 'text-slate-400 hover:bg-slate-200 dark:hover:bg-slate-800'
                              }`}
                              title={isEnabled ? '取消开机自启 (Disable)' : '开启开机自启 (Enable)'}
                            >
                              {isEnabled ? <Power className="w-4 h-4" /> : <PowerOff className="w-4 h-4" />}
                            </button>
                          </div>

                          <div className="flex items-center gap-1 ml-1.5">
                            <button
                              type="button"
                              onClick={() => openJournal(selectedHostId, svc.unitName)}
                              className="inline-flex items-center gap-1 px-1.5 py-1 text-xs rounded-lg border border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 whitespace-nowrap"
                              title="查看 journalctl 日志"
                            >
                              <FileText className="w-3.5 h-3.5" />
                              日志
                            </button>

                            <button
                              type="button"
                              onClick={() => {
                                setEditingUnit(svc.unitName);
                                setEditorOpen(true);
                              }}
                              className="inline-flex items-center gap-1 px-1.5 py-1 text-xs rounded-lg border border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 whitespace-nowrap"
                              title="编辑 .service 配置"
                            >
                              <Pencil className="w-3.5 h-3.5" />
                              编辑
                            </button>

                            {svc.isProtected || svc.isProjectBound ? (
                              <button
                                type="button"
                                disabled
                                className="inline-flex items-center gap-1 px-1.5 py-1 text-xs rounded-lg border border-slate-200 dark:border-slate-700 text-slate-400 dark:text-slate-500 opacity-60 cursor-not-allowed whitespace-nowrap"
                                title={
                                  svc.isProtected
                                    ? '核心保护服务不支持纳管'
                                    : `已绑定发布项目${svc.boundProjectNames?.length ? `（${svc.boundProjectNames.join('、')}）` : ''}，不允许重复纳管`
                                }
                              >
                                <FolderPlus className="w-3.5 h-3.5" />
                                纳管
                              </button>
                            ) : (
                              <button
                                type="button"
                                onClick={() =>
                                  setTakeoverPreset({
                                    hostId: selectedHostId,
                                    name: svc.unitName.replace(/\.service$/i, ''),
                                    remoteWorkDir: svc.workingDirectory || '/var/www/',
                                    boundServiceUnit: svc.unitName,
                                  })
                                }
                                className="inline-flex items-center gap-1 px-1.5 py-1 text-xs rounded-lg border border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400 hover:bg-indigo-500/20 whitespace-nowrap"
                                title="基于此服务创建发布项目进行无缝增量纳管"
                              >
                                <FolderPlus className="w-3.5 h-3.5" />
                                纳管
                              </button>
                            )}
                          </div>
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {selectedHostId > 0 && (
        <>
          <SystemdEditorModal
            open={editorOpen}
            hostId={selectedHostId}
            initialUnitName={editingUnit}
            initialIsProtected={editingService?.isProtected}
            initialIsCustom={editingService?.isCustom}
            onClose={() => setEditorOpen(false)}
            onSaved={() => void queryClient.invalidateQueries({ queryKey: ['systemd-services', selectedHostId] })}
            onDeleted={() => {
              void queryClient.invalidateQueries({ queryKey: ['systemd-services', selectedHostId] });
              void queryClient.invalidateQueries({ queryKey: ['projects'] });
              void queryClient.invalidateQueries({ queryKey: ['project'] });
            }}
          />

          <TmuxMigrationModal
            open={tmuxOpen}
            hostId={selectedHostId}
            onClose={() => setTmuxOpen(false)}
            onMigrated={() => void queryClient.invalidateQueries({ queryKey: ['systemd-services', selectedHostId] })}
          />

          <ProjectFormModal
            open={takeoverPreset !== null}
            initialPreset={takeoverPreset}
            onClose={() => setTakeoverPreset(null)}
            onSaved={(saved) => {
              void queryClient.invalidateQueries({ queryKey: ['systemd-services', selectedHostId] });
              navigate(`/projects/${saved.id}`);
            }}
          />
        </>
      )}

      <ConfirmModal
        open={Boolean(pendingAction)}
        title={
          pendingAction?.svc.isProtected && (pendingAction.action === 'stop' || pendingAction.action === 'disable')
            ? `高危警告：操作受保护关键服务 [${pendingAction.svc.unitName}]`
            : `确认 ${pendingAction?.action} 服务 [${pendingAction?.svc.unitName}]`
        }
        description={
          pendingAction?.svc.isProtected && (pendingAction.action === 'stop' || pendingAction.action === 'disable')
            ? `[${pendingAction.svc.unitName}] 属于关键系统服务，停止或禁用可能导致 SSH 断连或系统不可用！请确认无误后输入完整服务名执行。`
            : `确定要对服务 [${pendingAction?.svc.unitName}] 执行 ${pendingAction?.action} 操作吗？`
        }
        confirmLabel={`确认执行 ${pendingAction?.action ?? ''}`}
        danger={pendingAction?.action === 'stop' || pendingAction?.action === 'disable'}
        requireTypedText={
          pendingAction?.svc.isProtected && (pendingAction.action === 'stop' || pendingAction.action === 'disable')
            ? pendingAction.svc.unitName
            : undefined
        }
        loading={Boolean(actionBusy)}
        onCancel={() => setPendingAction(null)}
        onConfirm={() => {
          if (pendingAction) {
            void runServiceAction(pendingAction.svc, pendingAction.action, pendingAction.svc.unitName);
          }
        }}
      />
    </div>
  );
}
