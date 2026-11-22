import { NavLink, Outlet, useLocation } from 'react-router-dom';
import {
  Activity,
  FolderGit2,
  Globe,
  LayoutDashboard,
  Lock,
  Moon,
  PanelLeftClose,
  PanelLeftOpen,
  Rocket,
  Server,
  ShieldCheck,
  Sun,
  Terminal,
} from 'lucide-react';
import { useAppStore } from '../stores/appStore';
import { DeployLogDrawer } from './DeployLogDrawer';
import { JournalctlDrawer } from './JournalctlDrawer';

const NAV_ITEMS = [
  { to: '/', label: '仪表盘总览', icon: LayoutDashboard, end: true },
  { to: '/hosts', label: '服务器资产', icon: Server },
  { to: '/projects', label: '应用与发布', icon: FolderGit2 },
  { to: '/services', label: 'systemd 服务中心', icon: Activity },
  { to: '/nginx', label: 'Nginx 管理', icon: Globe },
  { to: '/certbot', label: 'Certbot 证书管理', icon: ShieldCheck },
];

export function AppLayout() {
  const {
    theme,
    toggleTheme,
    sidebarCollapsed,
    toggleSidebar,
    drawerOpen,
    setDrawerOpen,
    drawerHeight,
    activeStatus,
    activeRunId,
  } = useAppStore();
  const location = useLocation();

  const currentNav = NAV_ITEMS.find((n) => (n.end ? location.pathname === n.to : location.pathname.startsWith(n.to)));

  return (
    <div className="h-screen overflow-hidden flex bg-slate-50 text-slate-900 dark:bg-slate-950 dark:text-slate-100">
      {/* Sidebar */}
      <aside
        className={`h-full shrink-0 border-r border-slate-200 dark:border-slate-800/80 bg-white dark:bg-slate-900/70 flex flex-col transition-all duration-200 ${
          sidebarCollapsed ? 'w-16' : 'w-60'
        }`}
      >
        <div
          className={`h-14 shrink-0 border-b border-slate-200 dark:border-slate-800 flex items-center ${
            sidebarCollapsed ? 'justify-center px-2' : 'justify-between px-4'
          }`}
        >
          {!sidebarCollapsed && (
            <div className="flex items-center gap-2.5 min-w-0">
              <div className="w-8 h-8 rounded-lg bg-indigo-600 text-white flex items-center justify-center shadow-sm shrink-0">
                <Rocket className="w-4 h-4" />
              </div>
              <div className="min-w-0">
                <div className="font-bold text-sm tracking-tight truncate">DeployOps</div>
                <div className="text-[11px] text-slate-500 dark:text-slate-400 truncate">Windows → Ubuntu</div>
              </div>
            </div>
          )}

          <button
            type="button"
            onClick={toggleSidebar}
            className="p-1.5 rounded-lg text-slate-500 hover:text-slate-900 dark:text-slate-400 dark:hover:text-slate-100 hover:bg-slate-100 dark:hover:bg-slate-800 transition-colors shrink-0"
            title={sidebarCollapsed ? '展开侧边栏' : '收起侧边栏'}
            aria-label={sidebarCollapsed ? '展开侧边栏' : '收起侧边栏'}
          >
            {sidebarCollapsed ? <PanelLeftOpen className="w-4 h-4" /> : <PanelLeftClose className="w-4 h-4" />}
          </button>
        </div>

        <nav className="flex-1 overflow-y-auto p-2.5 space-y-1">
          {NAV_ITEMS.map((item) => {
            const Icon = item.icon;
            return (
              <NavLink
                key={item.to}
                to={item.to}
                end={item.end}
                title={sidebarCollapsed ? item.label : undefined}
                className={({ isActive }) =>
                  `flex items-center ${
                    sidebarCollapsed ? 'justify-center px-0' : 'gap-2.5 px-3'
                  } py-2.5 rounded-lg text-sm font-medium transition-colors ${
                    isActive
                      ? 'bg-indigo-50 text-indigo-700 dark:bg-indigo-500/15 dark:text-indigo-300'
                      : 'text-slate-600 dark:text-slate-400 hover:bg-slate-100 dark:hover:bg-slate-800/60 hover:text-slate-900 dark:hover:text-slate-100'
                  }`
                }
              >
                <Icon className="w-4 h-4 shrink-0" />
                {!sidebarCollapsed && <span className="truncate">{item.label}</span>}
              </NavLink>
            );
          })}
        </nav>

        {sidebarCollapsed ? (
          <div
            className="p-3 border-t border-slate-200 dark:border-slate-800 flex items-center justify-center shrink-0"
            title="监听范围: 127.0.0.1 · 凭据保护: Windows DPAPI"
          >
            <Lock className="w-3.5 h-3.5 text-emerald-500" />
          </div>
        ) : (
          <div className="p-3 border-t border-slate-200 dark:border-slate-800 text-xs text-slate-500 dark:text-slate-400 space-y-1 shrink-0">
            <div className="flex items-center justify-between">
              <span>监听范围</span>
              <span className="font-mono text-emerald-600 dark:text-emerald-400">127.0.0.1</span>
            </div>
            <div className="flex items-center justify-between">
              <span>凭据保护</span>
              <span>Windows DPAPI</span>
            </div>
          </div>
        )}
      </aside>

      {/* Main Content Area */}
      <div className="flex-1 flex flex-col min-w-0 h-full overflow-hidden">
        <header className="h-14 shrink-0 px-6 border-b border-slate-200 dark:border-slate-800/80 bg-white/80 dark:bg-slate-900/50 backdrop-blur-xs flex items-center justify-between z-20">
          <div className="flex items-center gap-2 text-sm font-medium text-slate-700 dark:text-slate-200">
            <span>{currentNav?.label ?? '项目详情与发布'}</span>
          </div>

          <div className="flex items-center gap-2.5">
            <button
              type="button"
              onClick={() => setDrawerOpen(!drawerOpen)}
              className={`inline-flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium rounded-lg border transition-colors ${
                activeStatus === 'Running'
                  ? 'border-sky-500/40 bg-sky-500/10 text-sky-600 dark:text-sky-400'
                  : drawerOpen
                  ? 'border-indigo-500/40 bg-indigo-500/10 text-indigo-600 dark:text-indigo-400'
                  : 'border-slate-200 dark:border-slate-700 hover:bg-slate-100 dark:hover:bg-slate-800'
              }`}
            >
              <Terminal className="w-3.5 h-3.5" />
              <span>{activeRunId ? '部署终端' : '实时控制台'}</span>
              {activeStatus === 'Running' && <span className="w-2 h-2 rounded-full bg-sky-500 animate-ping" />}
            </button>

            <button
              type="button"
              onClick={toggleTheme}
              className="p-2 rounded-lg border border-slate-200 dark:border-slate-700 text-slate-600 dark:text-slate-300 hover:bg-slate-100 dark:hover:bg-slate-800"
              title={theme === 'dark' ? '切换浅色主题' : '切换暗色主题'}
            >
              {theme === 'dark' ? <Sun className="w-4 h-4" /> : <Moon className="w-4 h-4" />}
            </button>
          </div>
        </header>

        <main className="flex-1 overflow-y-auto">
          <div
            className="p-6 max-w-7xl w-full mx-auto"
            style={{ paddingBottom: drawerOpen ? drawerHeight + 24 : 24 }}
          >
            <Outlet />
          </div>
        </main>
      </div>

      <DeployLogDrawer />
      <JournalctlDrawer />
    </div>
  );
}
