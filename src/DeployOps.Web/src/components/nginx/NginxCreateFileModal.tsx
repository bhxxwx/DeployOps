import { useEffect, useState } from 'react';
import { Loader2, Plus, X } from 'lucide-react';
import { nginxApi } from '../../api/client';
import type { NginxTemplateKey, SaveNginxFileResultDto } from '../../api/types';

interface NginxCreateFileModalProps {
  open: boolean;
  hostId: number;
  initialDirPreset?: 'sites-available' | 'conf.d' | 'snippets' | 'custom';
  onClose: () => void;
  onCreated: (relativePath: string, result: SaveNginxFileResultDto) => void;
}

const TEMPLATE_OPTIONS: {
  key: NginxTemplateKey;
  title: string;
  desc: string;
  needsDomain?: boolean;
  needsPort?: boolean;
  needsRoot?: boolean;
  suggestedDir?: 'sites-available' | 'snippets';
}[] = [
  {
    key: 'aspnet-proxy',
    title: 'ASP.NET Core + WebSocket 代理',
    desc: '包含 Upgrade / Connection / X-Forwarded-* 与长超时，适配 Kestrel 与 SignalR',
    needsDomain: true,
    needsPort: true,
    suggestedDir: 'sites-available',
  },
  {
    key: 'reverse-proxy',
    title: '标准 HTTP 反向代理',
    desc: '常规 80 端口反代至本机端口，含常用转发头',
    needsDomain: true,
    needsPort: true,
    suggestedDir: 'sites-available',
  },
  {
    key: 'https-proxy',
    title: 'HTTPS (443) + 301 重定向',
    desc: 'HTTP 自动跳 HTTPS，预填 Let’s Encrypt 证书路径与反代规则',
    needsDomain: true,
    needsPort: true,
    suggestedDir: 'sites-available',
  },
  {
    key: 'static-spa',
    title: '静态站点 / Vue·React SPA',
    desc: '含 try_files $uri $uri/ /index.html 与静态资源缓存头',
    needsDomain: true,
    needsRoot: true,
    suggestedDir: 'sites-available',
  },
  {
    key: 'snippet-proxy-headers',
    title: '公共代理转发片段 (Snippet)',
    desc: '可被站点通过 include snippets/... 复用的 WebSocket 与代理头片段',
    suggestedDir: 'snippets',
  },
  {
    key: 'snippet-security-headers',
    title: '安全响应头与 Gzip 片段',
    desc: '常用安全响应头与 Gzip 压缩配置片段',
    suggestedDir: 'snippets',
  },
  {
    key: 'blank',
    title: '空白配置文件',
    desc: '仅包含基础注释，适合自定义或公共参数文件',
  },
];

export function NginxCreateFileModal({
  open,
  hostId,
  initialDirPreset = 'sites-available',
  onClose,
  onCreated,
}: NginxCreateFileModalProps) {
  const [dirPreset, setDirPreset] = useState<'sites-available' | 'conf.d' | 'snippets' | 'custom'>(initialDirPreset);
  const [fileName, setFileName] = useState('myapp.conf');
  const [templateKey, setTemplateKey] = useState<NginxTemplateKey>('aspnet-proxy');
  const [domain, setDomain] = useState('app.example.com');
  const [upstreamPort, setUpstreamPort] = useState(5000);
  const [rootPath, setRootPath] = useState('/var/www/html');
  const [enableSite, setEnableSite] = useState(true);
  const [validateBeforeApply, setValidateBeforeApply] = useState(true);
  const [reloadAfterSave, setReloadAfterSave] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    setDirPreset(initialDirPreset);
    setFileName(initialDirPreset === 'snippets' ? 'custom-snippet.conf' : initialDirPreset === 'custom' ? 'custom_params' : 'myapp.conf');
    setTemplateKey(initialDirPreset === 'snippets' ? 'snippet-proxy-headers' : initialDirPreset === 'custom' ? 'blank' : 'aspnet-proxy');
    setDomain('app.example.com');
    setUpstreamPort(5000);
    setRootPath('/var/www/html');
    setEnableSite(initialDirPreset === 'sites-available');
    setValidateBeforeApply(true);
    setReloadAfterSave(false);
    setError(null);
  }, [open, initialDirPreset]);

  if (!open) return null;

  const selectedTemplate = TEMPLATE_OPTIONS.find((t) => t.key === templateKey) ?? TEMPLATE_OPTIONS[0];
  const cleanName = fileName.trim().replace(/^\/+/, '');
  const resolvedRelPath = dirPreset === 'custom' ? cleanName : `${dirPreset}/${cleanName}`;
  const isSitesAvailSingle =
    resolvedRelPath.startsWith('sites-available/') && !resolvedRelPath.slice('sites-available/'.length).includes('/');

  const handleSubmit = async () => {
    if (!cleanName) {
      setError('请输入文件名或相对路径。');
      return;
    }

    setSaving(true);
    setError(null);
    try {
      const res = await nginxApi.createFile(hostId, {
        relativePath: resolvedRelPath,
        templateKey,
        domain: selectedTemplate.needsDomain ? domain.trim() || null : null,
        upstreamPort: selectedTemplate.needsPort ? Number(upstreamPort) || 5000 : null,
        rootPath: selectedTemplate.needsRoot ? rootPath.trim() || null : null,
        enableSite: isSitesAvailSingle && enableSite,
        validateBeforeApply,
        reloadAfterSave,
      });

      if (!res.success) {
        setError(`${res.message}${res.output ? `\n${res.output}` : ''}`);
        return;
      }

      onCreated(res.relativePath, res);
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : '创建配置文件失败');
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 backdrop-blur-xs p-4">
      <div className="w-full max-w-2xl rounded-xl border border-slate-200 dark:border-slate-800 bg-white dark:bg-slate-900 shadow-2xl flex flex-col max-h-[90vh]">
        <div className="flex items-center justify-between px-5 py-4 border-b border-slate-200 dark:border-slate-800">
          <div>
            <h3 className="font-semibold text-base text-slate-900 dark:text-slate-100">新建 Nginx 配置文件 / 片段</h3>
            <p className="text-xs text-slate-500 mt-0.5">
              可选择预设模板快速生成站点、配置片段或公共参数文件，并支持创建后自动校验。
            </p>
          </div>
          <button
            type="button"
            disabled={saving}
            onClick={onClose}
            className="p-1 rounded-lg text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="flex-1 overflow-y-auto p-5 space-y-4">
          {error && (
            <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-xs text-rose-500 whitespace-pre-wrap font-mono">
              {error}
            </div>
          )}

          {/* Directory Preset */}
          <div className="space-y-1.5">
            <label className="block text-xs font-medium text-slate-500">存放位置</label>
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-2">
              {[
                { id: 'sites-available' as const, label: 'sites-available/', desc: '标准站点目录' },
                { id: 'conf.d' as const, label: 'conf.d/', desc: '自动加载站点' },
                { id: 'snippets' as const, label: 'snippets/', desc: '配置片段目录' },
                { id: 'custom' as const, label: '自定义路径', desc: '公共参数/其他' },
              ].map((opt) => (
                <button
                  key={opt.id}
                  type="button"
                  onClick={() => setDirPreset(opt.id)}
                  className={`text-left p-2 rounded-lg border transition-colors ${
                    dirPreset === opt.id
                      ? 'border-indigo-500 bg-indigo-500/10 text-indigo-700 dark:text-indigo-300'
                      : 'border-slate-200 dark:border-slate-700 hover:bg-slate-50 dark:hover:bg-slate-800/50'
                  }`}
                >
                  <div className="text-xs font-mono font-semibold">{opt.label}</div>
                  <div className="text-[11px] text-slate-500 dark:text-slate-400">{opt.desc}</div>
                </button>
              ))}
            </div>
          </div>

          {/* File name */}
          <div>
            <label className="block text-xs font-medium text-slate-500 mb-1">
              {dirPreset === 'custom' ? '相对 /etc/nginx 的路径 *' : '配置文件名 *'}
            </label>
            <div className="flex items-center rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 overflow-hidden">
              {dirPreset !== 'custom' && (
                <span className="px-3 py-2 text-xs font-mono text-slate-500 bg-slate-100 dark:bg-slate-900 border-r border-slate-200 dark:border-slate-800">
                  /etc/nginx/{dirPreset}/
                </span>
              )}
              <input
                type="text"
                value={fileName}
                onChange={(e) => setFileName(e.target.value)}
                placeholder={dirPreset === 'custom' ? '例如: custom_params 或 stream.d/app.conf' : '例如: api.example.com.conf'}
                className="flex-1 px-3 py-2 text-sm font-mono bg-transparent focus:outline-none"
              />
            </div>
            <p className="text-[11px] text-slate-400 mt-1 font-mono">
              目标路径: /etc/nginx/{resolvedRelPath || '...'}
            </p>
          </div>

          {/* Template selector */}
          <div className="space-y-1.5">
            <label className="block text-xs font-medium text-slate-500">起始模板</label>
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
              {TEMPLATE_OPTIONS.map((tpl) => (
                <button
                  key={tpl.key}
                  type="button"
                  onClick={() => setTemplateKey(tpl.key)}
                  className={`text-left p-2.5 rounded-lg border transition-colors ${
                    templateKey === tpl.key
                      ? 'border-indigo-500 bg-indigo-500/10 text-indigo-700 dark:text-indigo-300'
                      : 'border-slate-200 dark:border-slate-700 hover:bg-slate-50 dark:hover:bg-slate-800/50'
                  }`}
                >
                  <div className="text-xs font-semibold">{tpl.title}</div>
                  <div className="text-[11px] text-slate-500 dark:text-slate-400 mt-0.5 leading-snug">{tpl.desc}</div>
                </button>
              ))}
            </div>
          </div>

          {/* Template parameters */}
          {(selectedTemplate.needsDomain || selectedTemplate.needsPort || selectedTemplate.needsRoot) && (
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 p-3 rounded-lg border border-slate-200 dark:border-slate-800 bg-slate-50/70 dark:bg-slate-950/40">
              {selectedTemplate.needsDomain && (
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">域名 (server_name)</label>
                  <input
                    type="text"
                    value={domain}
                    onChange={(e) => setDomain(e.target.value)}
                    placeholder="app.example.com"
                    className="w-full px-3 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900"
                  />
                </div>
              )}
              {selectedTemplate.needsPort && (
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">后端上游端口 (127.0.0.1:PORT)</label>
                  <input
                    type="number"
                    min={1}
                    max={65535}
                    value={upstreamPort}
                    onChange={(e) => setUpstreamPort(Number(e.target.value) || 5000)}
                    className="w-full px-3 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900"
                  />
                </div>
              )}
              {selectedTemplate.needsRoot && (
                <div>
                  <label className="block text-xs font-medium text-slate-500 mb-1">静态文件根目录 (root)</label>
                  <input
                    type="text"
                    value={rootPath}
                    onChange={(e) => setRootPath(e.target.value)}
                    placeholder="/var/www/html"
                    className="w-full px-3 py-1.5 text-xs font-mono rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-900"
                  />
                </div>
              )}
            </div>
          )}

          {/* Options */}
          <div className="flex flex-wrap items-center gap-4 text-xs text-slate-600 dark:text-slate-300">
            {isSitesAvailSingle && (
              <label className="inline-flex items-center gap-1.5 cursor-pointer">
                <input
                  type="checkbox"
                  checked={enableSite}
                  onChange={(e) => setEnableSite(e.target.checked)}
                  className="rounded border-slate-300 text-indigo-600"
                />
                <span>创建后立即启用 (软链接到 sites-enabled/)</span>
              </label>
            )}
            <label className="inline-flex items-center gap-1.5 cursor-pointer">
              <input
                type="checkbox"
                checked={validateBeforeApply}
                onChange={(e) => setValidateBeforeApply(e.target.checked)}
                className="rounded border-slate-300 text-indigo-600"
              />
              <span>创建后执行 nginx -t 校验（失败自动回滚）</span>
            </label>
            <label className="inline-flex items-center gap-1.5 cursor-pointer">
              <input
                type="checkbox"
                checked={reloadAfterSave}
                onChange={(e) => setReloadAfterSave(e.target.checked)}
                className="rounded border-slate-300 text-indigo-600"
              />
              <span>成功后重载 Nginx</span>
            </label>
          </div>
        </div>

        <div className="px-5 py-3.5 bg-slate-50 dark:bg-slate-900/60 border-t border-slate-200 dark:border-slate-800 flex justify-end gap-2">
          <button
            type="button"
            disabled={saving}
            onClick={onClose}
            className="px-4 py-2 text-sm rounded-lg border border-slate-300 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800 disabled:opacity-50"
          >
            取消
          </button>
          <button
            type="button"
            disabled={saving}
            onClick={() => void handleSubmit()}
            className="inline-flex items-center gap-1.5 px-4 py-2 text-sm font-medium rounded-lg bg-indigo-600 text-white hover:bg-indigo-500 disabled:opacity-50"
          >
            {saving ? <Loader2 className="w-4 h-4 animate-spin" /> : <Plus className="w-4 h-4" />}
            {saving ? '创建中...' : '创建并打开编辑'}
          </button>
        </div>
      </div>
    </div>
  );
}
