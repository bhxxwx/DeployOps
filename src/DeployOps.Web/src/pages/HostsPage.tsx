import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import {
  Activity,
  CheckCircle2,
  Cpu,
  HardDrive,
  KeyRound,
  Loader2,
  Pencil,
  Plus,
  Server,
  ShieldAlert,
  Trash2,
  Wifi,
  X,
} from 'lucide-react';
import { ApiError, hostsApi } from '../api/client';
import type { AuthType, HostDto, HostProbeResultDto, SaveHostRequest } from '../api/types';
import { ConfirmModal } from '../components/ConfirmModal';

interface HostFormState {
  id?: number;
  name: string;
  address: string;
  port: number;
  username: string;
  authType: AuthType;
  password: string;
  clearPassword: boolean;
  privateKeyText: string;
  clearPrivateKey: boolean;
  privateKeyPath: string;
  passphrase: string;
  clearPassphrase: boolean;
  useSudo: boolean;
  sudoPassword: string;
  clearSudoPassword: boolean;
}

const EMPTY_FORM: HostFormState = {
  name: '',
  address: '',
  port: 22,
  username: 'ubuntu',
  authType: 'Password',
  password: '',
  clearPassword: false,
  privateKeyText: '',
  clearPrivateKey: false,
  privateKeyPath: '',
  passphrase: '',
  clearPassphrase: false,
  useSudo: true,
  sudoPassword: '',
  clearSudoPassword: false,
};

export function HostsPage() {
  const queryClient = useQueryClient();
  const hostsQuery = useQuery({ queryKey: ['hosts'], queryFn: hostsApi.list });
  const hosts = hostsQuery.data ?? [];

  const [modalOpen, setModalOpen] = useState(false);
  const [editingHost, setEditingHost] = useState<HostDto | null>(null);
  const [form, setForm] = useState<HostFormState>(EMPTY_FORM);
  const [formError, setFormError] = useState<string | null>(null);

  const [probingId, setProbingId] = useState<number | null>(null);
  const [probeBanner, setProbeBanner] = useState<{ hostName: string; result: HostProbeResultDto } | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [fingerprintMismatch, setFingerprintMismatch] = useState<{
    hostId: number;
    hostName: string;
    expectedFingerprint: string;
    actualFingerprint: string;
  } | null>(null);

  const [deleteTarget, setDeleteTarget] = useState<HostDto | null>(null);

  const saveMutation = useMutation({
    mutationFn: async (state: HostFormState) => {
      const payload: SaveHostRequest = {
        name: state.name,
        address: state.address,
        port: state.port,
        username: state.username,
        authType: state.authType,
        password: state.password || null,
        clearPassword: state.clearPassword,
        privateKeyText: state.privateKeyText || null,
        clearPrivateKey: state.clearPrivateKey,
        privateKeyPath: state.privateKeyPath || null,
        passphrase: state.passphrase || null,
        clearPassphrase: state.clearPassphrase,
        useSudo: state.useSudo,
        sudoPassword: state.sudoPassword || null,
        clearSudoPassword: state.clearSudoPassword,
      };
      return state.id ? hostsApi.update(state.id, payload) : hostsApi.create(payload);
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['hosts'] });
      setModalOpen(false);
    },
    onError: (err) => {
      setFormError(err instanceof Error ? err.message : '保存服务器失败');
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: number) => hostsApi.remove(id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['hosts'] });
      setDeleteTarget(null);
      setActionError(null);
    },
    onError: (err) => {
      setDeleteTarget(null);
      setActionError(err instanceof Error ? err.message : '删除失败');
    },
  });

  const openCreate = () => {
    setEditingHost(null);
    setForm(EMPTY_FORM);
    setFormError(null);
    setModalOpen(true);
  };

  const openEdit = (h: HostDto) => {
    setEditingHost(h);
    setForm({
      id: h.id,
      name: h.name,
      address: h.address,
      port: h.port,
      username: h.username,
      authType: h.authType,
      password: '',
      clearPassword: false,
      privateKeyText: '',
      clearPrivateKey: false,
      privateKeyPath: h.privateKeyPath ?? '',
      passphrase: '',
      clearPassphrase: false,
      useSudo: h.useSudo,
      sudoPassword: '',
      clearSudoPassword: false,
    });
    setFormError(null);
    setModalOpen(true);
  };

  const handleTest = async (host: HostDto) => {
    setProbingId(host.id);
    setActionError(null);
    try {
      const res = await hostsApi.testConnection(host.id);
      setProbeBanner({ hostName: host.name, result: res });
      void queryClient.invalidateQueries({ queryKey: ['hosts'] });
    } catch (err) {
      if (err instanceof ApiError && err.code === 'HOST_KEY_MISMATCH' && err.details) {
        setFingerprintMismatch({
          hostId: host.id,
          hostName: host.name,
          expectedFingerprint: String(err.details.expectedFingerprint ?? ''),
          actualFingerprint: String(err.details.actualFingerprint ?? ''),
        });
      } else {
        setActionError(err instanceof Error ? err.message : '连接探测失败');
      }
    } finally {
      setProbingId(null);
    }
  };

  const handleTrustNewFingerprint = async () => {
    if (!fingerprintMismatch) return;
    await hostsApi.trustFingerprint(fingerprintMismatch.hostId, fingerprintMismatch.actualFingerprint);
    const target = hosts.find((h) => h.id === fingerprintMismatch.hostId);
    setFingerprintMismatch(null);
    if (target) {
      await handleTest(target);
    }
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold tracking-tight">服务器资产管理</h1>
          <p className="text-sm text-slate-500 dark:text-slate-400 mt-1">
            所有密码、私钥与 sudo 凭据均采用 Windows DPAPI 本地加密保存，支持 SSH/SFTP 双通道与 Ubuntu 环境探测
          </p>
        </div>
        <button
          type="button"
          onClick={openCreate}
          className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
        >
          <Plus className="w-4 h-4" />
          添加服务器
        </button>
      </div>

      {actionError && (
        <div className="p-3.5 rounded-xl bg-rose-500/10 border border-rose-500/30 text-sm text-rose-500 flex justify-between items-center">
          <span>{actionError}</span>
          <button onClick={() => setActionError(null)} className="text-xs underline">关闭</button>
        </div>
      )}

      {probeBanner && (
        <div className="p-4 rounded-xl bg-emerald-500/10 border border-emerald-500/30 space-y-2">
          <div className="flex items-center justify-between">
            <div className="flex items-center gap-2 font-semibold text-sm text-emerald-600 dark:text-emerald-400">
              <CheckCircle2 className="w-4 h-4" />
              <span>[{probeBanner.hostName}] 连通性探测成功 (SSH + SFTP)</span>
            </div>
            <button onClick={() => setProbeBanner(null)} className="text-xs text-slate-400 hover:text-slate-200">
              <X className="w-4 h-4" />
            </button>
          </div>
          <div className="grid grid-cols-1 md:grid-cols-3 gap-2 text-xs text-slate-600 dark:text-slate-300">
            <div>系统：{probeBanner.result.osPrettyName || '-'} ({probeBanner.result.kernelVersion})</div>
            <div>算力：{probeBanner.result.cpuCores} 核 · 内存 {probeBanner.result.memoryUsedMb}/{probeBanner.result.memoryTotalMb} MB</div>
            <div>磁盘：{probeBanner.result.diskRootSummary} · {probeBanner.result.sudoNote}</div>
          </div>
          <div className="flex flex-wrap gap-1.5 pt-1 text-[11px]">
            <span className="px-2 py-0.5 rounded bg-slate-800/60 text-slate-200 font-mono">
              指纹: {probeBanner.result.fingerprint}
            </span>
            {probeBanner.result.dotnetRuntimes.map((rt) => (
              <span key={rt} className="px-2 py-0.5 rounded bg-indigo-500/15 text-indigo-500 font-mono">{rt}</span>
            ))}
          </div>
        </div>
      )}

      {hosts.length === 0 ? (
        <div className="p-12 rounded-xl border border-dashed border-slate-300 dark:border-slate-700 text-center space-y-3">
          <Server className="w-10 h-10 text-slate-400 mx-auto" />
          <div className="text-sm font-medium">尚未配置远端 Ubuntu 服务器</div>
          <button
            type="button"
            onClick={openCreate}
            className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500"
          >
            <Plus className="w-4 h-4" /> 立即添加第一台服务器
          </button>
        </div>
      ) : (
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
          {hosts.map((host) => {
            const probe = host.lastProbe;
            return (
              <div
                key={host.id}
                className="p-5 rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900/60 flex flex-col justify-between gap-4"
              >
                <div className="space-y-3">
                  <div className="flex items-start justify-between gap-3">
                    <div>
                      <div className="flex items-center gap-2">
                        <h3 className="font-semibold text-base">{host.name}</h3>
                        <span className="px-2 py-0.5 text-[11px] rounded-full bg-slate-100 dark:bg-slate-800 text-slate-600 dark:text-slate-300 font-mono">
                          {host.authType === 'Password' ? '密码认证' : 'SSH 密钥'}
                        </span>
                        {host.useSudo && (
                          <span className="px-2 py-0.5 text-[11px] rounded-full bg-indigo-500/15 text-indigo-500">
                            sudo
                          </span>
                        )}
                      </div>
                      <div className="text-xs font-mono text-slate-500 mt-1">
                        {host.username}@{host.address}:{host.port}
                      </div>
                    </div>

                    <div className="flex items-center gap-1">
                      <button
                        type="button"
                        onClick={() => openEdit(host)}
                        className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 dark:hover:text-slate-200 hover:bg-slate-100 dark:hover:bg-slate-800"
                        title="编辑"
                      >
                        <Pencil className="w-4 h-4" />
                      </button>
                      <button
                        type="button"
                        onClick={() => setDeleteTarget(host)}
                        className="p-1.5 rounded-lg text-slate-400 hover:text-rose-500 hover:bg-rose-500/10"
                        title="删除"
                      >
                        <Trash2 className="w-4 h-4" />
                      </button>
                    </div>
                  </div>

                  {probe ? (
                    <div className="p-3 rounded-lg bg-slate-50 dark:bg-slate-950/60 border border-slate-200/80 dark:border-slate-800 text-xs space-y-2">
                      <div className="flex items-center justify-between">
                        <span className="font-medium text-slate-700 dark:text-slate-200">{probe.osPrettyName || 'Linux'}</span>
                        <span className="text-emerald-500 font-mono">SSH + SFTP 就绪</span>
                      </div>
                      <div className="flex flex-wrap gap-4 text-slate-500">
                        <span className="inline-flex items-center gap-1">
                          <Cpu className="w-3.5 h-3.5" /> {probe.cpuCores} 核 · RAM {probe.memoryUsedMb}/{probe.memoryTotalMb}MB
                        </span>
                        <span className="inline-flex items-center gap-1">
                          <HardDrive className="w-3.5 h-3.5" /> {probe.diskRootSummary}
                        </span>
                      </div>
                      {probe.dotnetRuntimes.length > 0 && (
                        <div className="flex flex-wrap gap-1 pt-0.5">
                          {probe.dotnetRuntimes.slice(0, 3).map((r) => (
                            <span key={r} className="px-1.5 py-0.5 rounded bg-indigo-500/10 text-indigo-500 font-mono text-[10px]">
                              {r}
                            </span>
                          ))}
                        </div>
                      )}
                    </div>
                  ) : (
                    <div className="p-3 rounded-lg bg-slate-50 dark:bg-slate-950/40 border border-dashed border-slate-200 dark:border-slate-800 text-xs text-slate-400">
                      尚未测试连接，点击下方“一键测试连接”探测环境信息与主机指纹
                    </div>
                  )}
                </div>

                <div className="flex items-center justify-between pt-2 border-t border-slate-100 dark:border-slate-800/70">
                  <Link
                    to={`/services?hostId=${host.id}`}
                    className="inline-flex items-center gap-1.5 text-xs font-medium text-slate-600 dark:text-slate-300 hover:text-indigo-500"
                  >
                    <Activity className="w-3.5 h-3.5" />
                    管理 systemd 服务
                  </Link>

                  <button
                    type="button"
                    disabled={probingId === host.id}
                    onClick={() => void handleTest(host)}
                    className="inline-flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium rounded-lg border border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400 hover:bg-indigo-500/20 disabled:opacity-50"
                  >
                    {probingId === host.id ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Wifi className="w-3.5 h-3.5" />}
                    一键测试连接
                  </button>
                </div>
              </div>
            );
          })}
        </div>
      )}

      {/* Create/Edit Host Modal */}
      {modalOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
          <div className="w-full max-w-2xl rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col max-h-[90vh]">
            <div className="flex items-center justify-between px-5 py-4 border-b border-slate-200 dark:border-slate-800">
              <div className="flex items-center gap-2">
                <KeyRound className="w-5 h-5 text-indigo-500" />
                <h3 className="font-semibold text-base">{editingHost ? '编辑服务器配置' : '添加远端服务器'}</h3>
              </div>
              <button onClick={() => setModalOpen(false)} className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800">
                <X className="w-4 h-4" />
              </button>
            </div>

            <form
              onSubmit={(e) => {
                e.preventDefault();
                saveMutation.mutate(form);
              }}
              className="flex-1 overflow-y-auto p-5 space-y-4"
            >
              {formError && (
                <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500">{formError}</div>
              )}

              <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">服务器别名 *</label>
                  <input
                    required
                    value={form.name}
                    onChange={(e) => setForm({ ...form, name: e.target.value })}
                    placeholder="例如：生产主节点 (Ubuntu 24.04)"
                    className="w-full px-3 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">登录用户名 *</label>
                  <input
                    required
                    value={form.username}
                    onChange={(e) => setForm({ ...form, username: e.target.value })}
                    placeholder="ubuntu / root"
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              </div>

              <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
                <div className="md:col-span-2">
                  <label className="block text-xs font-medium text-slate-500 mb-1">IP 地址或域名 *</label>
                  <input
                    required
                    value={form.address}
                    onChange={(e) => setForm({ ...form, address: e.target.value })}
                    placeholder="192.168.1.100 或 prod.example.com"
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">SSH 端口</label>
                  <input
                    type="number"
                    min={1}
                    max={65535}
                    value={form.port}
                    onChange={(e) => setForm({ ...form, port: Number(e.target.value) || 22 })}
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              </div>

              <div>
                <label className="block text-xs font-medium text-slate-500 mb-1">认证方式</label>
                <div className="grid grid-cols-3 gap-2">
                  {(
                    [
                      ['Password', '密码认证'],
                      ['PrivateKeyText', '私钥文本'],
                      ['PrivateKeyFile', '本地私钥文件'],
                    ] as [AuthType, string][]
                  ).map(([val, label]) => (
                    <button
                      key={val}
                      type="button"
                      onClick={() => setForm({ ...form, authType: val })}
                      className={`py-2 px-3 text-xs font-medium rounded-lg border transition-colors ${
                        form.authType === val
                          ? 'border-indigo-500 bg-indigo-500/15 text-indigo-600 dark:text-indigo-400'
                          : 'border-slate-300 dark:border-slate-700 text-slate-600 dark:text-slate-300'
                      }`}
                    >
                      {label}
                    </button>
                  ))}
                </div>
              </div>

              {form.authType === 'Password' && (
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">
                    SSH 登录密码 {editingHost?.hasPassword && <span className="text-emerald-500">(已加密保存，留空则保持不变)</span>}
                  </label>
                  <input
                    type="password"
                    value={form.password}
                    onChange={(e) => setForm({ ...form, password: e.target.value, clearPassword: false })}
                    placeholder={editingHost?.hasPassword ? '•••••••• (输入新密码以替换)' : '输入 SSH 密码'}
                    className="w-full px-3 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              )}

              {form.authType === 'PrivateKeyText' && (
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">
                    SSH 私钥文本 {editingHost?.hasPrivateKey && <span className="text-emerald-500">(已加密保存，留空则保持不变)</span>}
                  </label>
                  <textarea
                    rows={4}
                    value={form.privateKeyText}
                    onChange={(e) => setForm({ ...form, privateKeyText: e.target.value, clearPrivateKey: false })}
                    placeholder="-----BEGIN OPENSSH PRIVATE KEY-----"
                    className="w-full px-3 py-2 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              )}

              {form.authType === 'PrivateKeyFile' && (
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">本地 Windows 私钥路径</label>
                  <input
                    value={form.privateKeyPath}
                    onChange={(e) => setForm({ ...form, privateKeyPath: e.target.value })}
                    placeholder="C:\Users\Administrator\.ssh\id_ed25519"
                    className="w-full px-3 py-2 text-sm font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              )}

              {form.authType !== 'Password' && (
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">
                    私钥密码短语 Passphrase (可选) {editingHost?.hasPassphrase && <span className="text-emerald-500">(已加密保存)</span>}
                  </label>
                  <input
                    type="password"
                    value={form.passphrase}
                    onChange={(e) => setForm({ ...form, passphrase: e.target.value, clearPassphrase: false })}
                    placeholder="若私钥无密码可留空"
                    className="w-full px-3 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
                  />
                </div>
              )}

              {/* Sudo Section */}
              <div className="p-3.5 rounded-xl border border-slate-200 dark:border-slate-800 bg-slate-50/70 dark:bg-slate-950/50 space-y-3">
                <label className="flex items-center gap-2 text-sm font-medium cursor-pointer">
                  <input
                    type="checkbox"
                    checked={form.useSudo}
                    onChange={(e) => setForm({ ...form, useSudo: e.target.checked })}
                    className="rounded border-slate-300 text-indigo-600"
                  />
                  启用 sudo 提权（非 root 用户管理 /etc/systemd/system 与部署受保护目录时建议开启）
                </label>

                {form.useSudo && (
                  <div>
                    <label className="block text-xs text-slate-500 mb-1">
                      sudo 提权密码（若已配 NOPASSWD 可留空；配置后自动经 stdin 注入且日志脱敏）
                      {editingHost?.hasSudoPassword && <span className="text-emerald-500 ml-1">· 已加密保存</span>}
                    </label>
                    <input
                      type="password"
                      value={form.sudoPassword}
                      onChange={(e) => setForm({ ...form, sudoPassword: e.target.value, clearSudoPassword: false })}
                      placeholder={editingHost?.hasSudoPassword ? '•••••••• (留空保持不变)' : 'NOPASSWD 用户可留空'}
                      className="w-full px-3 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900"
                    />
                  </div>
                )}
              </div>

              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setModalOpen(false)}
                  className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800"
                >
                  取消
                </button>
                <button
                  type="submit"
                  disabled={saveMutation.isPending}
                  className="px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50"
                >
                  {saveMutation.isPending ? '保存中...' : '保存服务器'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* TOFU Fingerprint Mismatch Warning Modal */}
      {fingerprintMismatch && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
          <div className="w-full max-w-lg rounded-xl border border-rose-500/40 bg-white dark:bg-slate-900 shadow-2xl p-6 space-y-4">
            <div className="flex items-center gap-2.5 text-rose-500">
              <ShieldAlert className="w-6 h-6" />
              <h3 className="font-semibold text-base">SSH 主机公钥指纹发生变更！</h3>
            </div>
            <p className="text-xs text-slate-600 dark:text-slate-300 leading-relaxed">
              服务器 <strong>{fingerprintMismatch.hostName}</strong> 返回的公钥指纹与本地保存的 TOFU 记录不一致，这可能是服务器重装系统所致，也可能是潜在的中间人劫持。
            </p>
            <div className="p-3 rounded-lg bg-slate-950 text-xs font-mono space-y-1.5 break-all">
              <div className="text-slate-400">预期指纹：{fingerprintMismatch.expectedFingerprint}</div>
              <div className="text-amber-400">实际指纹：{fingerprintMismatch.actualFingerprint}</div>
            </div>
            <div className="flex justify-end gap-2">
              <button
                type="button"
                onClick={() => setFingerprintMismatch(null)}
                className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700"
              >
                中止连接
              </button>
              <button
                type="button"
                onClick={() => void handleTrustNewFingerprint()}
                className="px-4 py-2 text-sm font-medium rounded-lg bg-rose-600 text-white hover:bg-rose-500"
              >
                我已核实安全，更新信任指纹
              </button>
            </div>
          </div>
        </div>
      )}

      <ConfirmModal
        open={Boolean(deleteTarget)}
        title="删除服务器配置"
        description={`确定要永久删除服务器 [${deleteTarget?.name}] 吗？已加密存储的连接凭据也将一并清除。`}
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
