import { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useSearchParams } from 'react-router-dom';
import {
  AlertTriangle,
  ArrowRight,
  Check,
  CheckCircle2,
  ChevronDown,
  ChevronUp,
  Clock,
  Copy,
  Download,
  FlaskConical,
  Globe,
  List,
  Loader2,
  Pencil,
  Play,
  Plus,
  RefreshCw,
  Search,
  Server,
  Settings,
  ShieldAlert,
  ShieldCheck,
  Terminal,
  Trash2,
  Wrench,
  X,
  XCircle,
} from 'lucide-react';
import { certbotApi, hostsApi } from '../api/client';
import type { CertbotCertificateDto, CertbotCommandResultDto } from '../api/types';
import { ConfirmModal } from '../components/ConfirmModal';
import { CustomSelect } from '../components/CustomSelect';

const MAX_VISIBLE_UNCOVERED_BANNER = 8;

const DOMAIN_BADGE_CLASS =
  'px-2 py-0.5 text-xs font-mono rounded-md bg-slate-100 dark:bg-slate-800 text-slate-700 dark:text-slate-200 border border-slate-200 dark:border-slate-700 shrink-0';

/**
 * Renders certificate domains on a single line when they fit the cell width,
 * collapsing to a "查看全部域名 (x)" button if they would wrap or overflow.
 */
function CertificateDomainsCell({
  domains,
  onViewAll,
}: {
  domains: string[];
  onViewAll: () => void;
}) {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const measureRef = useRef<HTMLDivElement | null>(null);
  const [isOverflowing, setIsOverflowing] = useState(false);

  useLayoutEffect(() => {
    const container = containerRef.current;
    const measure = measureRef.current;
    if (!container || !measure) return;

    const checkOverflow = () => {
      // +1px tolerance for sub-pixel rounding
      setIsOverflowing(measure.scrollWidth > container.clientWidth + 1);
    };

    checkOverflow();

    const observer = new ResizeObserver(checkOverflow);
    observer.observe(container);
    return () => observer.disconnect();
  }, [domains]);

  if (domains.length === 0) {
    return <span className="text-xs text-slate-400">-</span>;
  }

  return (
    <div ref={containerRef} className="relative w-full min-w-0 flex items-center overflow-hidden">
      {/* Hidden single-line measurement container so table column width is unaffected */}
      <div
        ref={measureRef}
        aria-hidden="true"
        className="absolute left-0 top-0 invisible pointer-events-none flex items-center gap-1.5 whitespace-nowrap"
      >
        {domains.map((domain) => (
          <span key={domain} className={DOMAIN_BADGE_CLASS}>
            {domain}
          </span>
        ))}
      </div>

      {isOverflowing ? (
        <button
          type="button"
          onClick={onViewAll}
          className="inline-flex items-center gap-1 px-2 py-0.5 text-xs font-medium rounded-md border border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400 hover:bg-indigo-500/20 transition-colors whitespace-nowrap"
          title={`查看并搜索全部 ${domains.length} 个域名`}
        >
          <List className="w-3 h-3" />
          查看全部域名 ({domains.length})
        </button>
      ) : (
        <div className="flex items-center gap-1.5 whitespace-nowrap">
          {domains.map((domain) => (
            <span key={domain} className={DOMAIN_BADGE_CLASS}>
              {domain}
            </span>
          ))}
        </div>
      )}
    </div>
  );
}

function splitDomainInput(raw: string): string[] {
  return raw
    .split(/[\s,;]+/)
    .map((s) => s.trim().replace(/^https?:\/\//i, '').replace(/\/.*$/, '').toLowerCase())
    .filter(Boolean);
}

function getTimerBadge(state?: string | null, unitName?: string | null): { label: string; className: string } {
  const unitLabel = unitName || 'certbot.timer';
  switch (state) {
    case 'active':
      return {
        label: `${unitLabel} 运行中`,
        className: 'bg-emerald-500/15 text-emerald-600 dark:text-emerald-400 border-emerald-500/30',
      };
    case 'cron':
      return {
        label: 'cron 自动续期已启用',
        className: 'bg-emerald-500/15 text-emerald-600 dark:text-emerald-400 border-emerald-500/30',
      };
    case 'enabled':
      return {
        label: `${unitLabel} 已启用 (待触发)`,
        className: 'bg-sky-500/15 text-sky-600 dark:text-sky-400 border-sky-500/30',
      };
    case 'inactive':
      return {
        label: '未检测到自动续期激活',
        className: 'bg-amber-500/15 text-amber-600 dark:text-amber-400 border-amber-500/30',
      };
    default:
      return {
        label: state || '未知',
        className: 'bg-slate-500/15 text-slate-500 border-slate-500/30',
      };
  }
}

export function CertbotPage() {
  const navigate = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();
  const queryClient = useQueryClient();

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
    queryKey: ['certbot-overview', selectedHostId],
    queryFn: () => certbotApi.overview(selectedHostId),
    enabled: selectedHostId > 0,
    retry: false,
  });

  const overview = overviewQuery.data;

  const [busyAction, setBusyAction] = useState<string | null>(null);
  const [pageError, setPageError] = useState<string | null>(null);
  const [commandResult, setCommandResult] = useState<CertbotCommandResultDto | null>(null);
  const [copiedText, setCopiedText] = useState<string | null>(null);

  // Issue / Edit modal state
  const [modalOpen, setModalOpen] = useState(false);
  const [editingCert, setEditingCert] = useState<CertbotCertificateDto | null>(null);
  const [mode, setMode] = useState<'nginx' | 'nginx-certonly' | 'webroot' | 'standalone'>('nginx');
  const [domains, setDomains] = useState<string[]>([]);
  const [domainInput, setDomainInput] = useState('');
  const [certName, setCertName] = useState('');
  const [webrootPath, setWebrootPath] = useState('/var/www/html');
  const [email, setEmail] = useState('');
  const [staging, setStaging] = useState(false);
  const [forceRenewal, setForceRenewal] = useState(false);
  const [modalError, setModalError] = useState<string | null>(null);
  const [nginxDomainFilter, setNginxDomainFilter] = useState<'uncovered' | 'all'>('uncovered');
  const [nginxDomainSearch, setNginxDomainSearch] = useState('');

  // View all domains modal & uncovered banner expand state
  const [viewingDomainsCert, setViewingDomainsCert] = useState<CertbotCertificateDto | null>(null);
  const [domainModalSearch, setDomainModalSearch] = useState('');
  const [uncoveredBannerExpanded, setUncoveredBannerExpanded] = useState(false);

  // Delete confirm modal state
  const [deleteTarget, setDeleteTarget] = useState<CertbotCertificateDto | null>(null);
  const [revokeBeforeDelete, setRevokeBeforeDelete] = useState(false);

  // Install Certbot panel state
  const [installMethod, setInstallMethod] = useState<'apt' | 'snap'>('apt');
  const [installIncludeNginx, setInstallIncludeNginx] = useState(true);
  const [installEnableAutoRenew, setInstallEnableAutoRenew] = useState(true);

  useEffect(() => {
    if (!overview) return;
    if (!overview.hasApt && overview.hasSnap) {
      setInstallMethod('snap');
    } else if (overview.hasApt) {
      setInstallMethod('apt');
    }
  }, [overview?.hasApt, overview?.hasSnap]);

  // Auto-renew config modal state
  const [autoRenewModalOpen, setAutoRenewModalOpen] = useState(false);
  const [arEnabled, setArEnabled] = useState(true);
  const [arPreset, setArPreset] = useState<'twice-daily' | 'daily' | 'weekly' | 'custom'>('twice-daily');
  const [arCustomCalendar, setArCustomCalendar] = useState('*-*-* 00,12:00:00');
  const [arDelayMinutes, setArDelayMinutes] = useState(60);
  const [arDeployHook, setArDeployHook] = useState('');
  const [arRunDryRun, setArRunDryRun] = useState(false);
  const [arModalError, setArModalError] = useState<string | null>(null);

  const coveredDomainsMap = useMemo(() => {
    const map = new Map<string, string>();
    for (const cert of overview?.certificates ?? []) {
      for (const d of cert.domains) {
        map.set(d.toLowerCase(), cert.certName);
      }
    }
    return map;
  }, [overview?.certificates]);

  const uncoveredNginxDomains = useMemo(() => {
    return (overview?.nginxServerNames ?? []).filter((d) => !coveredDomainsMap.has(d.toLowerCase()));
  }, [overview?.nginxServerNames, coveredDomainsMap]);

  const modalUncoveredNginxDomains = useMemo(() => {
    const all = overview?.nginxServerNames ?? [];
    if (!editingCert) {
      return all.filter((d) => !coveredDomainsMap.has(d.toLowerCase()));
    }
    return all.filter((d) => {
      const coveredBy = coveredDomainsMap.get(d.toLowerCase());
      return !coveredBy || coveredBy === editingCert.certName;
    });
  }, [overview?.nginxServerNames, coveredDomainsMap, editingCert]);

  const modalCandidatePool = useMemo(() => {
    return nginxDomainFilter === 'uncovered' ? modalUncoveredNginxDomains : (overview?.nginxServerNames ?? []);
  }, [nginxDomainFilter, modalUncoveredNginxDomains, overview?.nginxServerNames]);

  const filteredModalNginxDomains = useMemo(() => {
    const kw = nginxDomainSearch.trim().toLowerCase();
    if (!kw) return modalCandidatePool;
    return modalCandidatePool.filter((d) => d.toLowerCase().includes(kw));
  }, [modalCandidatePool, nginxDomainSearch]);

  const filteredViewingCertDomains = useMemo(() => {
    if (!viewingDomainsCert) return [];
    const kw = domainModalSearch.trim().toLowerCase();
    if (!kw) return viewingDomainsCert.domains;
    return viewingDomainsCert.domains.filter((d) => d.toLowerCase().includes(kw));
  }, [viewingDomainsCert, domainModalSearch]);

  const expiringOrInvalidCount = useMemo(() => {
    return (overview?.certificates ?? []).filter(
      (c) => !c.isValid || (c.daysRemaining !== null && c.daysRemaining !== undefined && c.daysRemaining <= 30)
    ).length;
  }, [overview?.certificates]);

  const previewFinalDomains = useMemo(() => {
    const pending = splitDomainInput(domainInput);
    const mergedSet = new Set(domains.map((d) => d.toLowerCase()));
    const result = [...domains];
    for (const d of pending) {
      if (!mergedSet.has(d)) {
        mergedSet.add(d);
        result.push(d);
      }
    }
    return result;
  }, [domains, domainInput]);

  const missingNginxDomains = useMemo(() => {
    if (mode !== 'nginx' || !overview?.nginxInstalled) {
      return [];
    }
    const configured = new Set((overview.nginxServerNames ?? []).map((d) => d.toLowerCase()));
    return previewFinalDomains.filter((d) => !configured.has(d.toLowerCase()));
  }, [mode, overview?.nginxInstalled, overview?.nginxServerNames, previewFinalDomains]);

  const handleCopy = async (text: string) => {
    try {
      await navigator.clipboard.writeText(text);
      setCopiedText(text);
      setTimeout(() => setCopiedText((prev) => (prev === text ? null : prev)), 1800);
    } catch {
      // ignore clipboard errors
    }
  };

  const openCreateModal = (prefillDomains: string[] = []) => {
    setEditingCert(null);
    setMode(overview?.nginxInstalled === false ? 'webroot' : 'nginx');
    setDomains(prefillDomains);
    setDomainInput('');
    setCertName('');
    setWebrootPath('/var/www/html');
    setEmail(overview?.defaultEmail ?? '');
    setStaging(false);
    setForceRenewal(false);
    setModalError(null);
    setNginxDomainFilter('uncovered');
    setNginxDomainSearch('');
    setModalOpen(true);
  };

  const openEditModal = (cert: CertbotCertificateDto) => {
    setEditingCert(cert);
    setMode(overview?.nginxInstalled === false ? 'webroot' : 'nginx');
    setDomains([...cert.domains]);
    setDomainInput('');
    setCertName(cert.certName);
    setWebrootPath('/var/www/html');
    setEmail(overview?.defaultEmail ?? '');
    setStaging(false);
    setForceRenewal(false);
    setModalError(null);
    setNginxDomainFilter('uncovered');
    setNginxDomainSearch('');
    setModalOpen(true);
  };

  const addDomainsFromText = (raw: string) => {
    const parsed = splitDomainInput(raw);
    if (parsed.length === 0) return;
    setDomains((prev) => {
      const existing = new Set(prev.map((d) => d.toLowerCase()));
      const next = [...prev];
      for (const d of parsed) {
        if (!existing.has(d)) {
          existing.add(d);
          next.push(d);
        }
      }
      return next;
    });
    setDomainInput('');
  };

  const applyCommandResult = (res: CertbotCommandResultDto) => {
    setCommandResult(res);
    if (res.updatedOverview) {
      queryClient.setQueryData(['certbot-overview', selectedHostId], res.updatedOverview);
    } else {
      void queryClient.invalidateQueries({ queryKey: ['certbot-overview', selectedHostId] });
    }
  };

  const handleSubmitModal = async () => {
    const finalDomains = previewFinalDomains;

    if (finalDomains.length === 0) {
      setModalError('请至少添加一个域名。');
      return;
    }

    if (mode === 'webroot' && !webrootPath.trim().startsWith('/')) {
      setModalError('Webroot 模式需要填写远端绝对路径（例如 /var/www/html）。');
      return;
    }

    let expandExisting = false;
    if (editingCert) {
      const finalLower = new Set(finalDomains.map((d) => d.toLowerCase()));
      const allOldKept = editingCert.domains.every((d) => finalLower.has(d.toLowerCase()));
      expandExisting = allOldKept && finalDomains.length > editingCert.domains.length;
    }

    setBusyAction('issue');
    setModalError(null);
    setPageError(null);
    try {
      const res = await certbotApi.issue(selectedHostId, {
        domains: finalDomains,
        mode,
        certName: editingCert ? editingCert.certName : certName.trim() || null,
        webrootPath: mode === 'webroot' ? webrootPath.trim() : null,
        email: email.trim() || null,
        staging,
        expandExisting,
        forceRenewal,
      });
      applyCommandResult(res);
      if (res.success || res.certificateSaved) {
        setModalOpen(false);
      } else {
        setModalError(res.hint || 'Certbot 命令返回失败，请关闭弹窗或查看下方执行输出排查原因。');
      }
    } catch (err) {
      setModalError(err instanceof Error ? err.message : '执行 Certbot 签发失败');
    } finally {
      setBusyAction(null);
    }
  };

  const handleInstallCertificate = async (targetCertName: string) => {
    setBusyAction(`install-cert:${targetCertName}`);
    setPageError(null);
    try {
      const res = await certbotApi.installCertificate(selectedHostId, targetCertName, {
        installer: 'nginx',
      });
      applyCommandResult(res);
    } catch (err) {
      setPageError(err instanceof Error ? err.message : '执行 Certbot 安装到 Nginx 失败');
    } finally {
      setBusyAction(null);
    }
  };

  const handleRenew = async (dryRun: boolean, targetCertName?: string) => {
    setBusyAction(dryRun ? 'renew-dry' : targetCertName ? `renew:${targetCertName}` : 'renew');
    setPageError(null);
    try {
      const res = await certbotApi.renew(selectedHostId, {
        dryRun,
        certName: targetCertName ?? null,
      });
      applyCommandResult(res);
    } catch (err) {
      setPageError(err instanceof Error ? err.message : '执行 Certbot 续期失败');
    } finally {
      setBusyAction(null);
    }
  };

  const handleDeleteConfirm = async () => {
    if (!deleteTarget) return;
    setBusyAction(`delete:${deleteTarget.certName}`);
    setPageError(null);
    try {
      const res = await certbotApi.deleteCertificate(
        selectedHostId,
        deleteTarget.certName,
        deleteTarget.certName,
        revokeBeforeDelete
      );
      applyCommandResult(res);
      setDeleteTarget(null);
    } catch (err) {
      setPageError(err instanceof Error ? err.message : '删除证书失败');
      setDeleteTarget(null);
    } finally {
      setBusyAction(null);
    }
  };

  const handleInstallCertbot = async () => {
    setBusyAction('install');
    setPageError(null);
    try {
      const res = await certbotApi.install(selectedHostId, {
        method: installMethod,
        includeNginxPlugin: installIncludeNginx,
        enableAutoRenew: installEnableAutoRenew,
      });
      applyCommandResult(res);
      if (!res.success) {
        setPageError('Certbot 安装命令返回非零退出码，请查看下方输出日志排查原因。');
      }
    } catch (err) {
      setPageError(err instanceof Error ? err.message : '一键安装 Certbot 失败');
    } finally {
      setBusyAction(null);
    }
  };

  const openAutoRenewModal = () => {
    const schedule = (overview?.autoRenewSchedule ?? '').trim();
    if (!schedule || schedule.includes('00,12:00:00') || (schedule.includes('00:00:00') && schedule.includes('12:00:00'))) {
      setArPreset('twice-daily');
      setArCustomCalendar('*-*-* 00,12:00:00');
    } else if (schedule === '*-*-* 03:00:00') {
      setArPreset('daily');
      setArCustomCalendar(schedule);
    } else if (schedule.toLowerCase() === 'mon *-*-* 03:00:00') {
      setArPreset('weekly');
      setArCustomCalendar(schedule);
    } else {
      setArPreset('custom');
      setArCustomCalendar(schedule);
    }

    setArEnabled(true);
    setArDelayMinutes(overview?.autoRenewDelayMinutes ?? 60);
    setArDeployHook(overview?.autoRenewDeployHook ?? (overview?.nginxInstalled ? 'systemctl reload nginx' : ''));
    setArRunDryRun(false);
    setArModalError(null);
    setAutoRenewModalOpen(true);
  };

  const handleQuickActivateAutoRenew = async () => {
    setBusyAction('auto-renew');
    setPageError(null);
    try {
      const res = await certbotApi.configureAutoRenew(selectedHostId, {
        enabled: true,
        schedulePreset: 'twice-daily',
        customOnCalendar: null,
        randomizedDelayMinutes: 60,
        deployHookCommand: overview?.autoRenewDeployHook ?? (overview?.nginxInstalled ? 'systemctl reload nginx' : null),
        runDryRunAfterSave: false,
      });
      applyCommandResult(res);
      if (!res.success) {
        setPageError('激活自动续期失败，请查看下方输出日志排查原因。');
      }
    } catch (err) {
      setPageError(err instanceof Error ? err.message : '激活自动续期失败');
    } finally {
      setBusyAction(null);
    }
  };

  const handleSubmitAutoRenewModal = async () => {
    if (arEnabled && arPreset === 'custom' && !arCustomCalendar.trim()) {
      setArModalError('请输入 systemd OnCalendar 表达式。');
      return;
    }

    setBusyAction('auto-renew');
    setArModalError(null);
    setPageError(null);
    try {
      const res = await certbotApi.configureAutoRenew(selectedHostId, {
        enabled: arEnabled,
        schedulePreset: arPreset,
        customOnCalendar: arPreset === 'custom' ? arCustomCalendar.trim() : null,
        randomizedDelayMinutes: Math.max(0, Math.min(720, Number(arDelayMinutes) || 0)),
        deployHookCommand: arDeployHook.trim() || null,
        runDryRunAfterSave: arEnabled && arRunDryRun,
      });
      applyCommandResult(res);
      if (res.success) {
        setAutoRenewModalOpen(false);
      } else {
        setArModalError('更新自动续期配置失败，请关闭弹窗或查看下方执行输出排查原因。');
      }
    } catch (err) {
      setArModalError(err instanceof Error ? err.message : '配置自动续期失败');
    } finally {
      setBusyAction(null);
    }
  };

  const timerBadge = getTimerBadge(overview?.autoRenewTimerState, overview?.autoRenewUnitName);
  const isAutoRenewActive =
    overview?.autoRenewTimerState === 'active' || overview?.autoRenewTimerState === 'cron';
  const installPreviewCommand =
    installMethod === 'apt'
      ? `sudo apt update && sudo apt install -y ${installIncludeNginx ? 'certbot python3-certbot-nginx' : 'certbot'}${
          installEnableAutoRenew ? ' && sudo systemctl enable --now certbot.timer' : ''
        }`
      : `sudo snap install --classic certbot && sudo ln -sf /snap/bin/certbot /usr/bin/certbot${
          installEnableAutoRenew ? ' && sudo systemctl enable --now snap.certbot.renew.timer' : ''
        }`;

  return (
    <div className="space-y-6">
      {/* Page Header */}
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold tracking-tight">Certbot 证书与域名管理</h1>
          <p className="text-sm text-slate-500 dark:text-slate-400 mt-1">
            管理远端 Ubuntu Let&apos;s Encrypt 证书、快速为新项目新增/编辑域名、执行续期演练与清理旧证书
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <CustomSelect<number>
            value={selectedHostId}
            onChange={(id) => {
              setSelectedHostId(id);
              setSearchParams({ hostId: String(id) });
              setCommandResult(null);
              setPageError(null);
              setUncoveredBannerExpanded(false);
              setViewingDomainsCert(null);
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
            disabled={selectedHostId <= 0 || !overview?.installed || Boolean(busyAction)}
            onClick={() => void handleRenew(true)}
            className="inline-flex items-center gap-1.5 px-3 py-2 text-sm font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
            title="运行 certbot renew --dry-run 验证续期链路是否畅通"
          >
            {busyAction === 'renew-dry' ? (
              <Loader2 className="w-4 h-4 animate-spin" />
            ) : (
              <FlaskConical className="w-4 h-4 text-sky-500" />
            )}
            续期演练
          </button>

          <button
            type="button"
            disabled={selectedHostId <= 0 || !overview?.installed || Boolean(busyAction)}
            onClick={() => void handleRenew(false)}
            className="inline-flex items-center gap-1.5 px-3 py-2 text-sm font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
            title="运行 certbot renew 检查并续期临近到期证书"
          >
            <RefreshCw className={`w-4 h-4 text-emerald-500 ${busyAction === 'renew' ? 'animate-spin' : ''}`} />
            立即续期
          </button>

          <button
            type="button"
            disabled={selectedHostId <= 0 || !overview?.installed || Boolean(busyAction)}
            onClick={() => openCreateModal()}
            className="inline-flex items-center gap-1.5 px-3.5 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-40"
          >
            <Plus className="w-4 h-4" />
            新增证书
          </button>

          <button
            type="button"
            disabled={selectedHostId <= 0 || overviewQuery.isFetching}
            onClick={() => void overviewQuery.refetch()}
            className="p-2 rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
            title="刷新 Certbot 状态"
          >
            <RefreshCw className={`w-4 h-4 ${overviewQuery.isFetching ? 'animate-spin' : ''}`} />
          </button>
        </div>
      </div>

      {/* Errors */}
      {(pageError || overviewQuery.error) && (
        <div className="p-3.5 rounded-xl bg-rose-500/10 border border-rose-500/30 text-sm text-rose-500 flex items-center justify-between gap-3">
          <span>
            {pageError ||
              (overviewQuery.error instanceof Error ? overviewQuery.error.message : '探测远端 Certbot 状态失败')}
          </span>
          <button type="button" onClick={() => setPageError(null)} className="text-xs underline shrink-0">
            关闭
          </button>
        </div>
      )}

      {/* Main Content */}
      {selectedHostId <= 0 ? (
        <div className="rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 p-12 text-center text-sm text-slate-400">
          请先添加远端服务器后再管理 Certbot 证书。
        </div>
      ) : overviewQuery.isLoading ? (
        <div className="rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 p-12 text-center text-sm text-slate-400 flex items-center justify-center gap-2">
          <Loader2 className="w-4 h-4 animate-spin" /> 正在连接远端服务器检测 Certbot 与证书状态...
        </div>
      ) : overview ? (
        <>
          {/* Overview Cards */}
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
            <div className="p-4 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60">
              <div className="flex items-center justify-between text-xs text-slate-500 dark:text-slate-400">
                <span>Certbot 组件</span>
                <ShieldCheck className="w-4 h-4 text-indigo-500" />
              </div>
              <div className="mt-2 flex items-center gap-2">
                <span
                  className={`px-2 py-0.5 text-xs font-medium rounded-full border ${
                    overview.installed
                      ? 'bg-emerald-500/15 text-emerald-600 dark:text-emerald-400 border-emerald-500/30'
                      : 'bg-amber-500/15 text-amber-600 dark:text-amber-400 border-amber-500/30'
                  }`}
                >
                  {overview.installed ? '已安装' : '未安装'}
                </span>
              </div>
              <div className="mt-1.5 text-xs font-mono text-slate-500 truncate" title={overview.version ?? ''}>
                {overview.version || '尚未检测到 certbot 命令'}
              </div>
            </div>

            <div className="p-4 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60">
              <div className="flex items-center justify-between text-xs text-slate-500 dark:text-slate-400">
                <span>Nginx 环境探测</span>
                <Globe className="w-4 h-4 text-sky-500" />
              </div>
              <div className="mt-2 text-lg font-bold">
                {overview.nginxInstalled ? `已发现 ${overview.nginxServerNames.length} 个域名` : '未检测到 Nginx'}
              </div>
              <div className="mt-1 text-xs text-slate-500">
                {uncoveredNginxDomains.length > 0
                  ? `${uncoveredNginxDomains.length} 个 server_name 尚未签发证书`
                  : overview.nginxInstalled
                  ? '探测到的 server_name 均已覆盖'
                  : '可使用 webroot / standalone 模式签发'}
              </div>
            </div>

            <div className="p-4 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 flex flex-col justify-between">
              <div>
                <div className="flex items-center justify-between text-xs text-slate-500 dark:text-slate-400">
                  <span>自动续期调度</span>
                  <Clock className="w-4 h-4 text-emerald-500" />
                </div>
                <div className="mt-2 flex flex-wrap items-center gap-1.5">
                  <span className={`inline-flex px-2 py-0.5 text-xs font-medium rounded-full border ${timerBadge.className}`}>
                    {overview.installed ? timerBadge.label : '未安装'}
                  </span>
                  {overview.installed && overview.autoRenewDeployHook && (
                    <span
                      className="inline-flex px-1.5 py-0.5 text-[10px] font-medium rounded border border-indigo-500/30 bg-indigo-500/10 text-indigo-500"
                      title={`续期钩子: ${overview.autoRenewDeployHook}`}
                    >
                      Hook 已配置
                    </span>
                  )}
                </div>
                <div
                  className="mt-1.5 text-xs font-mono text-slate-500 truncate"
                  title={overview.autoRenewNextTrigger ?? overview.autoRenewSchedule ?? ''}
                >
                  {overview.autoRenewNextTrigger
                    ? `下次触发: ${overview.autoRenewNextTrigger}`
                    : overview.autoRenewSchedule
                    ? `调度规则: ${overview.autoRenewSchedule}`
                    : '无计划触发时间'}
                </div>
              </div>

              {overview.installed && (
                <div className="mt-2.5 pt-2 border-t border-slate-100 dark:border-slate-800/80 flex items-center gap-1.5">
                  {!isAutoRenewActive && (
                    <button
                      type="button"
                      disabled={Boolean(busyAction)}
                      onClick={() => void handleQuickActivateAutoRenew()}
                      className="inline-flex items-center gap-1 px-2.5 py-1 text-xs font-medium rounded-md bg-emerald-600 text-white hover:bg-emerald-500 disabled:opacity-40"
                      title="立即启用每天两次自动续期定时器（含 Nginx 重载钩子）"
                    >
                      {busyAction === 'auto-renew' ? (
                        <Loader2 className="w-3 h-3 animate-spin" />
                      ) : (
                        <Play className="w-3 h-3" />
                      )}
                      一键激活
                    </button>
                  )}
                  <button
                    type="button"
                    disabled={Boolean(busyAction)}
                    onClick={openAutoRenewModal}
                    className="inline-flex items-center gap-1 px-2.5 py-1 text-xs font-medium rounded-md border border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40"
                    title="配置自动续期周期、随机延迟及续期后重载钩子"
                  >
                    <Settings className="w-3 h-3" />
                    {isAutoRenewActive ? '配置续期' : '配置'}
                  </button>
                </div>
              )}
            </div>

            <div className="p-4 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60">
              <div className="flex items-center justify-between text-xs text-slate-500 dark:text-slate-400">
                <span>托管证书统计</span>
                <ShieldAlert className="w-4 h-4 text-amber-500" />
              </div>
              <div className="mt-2 flex items-baseline gap-2">
                <span className="text-2xl font-bold">{overview.certificates.length}</span>
                <span className="text-xs text-slate-500">张证书</span>
              </div>
              <div className="mt-1 text-xs text-slate-500">
                {expiringOrInvalidCount > 0 ? (
                  <span className="text-amber-500 font-medium">{expiringOrInvalidCount} 张需关注（≤30天或异常）</span>
                ) : (
                  '所有证书状态健康'
                )}
              </div>
            </div>
          </div>

          {/* Not Installed Guidance & One-Click Install */}
          {!overview.installed && (
            <div className="p-4 rounded-xl border border-amber-500/30 bg-amber-500/10 space-y-3">
              <div className="flex flex-wrap items-center justify-between gap-3">
                <div className="flex items-center gap-2 text-sm font-semibold text-amber-600 dark:text-amber-400">
                  <AlertTriangle className="w-4 h-4" />
                  <span>目标服务器尚未安装 Certbot</span>
                </div>

                <button
                  type="button"
                  disabled={Boolean(busyAction)}
                  onClick={() => void handleInstallCertbot()}
                  className="inline-flex items-center gap-1.5 px-4 py-2 text-xs font-semibold rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50 shadow-xs"
                >
                  {busyAction === 'install' ? (
                    <Loader2 className="w-3.5 h-3.5 animate-spin" />
                  ) : (
                    <Download className="w-3.5 h-3.5" />
                  )}
                  {busyAction === 'install' ? '正在远端安装...' : '一键安装 Certbot'}
                </button>
              </div>

              <div className="flex flex-wrap items-center gap-3">
                <div className="inline-flex rounded-lg border border-amber-500/30 bg-white/80 dark:bg-slate-900/80 p-0.5 text-xs">
                  <button
                    type="button"
                    disabled={overview.hasApt === false}
                    onClick={() => setInstallMethod('apt')}
                    className={`px-3 py-1.5 rounded-md font-medium transition-colors disabled:opacity-40 ${
                      installMethod === 'apt'
                        ? 'bg-indigo-600 text-white'
                        : 'text-slate-600 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800'
                    }`}
                  >
                    APT（推荐，通用稳定）
                  </button>
                  <button
                    type="button"
                    disabled={overview.hasSnap === false}
                    onClick={() => setInstallMethod('snap')}
                    className={`px-3 py-1.5 rounded-md font-medium transition-colors disabled:opacity-40 ${
                      installMethod === 'snap'
                        ? 'bg-indigo-600 text-white'
                        : 'text-slate-600 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800'
                    }`}
                  >
                    Snap（官方最新版）
                  </button>
                </div>

                {installMethod === 'apt' && (
                  <label className="inline-flex items-center gap-1.5 text-xs text-slate-700 dark:text-slate-200 cursor-pointer">
                    <input
                      type="checkbox"
                      checked={installIncludeNginx}
                      onChange={(e) => setInstallIncludeNginx(e.target.checked)}
                      className="rounded border-slate-300 text-indigo-600"
                    />
                    <span>同时安装 Nginx 插件 (python3-certbot-nginx)</span>
                  </label>
                )}

                <label className="inline-flex items-center gap-1.5 text-xs text-slate-700 dark:text-slate-200 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={installEnableAutoRenew}
                    onChange={(e) => setInstallEnableAutoRenew(e.target.checked)}
                    className="rounded border-slate-300 text-indigo-600"
                  />
                  <span>安装后自动启用续期定时器</span>
                </label>
              </div>

              <div className="flex items-center justify-between gap-2 px-3 py-2 rounded-lg bg-slate-950 text-slate-100 font-mono text-xs border border-slate-800">
                <span className="truncate">{installPreviewCommand}</span>
                <button
                  type="button"
                  onClick={() => void handleCopy(installPreviewCommand)}
                  className="inline-flex items-center gap-1 px-2 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 shrink-0"
                >
                  {copiedText === installPreviewCommand ? (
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
          )}

          {/* Diagnostic warning if certbot certificates had issues */}
          {overview.rawDiagnostic && (
            <div className="p-3.5 rounded-xl border border-amber-500/30 bg-amber-500/10 text-xs text-amber-700 dark:text-amber-300 space-y-1">
              <div className="font-semibold flex items-center gap-1.5">
                <AlertTriangle className="w-3.5 h-3.5" />
                Certbot 诊断信息（请检查当前 SSH 账号是否开启 sudo 提权）
              </div>
              <pre className="font-mono whitespace-pre-wrap text-[11px] opacity-90">{overview.rawDiagnostic}</pre>
            </div>
          )}

          {/* Uncovered Nginx Domains Quick Action */}
          {overview.installed && uncoveredNginxDomains.length > 0 && (
            <div className="p-3.5 rounded-xl border border-indigo-500/25 bg-indigo-500/5 flex flex-wrap items-center justify-between gap-3">
              <div className="flex flex-wrap items-center gap-2 text-xs">
                <span className="font-medium text-indigo-600 dark:text-indigo-400">
                  Nginx 配置中发现未签发证书的域名：
                </span>
                {(uncoveredBannerExpanded
                  ? uncoveredNginxDomains
                  : uncoveredNginxDomains.slice(0, MAX_VISIBLE_UNCOVERED_BANNER)
                ).map((domain) => (
                  <button
                    key={domain}
                    type="button"
                    onClick={() => openCreateModal([domain])}
                    className="inline-flex items-center gap-1 px-2 py-1 rounded-md border border-indigo-500/30 bg-white dark:bg-slate-900 hover:bg-indigo-500/10 font-mono text-xs transition-colors"
                    title={`点击为 ${domain} 快速签发证书`}
                  >
                    <Plus className="w-3 h-3 text-indigo-500" />
                    {domain}
                  </button>
                ))}
                {uncoveredNginxDomains.length > MAX_VISIBLE_UNCOVERED_BANNER && (
                  <button
                    type="button"
                    onClick={() => setUncoveredBannerExpanded((prev) => !prev)}
                    className="inline-flex items-center gap-1 px-2 py-1 rounded-md text-xs font-medium text-indigo-600 dark:text-indigo-400 hover:bg-indigo-500/10 transition-colors"
                  >
                    {uncoveredBannerExpanded ? (
                      <>
                        <ChevronUp className="w-3.5 h-3.5" />
                        收起
                      </>
                    ) : (
                      <>
                        <ChevronDown className="w-3.5 h-3.5" />
                        展开全部 ({uncoveredNginxDomains.length})
                      </>
                    )}
                  </button>
                )}
              </div>
            </div>
          )}

          {/* Command Execution Output */}
          {commandResult && (
            <div className="rounded-xl border border-slate-700 bg-slate-950 text-slate-100 overflow-hidden shadow-lg">
              <div className="px-4 py-2.5 bg-slate-900 border-b border-slate-800 flex items-center justify-between gap-2">
                <div className="flex items-center gap-2 min-w-0">
                  {commandResult.success ? (
                    <CheckCircle2 className="w-4 h-4 text-emerald-400 shrink-0" />
                  ) : commandResult.certificateSaved ? (
                    <AlertTriangle className="w-4 h-4 text-amber-400 shrink-0" />
                  ) : (
                    <XCircle className="w-4 h-4 text-rose-400 shrink-0" />
                  )}
                  <Terminal className="w-3.5 h-3.5 text-slate-400 shrink-0" />
                  <span className="text-xs font-mono text-slate-300 truncate" title={commandResult.commandSummary}>
                    $ {commandResult.commandSummary}
                  </span>
                  {!commandResult.success && commandResult.certificateSaved && (
                    <span className="px-2 py-0.5 text-[10px] font-medium rounded-full border border-amber-500/40 bg-amber-500/15 text-amber-300 shrink-0">
                      证书已保存，Nginx 安装未完成
                    </span>
                  )}
                </div>
                <div className="flex items-center gap-1.5 shrink-0">
                  <button
                    type="button"
                    onClick={() => void handleCopy(commandResult.output)}
                    className="inline-flex items-center gap-1 px-2 py-1 text-[11px] rounded bg-slate-800 hover:bg-slate-700 text-slate-200"
                  >
                    <Copy className="w-3 h-3" />
                    {copiedText === commandResult.output ? '已复制' : '复制输出'}
                  </button>
                  <button
                    type="button"
                    onClick={() => setCommandResult(null)}
                    className="p-1 rounded text-slate-400 hover:text-slate-200 hover:bg-slate-800"
                    title="关闭输出面板"
                  >
                    <X className="w-3.5 h-3.5" />
                  </button>
                </div>
              </div>

              {commandResult.hint && (
                <div
                  className={`px-4 py-3 border-b text-xs flex flex-wrap items-center justify-between gap-3 ${
                    commandResult.certificateSaved
                      ? 'bg-amber-500/10 border-amber-500/30 text-amber-200'
                      : 'bg-rose-500/10 border-rose-500/30 text-rose-200'
                  }`}
                >
                  <div className="flex items-start gap-2 min-w-0 flex-1">
                    <AlertTriangle className="w-4 h-4 shrink-0 mt-0.5" />
                    <span className="leading-relaxed">{commandResult.hint}</span>
                  </div>
                  {commandResult.suggestedInstallCertName && (
                    <div className="flex items-center gap-2 shrink-0">
                      <button
                        type="button"
                        onClick={() => navigate(`/nginx?hostId=${selectedHostId}`)}
                        className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-slate-600 bg-slate-900 text-slate-200 hover:bg-slate-800"
                      >
                        前往 Nginx 管理
                        <ArrowRight className="w-3.5 h-3.5" />
                      </button>
                      <button
                        type="button"
                        disabled={Boolean(busyAction)}
                        onClick={() => void handleInstallCertificate(commandResult.suggestedInstallCertName!)}
                        className="inline-flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50"
                      >
                        {busyAction === `install-cert:${commandResult.suggestedInstallCertName}` ? (
                          <Loader2 className="w-3.5 h-3.5 animate-spin" />
                        ) : (
                          <Wrench className="w-3.5 h-3.5" />
                        )}
                        安装到 Nginx (certbot install)
                      </button>
                    </div>
                  )}
                </div>
              )}

              <pre className="p-4 text-xs font-mono leading-relaxed whitespace-pre-wrap max-h-72 overflow-y-auto text-slate-200">
                {commandResult.output}
              </pre>
            </div>
          )}

          {/* Certificates Table */}
          <div className="rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 overflow-hidden">
            {!overview.installed ? (
              <div className="p-10 text-center text-sm text-slate-400">
                安装 Certbot 后即可在此查看、签发、编辑域名与删除证书。
              </div>
            ) : overview.certificates.length === 0 ? (
              <div className="p-12 text-center space-y-3">
                <div className="text-sm text-slate-400">当前服务器尚无 Certbot 托管的证书。</div>
                <button
                  type="button"
                  onClick={() => openCreateModal()}
                  className="inline-flex items-center gap-1.5 px-3.5 py-2 text-xs font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
                >
                  <Plus className="w-3.5 h-3.5" />
                  签发第一张域名证书
                </button>
              </div>
            ) : (
              <div className="overflow-x-auto">
                <table className="w-full min-w-[1000px] table-fixed text-sm">
                  <thead>
                    <tr className="text-left text-xs text-slate-500 bg-slate-50/70 dark:bg-slate-950/50 border-b border-slate-200 dark:border-slate-800">
                      <th className="py-3 px-4">证书名称 (cert-name)</th>
                      <th className="py-3 px-3 w-[180px]">覆盖域名 (Domains)</th>
                      <th className="py-3 px-3 w-44">到期时间 / 剩余天数</th>
                      <th className="py-3 px-3 w-44">证书文件路径</th>
                      <th className="py-3 px-4 w-[332px] text-left">操作</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100 dark:divide-slate-800/70">
                    {overview.certificates.map((cert) => {
                      const days = cert.daysRemaining;
                      const isExpiringSoon = days !== null && days !== undefined && days <= 30;
                      const daysClass = !cert.isValid
                        ? 'text-rose-500'
                        : days !== null && days !== undefined && days <= 7
                        ? 'text-rose-500'
                        : isExpiringSoon
                        ? 'text-amber-500'
                        : 'text-emerald-600 dark:text-emerald-400';

                      return (
                        <tr key={cert.certName} className="hover:bg-slate-50/60 dark:hover:bg-slate-800/30 align-middle">
                          <td className="py-3.5 px-4">
                            <div className="flex items-center gap-2 flex-wrap">
                              <span className="font-mono font-semibold text-slate-900 dark:text-slate-100 break-all">
                                {cert.certName}
                              </span>
                              <span
                                className={`px-1.5 py-0.5 text-[10px] font-medium rounded border ${
                                  !cert.isValid
                                    ? 'bg-rose-500/10 text-rose-500 border-rose-500/30'
                                    : isExpiringSoon
                                    ? 'bg-amber-500/10 text-amber-500 border-amber-500/30'
                                    : 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border-emerald-500/30'
                                }`}
                              >
                                {!cert.isValid ? '失效/测试' : isExpiringSoon ? '即将到期' : '有效'}
                              </span>
                            </div>
                            {cert.keyType && (
                              <div className="text-[11px] text-slate-400 mt-1 font-mono">密钥: {cert.keyType}</div>
                            )}
                          </td>

                          <td className="py-3.5 px-3">
                            <CertificateDomainsCell
                              domains={cert.domains}
                              onViewAll={() => {
                                setViewingDomainsCert(cert);
                                setDomainModalSearch('');
                              }}
                            />
                          </td>

                          <td className="py-3.5 px-3">
                            <div className={`text-xs font-semibold ${daysClass}`}>
                              {days !== null && days !== undefined
                                ? days >= 0
                                  ? `剩余 ${days} 天`
                                  : `已过期 ${Math.abs(days)} 天`
                                : cert.isValid
                                ? '有效'
                                : '无效/已过期'}
                            </div>
                            {cert.expiryDate && (
                              <div className="text-[11px] font-mono text-slate-400 mt-0.5">{cert.expiryDate}</div>
                            )}
                          </td>

                          <td className="py-3.5 px-3">
                            <div className="flex flex-col gap-1 text-[11px] font-mono">
                              {cert.certificatePath && (
                                <button
                                  type="button"
                                  onClick={() => void handleCopy(cert.certificatePath!)}
                                  className="inline-flex items-center gap-1 text-left text-slate-500 hover:text-indigo-500 truncate max-w-[170px]"
                                  title={`点击复制: ${cert.certificatePath}`}
                                >
                                  <Copy className="w-3 h-3 shrink-0" />
                                  <span className="truncate">
                                    {copiedText === cert.certificatePath ? '已复制 fullchain' : 'fullchain.pem'}
                                  </span>
                                </button>
                              )}
                              {cert.privateKeyPath && (
                                <button
                                  type="button"
                                  onClick={() => void handleCopy(cert.privateKeyPath!)}
                                  className="inline-flex items-center gap-1 text-left text-slate-500 hover:text-indigo-500 truncate max-w-[170px]"
                                  title={`点击复制: ${cert.privateKeyPath}`}
                                >
                                  <Copy className="w-3 h-3 shrink-0" />
                                  <span className="truncate">
                                    {copiedText === cert.privateKeyPath ? '已复制 privkey' : 'privkey.pem'}
                                  </span>
                                </button>
                              )}
                            </div>
                          </td>

                          <td className="py-3.5 px-4 text-left">
                            <div className="inline-flex items-center justify-start gap-1.5 whitespace-nowrap">
                              <button
                                type="button"
                                disabled={Boolean(busyAction)}
                                onClick={() => openEditModal(cert)}
                                className="inline-flex items-center gap-1 px-2.5 py-1.5 text-xs font-medium rounded-lg border border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400 hover:bg-indigo-500/20 disabled:opacity-40 whitespace-nowrap shrink-0"
                                title="新增或移除该证书包含的域名并重新签发"
                              >
                                <Pencil className="w-3.5 h-3.5 shrink-0" />
                                编辑域名
                              </button>

                              <button
                                type="button"
                                disabled={Boolean(busyAction)}
                                onClick={() => void handleRenew(false, cert.certName)}
                                className="inline-flex items-center gap-1 px-2 py-1.5 text-xs rounded-lg border border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-40 whitespace-nowrap shrink-0"
                                title="续期此证书"
                              >
                                <RefreshCw
                                  className={`w-3.5 h-3.5 shrink-0 ${busyAction === `renew:${cert.certName}` ? 'animate-spin' : ''}`}
                                />
                                续期
                              </button>

                              {overview.nginxInstalled && (
                                <button
                                  type="button"
                                  disabled={Boolean(busyAction)}
                                  onClick={() => void handleInstallCertificate(cert.certName)}
                                  className="inline-flex items-center gap-1 px-2 py-1.5 text-xs rounded-lg border border-sky-500/30 bg-sky-500/10 text-sky-600 dark:text-sky-400 hover:bg-sky-500/20 disabled:opacity-40 whitespace-nowrap shrink-0"
                                  title="使用 certbot install --installer nginx 将此证书安装到 Nginx 配置（不重新签发）"
                                >
                                  {busyAction === `install-cert:${cert.certName}` ? (
                                    <Loader2 className="w-3.5 h-3.5 shrink-0 animate-spin" />
                                  ) : (
                                    <Wrench className="w-3.5 h-3.5 shrink-0" />
                                  )}
                                  安装
                                </button>
                              )}

                              <button
                                type="button"
                                disabled={Boolean(busyAction)}
                                onClick={() => {
                                  setRevokeBeforeDelete(false);
                                  setDeleteTarget(cert);
                                }}
                                className="inline-flex items-center gap-1 px-2 py-1.5 text-xs rounded-lg border border-rose-500/30 bg-rose-500/10 text-rose-600 dark:text-rose-400 hover:bg-rose-500/20 disabled:opacity-40 whitespace-nowrap shrink-0"
                                title="删除此证书"
                              >
                                <Trash2 className="w-3.5 h-3.5 shrink-0" />
                                删除
                              </button>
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
        </>
      ) : null}

      {/* Issue / Edit Domains Modal */}
      {modalOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
          <div className="w-full max-w-2xl rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col max-h-[90vh]">
            <div className="flex items-center justify-between px-5 py-4 border-b border-slate-200 dark:border-slate-800">
              <div>
                <h3 className="font-semibold text-base text-slate-900 dark:text-slate-100">
                  {editingCert ? `编辑证书域名 — ${editingCert.certName}` : '新增 Certbot 证书'}
                </h3>
                <p className="text-xs text-slate-500 mt-0.5">
                  {editingCert
                    ? '可向当前证书新增或移除域名，保存后将使用新域名集合重新签发。'
                    : '输入一个或多个域名签发 HTTPS 证书，常用联系邮箱将自动记住。'}
                </p>
              </div>
              <button
                type="button"
                disabled={busyAction === 'issue'}
                onClick={() => setModalOpen(false)}
                className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            <div className="flex-1 overflow-y-auto p-5 space-y-5">
              {modalError && (
                <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500 whitespace-pre-wrap">
                  {modalError}
                </div>
              )}

              {/* Mode Selector */}
              <div className="space-y-1.5">
                <label className="block text-xs font-medium text-slate-500">签发方式</label>
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
                  {[
                    { value: 'nginx' as const, title: 'Nginx 自动配置 (--nginx)', desc: '签发证书并自动写入 Nginx server 块' },
                    { value: 'nginx-certonly' as const, title: 'Nginx 仅签发 (certonly --nginx)', desc: '利用 Nginx 验证签发，不改写 Nginx 配置' },
                    { value: 'webroot' as const, title: 'Webroot (certonly)', desc: '仅签发证书，使用网站根目录验证' },
                    { value: 'standalone' as const, title: 'Standalone (certonly)', desc: '临时监听 80 端口验证签发' },
                  ].map((opt) => (
                    <button
                      key={opt.value}
                      type="button"
                      onClick={() => setMode(opt.value)}
                      className={`text-left p-2.5 rounded-lg border transition-colors ${
                        mode === opt.value
                          ? 'border-indigo-500 bg-indigo-500/10 text-indigo-700 dark:text-indigo-300'
                          : 'border-slate-200 dark:border-slate-700 hover:bg-slate-50 dark:hover:bg-slate-800/50'
                      }`}
                    >
                      <div className="text-xs font-semibold">{opt.title}</div>
                      <div className="text-[11px] text-slate-500 dark:text-slate-400 mt-0.5">{opt.desc}</div>
                    </button>
                  ))}
                </div>
              </div>

              {/* Domains Input & Tags */}
              <div className="space-y-2">
                <label className="block text-xs font-medium text-slate-500">
                  覆盖域名列表 *（支持输入多个，以空格、逗号或回车分隔）
                </label>

                <div className="flex gap-2">
                  <input
                    value={domainInput}
                    onChange={(e) => setDomainInput(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter' || e.key === ',') {
                        e.preventDefault();
                        addDomainsFromText(domainInput);
                      }
                    }}
                    placeholder="例如：api.example.com 或 app.example.com, www.example.com"
                    className="flex-1 px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                  <button
                    type="button"
                    onClick={() => addDomainsFromText(domainInput)}
                    className="inline-flex items-center gap-1 px-3 py-2 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                  >
                    <Plus className="w-3.5 h-3.5" />
                    添加
                  </button>
                </div>

                {domains.length > 0 ? (
                  <div className="flex flex-wrap gap-1.5 pt-1 max-h-32 overflow-y-auto pr-1">
                    {domains.map((domain) => (
                      <span
                        key={domain}
                        className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs font-mono bg-indigo-500/10 text-indigo-700 dark:text-indigo-300 border border-indigo-500/30"
                      >
                        <span>{domain}</span>
                        <button
                          type="button"
                          onClick={() => setDomains((prev) => prev.filter((d) => d !== domain))}
                          className="text-indigo-400 hover:text-rose-500"
                          title={`移除 ${domain}`}
                        >
                          <X className="w-3 h-3" />
                        </button>
                      </span>
                    ))}
                  </div>
                ) : (
                  <div className="text-xs text-slate-400">尚未添加域名</div>
                )}

                {/* Pre-flight check for domains missing in Nginx server_name */}
                {missingNginxDomains.length > 0 && (
                  <div className="p-3 rounded-lg border border-amber-500/30 bg-amber-500/10 text-xs text-amber-700 dark:text-amber-300 space-y-2">
                    <div className="flex items-start gap-2">
                      <AlertTriangle className="w-4 h-4 shrink-0 mt-0.5 text-amber-500" />
                      <div className="space-y-1">
                        <div className="font-medium">
                          以下域名尚未在当前启用的 Nginx 配置中找到对应的 <code className="font-mono">server_name</code>：
                        </div>
                        <div className="font-mono text-[11px] break-all">
                          {missingNginxDomains.join(', ')}
                        </div>
                        <p className="text-[11px] opacity-90">
                          「Nginx 自动配置 (--nginx)」在签发后需要匹配每个域名的 server 块写入 HTTPS 配置，否则会导致安装阶段报错（证书本身仍会保存）。建议先在 Nginx 中添加 server 块，或改用「Nginx 仅签发 (certonly --nginx)」模式。
                        </p>
                      </div>
                    </div>
                    <div className="flex flex-wrap items-center gap-2 pl-6">
                      <button
                        type="button"
                        onClick={() => setMode('nginx-certonly')}
                        className="inline-flex items-center gap-1 px-2.5 py-1 text-[11px] font-medium rounded-md bg-amber-600 text-white hover:bg-amber-500"
                      >
                        切换为「Nginx 仅签发」
                      </button>
                      <button
                        type="button"
                        onClick={() => {
                          setModalOpen(false);
                          navigate(`/nginx?hostId=${selectedHostId}`);
                        }}
                        className="inline-flex items-center gap-1 px-2.5 py-1 text-[11px] font-medium rounded-md border border-amber-500/40 bg-white/70 dark:bg-slate-900/70 hover:bg-white dark:hover:bg-slate-900"
                      >
                        前往 Nginx 管理
                        <ArrowRight className="w-3 h-3" />
                      </button>
                    </div>
                  </div>
                )}

                {/* Nginx server_name quick suggestions */}
                {(mode === 'nginx' || mode === 'nginx-certonly') && (overview?.nginxServerNames.length ?? 0) > 0 && (
                  <div className="p-3 rounded-lg border border-slate-200 dark:border-slate-800 bg-slate-50/70 dark:bg-slate-950/50 space-y-2">
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <span className="text-[11px] font-medium text-slate-500">
                        从远端 Nginx server_name 快捷添加（点击加入）：
                      </span>
                      <div className="inline-flex rounded-md border border-slate-200 dark:border-slate-700 bg-white dark:bg-slate-900 p-0.5 text-[11px]">
                        <button
                          type="button"
                          onClick={() => setNginxDomainFilter('uncovered')}
                          className={`px-2 py-0.5 rounded font-medium transition-colors ${
                            nginxDomainFilter === 'uncovered'
                              ? 'bg-indigo-600 text-white'
                              : 'text-slate-600 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800'
                          }`}
                        >
                          仅未覆盖 ({modalUncoveredNginxDomains.length})
                        </button>
                        <button
                          type="button"
                          onClick={() => setNginxDomainFilter('all')}
                          className={`px-2 py-0.5 rounded font-medium transition-colors ${
                            nginxDomainFilter === 'all'
                              ? 'bg-indigo-600 text-white'
                              : 'text-slate-600 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800'
                          }`}
                        >
                          全部域名 ({overview?.nginxServerNames.length ?? 0})
                        </button>
                      </div>
                    </div>

                    {modalCandidatePool.length > 10 && (
                      <div className="relative">
                        <Search className="w-3 h-3 text-slate-400 absolute left-2.5 top-1/2 -translate-y-1/2" />
                        <input
                          type="text"
                          value={nginxDomainSearch}
                          onChange={(e) => setNginxDomainSearch(e.target.value)}
                          placeholder="搜索远端 Nginx 域名..."
                          className="w-full pl-7 pr-2.5 py-1 text-xs rounded-md border border-slate-200 dark:border-slate-700 bg-white dark:bg-slate-900 focus:outline-none focus:border-indigo-500"
                        />
                      </div>
                    )}

                    {nginxDomainFilter === 'uncovered' && modalUncoveredNginxDomains.length === 0 ? (
                      <div className="flex flex-wrap items-center justify-between gap-2 py-1 text-xs text-slate-500 dark:text-slate-400">
                        <span>
                          {editingCert
                            ? '远端 Nginx server_name 均已被其他证书覆盖'
                            : '远端 Nginx server_name 均已被现有证书覆盖'}
                        </span>
                        <button
                          type="button"
                          onClick={() => setNginxDomainFilter('all')}
                          className="text-indigo-500 hover:underline font-medium"
                        >
                          查看全部域名
                        </button>
                      </div>
                    ) : filteredModalNginxDomains.length === 0 ? (
                      <div className="py-1 text-xs text-slate-400">未找到匹配的域名</div>
                    ) : (
                      <div className="flex flex-wrap gap-1.5 max-h-40 overflow-y-auto pr-1">
                        {filteredModalNginxDomains.map((nDomain) => {
                          const alreadySelected = domains.some((d) => d.toLowerCase() === nDomain.toLowerCase());
                          const coveredBy = coveredDomainsMap.get(nDomain.toLowerCase());
                          return (
                            <button
                              key={nDomain}
                              type="button"
                              disabled={alreadySelected}
                              onClick={() => addDomainsFromText(nDomain)}
                              className={`inline-flex items-center gap-1 px-2 py-0.5 rounded text-[11px] font-mono border transition-colors ${
                                alreadySelected
                                  ? 'border-emerald-500/30 bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 opacity-75 cursor-default'
                                  : 'border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900 hover:border-indigo-500/50 hover:text-indigo-500'
                              }`}
                              title={
                                alreadySelected
                                  ? '已在当前列表中'
                                  : coveredBy
                                  ? `当前属于证书 ${coveredBy}，点击可加入`
                                  : '点击添加到上方域名列表'
                              }
                            >
                              {alreadySelected ? <Check className="w-2.5 h-2.5" /> : <Plus className="w-2.5 h-2.5" />}
                              <span>{nDomain}</span>
                              {coveredBy && !alreadySelected && (
                                <span className="text-[10px] text-slate-400">({coveredBy})</span>
                              )}
                            </button>
                          );
                        })}
                      </div>
                    )}
                  </div>
                )}
              </div>

              {/* Webroot Path */}
              {mode === 'webroot' && (
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">Webroot 根目录 *</label>
                  <input
                    value={webrootPath}
                    onChange={(e) => setWebrootPath(e.target.value)}
                    placeholder="/var/www/html"
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              )}

              {/* Cert Name & Email */}
              <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">
                    证书名称 (--cert-name，{editingCert ? '编辑模式下已锁定' : '可选'})
                  </label>
                  <input
                    value={certName}
                    disabled={Boolean(editingCert)}
                    onChange={(e) => setCertName(e.target.value)}
                    placeholder="留空则默认使用第一个域名"
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 disabled:opacity-60"
                  />
                </div>

                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">
                    联系邮箱 (--email，自动记住)
                  </label>
                  <input
                    type="email"
                    value={email}
                    onChange={(e) => setEmail(e.target.value)}
                    placeholder="admin@example.com（留空则匿名注册）"
                    className="w-full px-3 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              </div>

              {/* Options */}
              <div className="flex flex-wrap items-center gap-5 pt-1 text-xs text-slate-600 dark:text-slate-300">
                <label className="inline-flex items-center gap-2 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={staging}
                    onChange={(e) => setStaging(e.target.checked)}
                    className="rounded border-slate-300 text-indigo-600"
                  />
                  <span>使用 Let&apos;s Encrypt 测试环境 (--staging，避免正式环境限频)</span>
                </label>

                <label className="inline-flex items-center gap-2 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={forceRenewal}
                    onChange={(e) => setForceRenewal(e.target.checked)}
                    className="rounded border-slate-300 text-indigo-600"
                  />
                  <span>强制重新签发 (--force-renewal)</span>
                </label>
              </div>
            </div>

            <div className="px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex justify-end gap-2">
              <button
                type="button"
                disabled={busyAction === 'issue'}
                onClick={() => setModalOpen(false)}
                className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-50"
              >
                取消
              </button>
              <button
                type="button"
                disabled={busyAction === 'issue'}
                onClick={() => void handleSubmitModal()}
                className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50"
              >
                {busyAction === 'issue' && <Loader2 className="w-4 h-4 animate-spin" />}
                {busyAction === 'issue' ? '签发执行中...' : editingCert ? '保存并重新签发' : '立即签发证书'}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Auto-Renew Configuration Modal */}
      {autoRenewModalOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
          <div className="w-full max-w-lg rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col max-h-[90vh]">
            <div className="flex items-center justify-between px-5 py-4 border-b border-slate-200 dark:border-slate-800">
              <div>
                <h3 className="font-semibold text-base text-slate-900 dark:text-slate-100">
                  自动续期配置（systemd timer）
                </h3>
                <p className="text-xs text-slate-500 mt-0.5">
                  管理单元：{overview?.autoRenewUnitName || '将自动创建 deployops-certbot-renew.timer'}
                </p>
              </div>
              <button
                type="button"
                disabled={busyAction === 'auto-renew'}
                onClick={() => setAutoRenewModalOpen(false)}
                className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            <div className="flex-1 overflow-y-auto p-5 space-y-4">
              {arModalError && (
                <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500 whitespace-pre-wrap">
                  {arModalError}
                </div>
              )}

              <label className="flex items-center justify-between p-3 rounded-lg border border-slate-200 dark:border-slate-800 bg-slate-50/70 dark:bg-slate-950/60 cursor-pointer">
                <div>
                  <div className="text-sm font-medium text-slate-900 dark:text-slate-100">启用自动续期定时器</div>
                  <div className="text-xs text-slate-500">
                    开启后将通过 systemd timer 定期检查并续期临近 30 天内到期的证书
                  </div>
                </div>
                <input
                  type="checkbox"
                  checked={arEnabled}
                  onChange={(e) => setArEnabled(e.target.checked)}
                  className="w-4 h-4 rounded border-slate-300 text-indigo-600"
                />
              </label>

              {arEnabled && (
                <>
                  <div className="space-y-1.5">
                    <label className="block text-xs font-medium text-slate-500">触发频率预设</label>
                    <div className="grid grid-cols-2 gap-2">
                      {[
                        { value: 'twice-daily' as const, title: '每天两次（推荐）', desc: '00:00 与 12:00 检查' },
                        { value: 'daily' as const, title: '每天一次', desc: '凌晨 03:00 检查' },
                        { value: 'weekly' as const, title: '每周一次', desc: '每周一 03:00 检查' },
                        { value: 'custom' as const, title: '自定义 OnCalendar', desc: '手动编写 systemd 表达式' },
                      ].map((opt) => (
                        <button
                          key={opt.value}
                          type="button"
                          onClick={() => setArPreset(opt.value)}
                          className={`text-left p-2.5 rounded-lg border transition-colors ${
                            arPreset === opt.value
                              ? 'border-indigo-500 bg-indigo-500/10 text-indigo-700 dark:text-indigo-300'
                              : 'border-slate-200 dark:border-slate-700 hover:bg-slate-50 dark:hover:bg-slate-800/50'
                          }`}
                        >
                          <div className="text-xs font-semibold">{opt.title}</div>
                          <div className="text-[11px] text-slate-500 dark:text-slate-400 mt-0.5">{opt.desc}</div>
                        </button>
                      ))}
                    </div>
                  </div>

                  {arPreset === 'custom' && (
                    <div>
                      <label className="block text-xs font-medium text-slate-500 mb-1">
                        systemd OnCalendar 表达式 *
                      </label>
                      <input
                        value={arCustomCalendar}
                        onChange={(e) => setArCustomCalendar(e.target.value)}
                        placeholder="*-*-* 00,12:00:00"
                        className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                      />
                      <p className="text-[11px] text-slate-400 mt-1">
                        示例：<code className="font-mono">*-*-* 00,12:00:00</code>（每天两次）、
                        <code className="font-mono">Mon,Thu *-*-* 04:30:00</code>（每周一和周四 04:30）
                      </p>
                    </div>
                  )}

                  <div>
                    <label className="block text-xs font-medium text-slate-500 mb-1">
                      随机延迟分钟数 (RandomizedDelaySec，0–720 分钟)
                    </label>
                    <input
                      type="number"
                      min={0}
                      max={720}
                      value={arDelayMinutes}
                      onChange={(e) => setArDelayMinutes(Math.max(0, Math.min(720, Number(e.target.value) || 0)))}
                      className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                    />
                    <p className="text-[11px] text-slate-400 mt-1">
                      分散请求峰值，避免整点同时向 Let&apos;s Encrypt 发起续期请求（默认 60 分钟）。
                    </p>
                  </div>

                  <div>
                    <div className="flex items-center justify-between mb-1">
                      <label className="block text-xs font-medium text-slate-500">
                        续期成功后执行钩子 (--deploy-hook，可选)
                      </label>
                      <div className="flex items-center gap-2 text-[11px]">
                        <button
                          type="button"
                          onClick={() => setArDeployHook('systemctl reload nginx')}
                          className="text-indigo-500 hover:underline"
                        >
                          填入重载 Nginx
                        </button>
                        {arDeployHook && (
                          <button
                            type="button"
                            onClick={() => setArDeployHook('')}
                            className="text-slate-400 hover:text-rose-500"
                          >
                            清空
                          </button>
                        )}
                      </div>
                    </div>
                    <input
                      value={arDeployHook}
                      onChange={(e) => setArDeployHook(e.target.value)}
                      placeholder="例如：systemctl reload nginx"
                      className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                    />
                    <p className="text-[11px] text-slate-400 mt-1">
                      写入 <code className="font-mono">/etc/letsencrypt/renewal-hooks/deploy/99-deployops-hook.sh</code>，仅在证书实际续期成功后触发。
                    </p>
                  </div>

                  <label className="inline-flex items-center gap-2 text-xs text-slate-600 dark:text-slate-300 cursor-pointer">
                    <input
                      type="checkbox"
                      checked={arRunDryRun}
                      onChange={(e) => setArRunDryRun(e.target.checked)}
                      className="rounded border-slate-300 text-indigo-600"
                    />
                    <span>保存并激活后立即执行一次续期演练 (--dry-run)</span>
                  </label>
                </>
              )}
            </div>

            <div className="px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex justify-end gap-2">
              <button
                type="button"
                disabled={busyAction === 'auto-renew'}
                onClick={() => setAutoRenewModalOpen(false)}
                className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-50"
              >
                取消
              </button>
              <button
                type="button"
                disabled={busyAction === 'auto-renew'}
                onClick={() => void handleSubmitAutoRenewModal()}
                className={`inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg text-white disabled:opacity-50 ${
                  arEnabled ? 'bg-indigo-600 hover:bg-indigo-500' : 'bg-rose-600 hover:bg-rose-500'
                }`}
              >
                {busyAction === 'auto-renew' && <Loader2 className="w-4 h-4 animate-spin" />}
                {busyAction === 'auto-renew'
                  ? '应用中...'
                  : arEnabled
                  ? '保存并激活'
                  : '确认停用自动续期'}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Delete Certificate Confirm Modal */}
      <ConfirmModal
        open={Boolean(deleteTarget)}
        title={`确认删除证书 [${deleteTarget?.certName ?? ''}]`}
        description={
          deleteTarget
            ? `确定要删除远端 Certbot 证书 [${deleteTarget.certName}] 吗？\n\n包含域名：${deleteTarget.domains.join(', ') || '-'}\n将执行 certbot ${revokeBeforeDelete ? 'revoke --delete-after-revoke' : 'delete'}，删除 /etc/letsencrypt/live/${deleteTarget.certName} 等证书文件。若 Nginx 配置仍引用该证书路径，请同步清理或更新 Nginx 配置。`
            : ''
        }
        confirmLabel={revokeBeforeDelete ? '确认吊销并删除' : '确认删除证书'}
        danger
        requireTypedText={deleteTarget?.certName}
        loading={Boolean(busyAction?.startsWith('delete:'))}
        onCancel={() => {
          if (!busyAction) setDeleteTarget(null);
        }}
        onConfirm={() => void handleDeleteConfirm()}
      >
        <label className="flex items-start gap-2 p-2.5 rounded-lg border border-slate-200 dark:border-slate-800 bg-slate-50 dark:bg-slate-950/60 text-xs text-slate-600 dark:text-slate-300 cursor-pointer">
          <input
            type="checkbox"
            checked={revokeBeforeDelete}
            onChange={(e) => setRevokeBeforeDelete(e.target.checked)}
            className="mt-0.5 rounded border-slate-300 text-rose-600"
          />
          <div>
            <span className="font-medium text-slate-800 dark:text-slate-200">
              先向 Let&apos;s Encrypt 吊销证书再删除 (--delete-after-revoke)
            </span>
            <p className="text-[11px] text-slate-400 mt-0.5">
              若私钥疑似泄露或确定永久停用该域名，建议勾选吊销；仅本地清理重建证书时无需勾选。
            </p>
          </div>
        </label>
      </ConfirmModal>

      {/* View All Certificate Domains Modal */}
      {viewingDomainsCert && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
          <div className="w-full max-w-lg rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col max-h-[85vh]">
            <div className="flex items-center justify-between px-5 py-4 border-b border-slate-200 dark:border-slate-800">
              <div className="min-w-0">
                <h3 className="font-semibold text-base text-slate-900 dark:text-slate-100 truncate">
                  证书覆盖域名 — <span className="font-mono">{viewingDomainsCert.certName}</span>
                </h3>
                <p className="text-xs text-slate-500 mt-0.5">
                  共 {viewingDomainsCert.domains.length} 个域名
                  {viewingDomainsCert.daysRemaining !== null && viewingDomainsCert.daysRemaining !== undefined
                    ? ` · 剩余 ${viewingDomainsCert.daysRemaining} 天`
                    : ''}
                </p>
              </div>
              <button
                type="button"
                onClick={() => setViewingDomainsCert(null)}
                className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            <div className="px-5 py-3 border-b border-slate-200 dark:border-slate-800 bg-slate-50/70 dark:bg-slate-950/40 flex items-center gap-2">
              <div className="relative flex-1">
                <Search className="w-3.5 h-3.5 text-slate-400 absolute left-2.5 top-1/2 -translate-y-1/2" />
                <input
                  type="text"
                  value={domainModalSearch}
                  onChange={(e) => setDomainModalSearch(e.target.value)}
                  placeholder="搜索域名..."
                  className="w-full pl-8 pr-3 py-1.5 text-xs rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900 focus:outline-none focus:border-indigo-500"
                />
              </div>
              <button
                type="button"
                onClick={() => void handleCopy(viewingDomainsCert.domains.join('\n'))}
                className="inline-flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900 hover:bg-slate-100 dark:hover:bg-slate-800 shrink-0"
              >
                {copiedText === viewingDomainsCert.domains.join('\n') ? (
                  <>
                    <Check className="w-3.5 h-3.5 text-emerald-500" />
                    已复制全部
                  </>
                ) : (
                  <>
                    <Copy className="w-3.5 h-3.5" />
                    复制全部域名
                  </>
                )}
              </button>
            </div>

            <div className="flex-1 overflow-y-auto p-4 max-h-[55vh] space-y-1.5">
              {filteredViewingCertDomains.length === 0 ? (
                <div className="py-8 text-center text-xs text-slate-400">未找到匹配的域名</div>
              ) : (
                filteredViewingCertDomains.map((domain, idx) => (
                  <button
                    key={domain}
                    type="button"
                    onClick={() => void handleCopy(domain)}
                    className="w-full flex items-center justify-between gap-2 px-3 py-2 rounded-lg border border-slate-200 dark:border-slate-800 bg-slate-50/50 dark:bg-slate-950/40 hover:border-indigo-500/40 hover:bg-indigo-500/5 text-left group transition-colors"
                    title="点击复制该域名"
                  >
                    <div className="flex items-center gap-2.5 min-w-0">
                      <span className="text-[11px] font-mono text-slate-400 w-6 text-right shrink-0">
                        {idx + 1}.
                      </span>
                      <span className="text-xs font-mono text-slate-800 dark:text-slate-200 truncate">
                        {domain}
                      </span>
                    </div>
                    <span className="inline-flex items-center gap-1 text-[11px] text-slate-400 group-hover:text-indigo-500 shrink-0">
                      {copiedText === domain ? (
                        <>
                          <Check className="w-3.5 h-3.5 text-emerald-500" />
                          <span className="text-emerald-500">已复制</span>
                        </>
                      ) : (
                        <>
                          <Copy className="w-3.5 h-3.5" />
                          <span className="hidden sm:inline">复制</span>
                        </>
                      )}
                    </span>
                  </button>
                ))
              )}
            </div>

            <div className="px-5 py-3 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex items-center justify-between">
              <span className="text-xs text-slate-500">
                {domainModalSearch.trim()
                  ? `已筛选 ${filteredViewingCertDomains.length} / ${viewingDomainsCert.domains.length} 个`
                  : '单击任意域名即可复制'}
              </span>
              <button
                type="button"
                onClick={() => setViewingDomainsCert(null)}
                className="px-4 py-1.5 text-xs font-medium rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
              >
                关闭
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
