import { create } from 'zustand';

export interface DeployLogEntry {
  timestamp: string;
  stage: string;
  level: string;
  message: string;
}

export interface TransferProgressState {
  uploadedBytes: number;
  totalBytes: number;
  percentage: number;
  speedBytesPerSec: number;
}

interface AppState {
  theme: 'dark' | 'light';
  toggleTheme: () => void;

  sidebarCollapsed: boolean;
  toggleSidebar: () => void;

  // Bottom VS Code-style Deploy Terminal & App Logs Drawer
  drawerOpen: boolean;
  drawerTab: 'deploy' | 'app-logs';
  drawerHeight: number;
  activeRunId: string | null;
  activeProjectId: number | null;
  activeProjectName: string | null;
  activeHostId: number | null;
  activeBoundUnit: string | null;
  activeStatus: string;
  currentStage: string;
  logs: DeployLogEntry[];
  transferProgress: TransferProgressState | null;
  errorMessage: string | null;

  setDrawerOpen: (open: boolean) => void;
  setDrawerTab: (tab: 'deploy' | 'app-logs') => void;
  openDrawerTab: (tab: 'deploy' | 'app-logs') => void;
  setDrawerHeight: (h: number) => void;
  startTrackingRun: (meta: {
    runId: string;
    projectId: number;
    projectName: string;
    hostId: number;
    boundServiceUnit?: string | null;
  }) => void;
  loadHistoricalLog: (meta: {
    runId: string;
    projectId: number;
    projectName: string;
    hostId: number;
    boundServiceUnit?: string | null;
    status: string;
    content: string;
  }) => void;
  appendLog: (entry: DeployLogEntry) => void;
  setStage: (stage: string, status?: string) => void;
  setProgress: (p: TransferProgressState | null) => void;
  completeRun: (status: string, errorMessage?: string | null) => void;
  clearLogs: () => void;

  // Global journalctl slide-over drawer
  journalOpen: boolean;
  journalHostId: number | null;
  journalUnitName: string | null;
  openJournal: (hostId: number, unitName: string) => void;
  closeJournal: () => void;
}

function getInitialTheme(): 'dark' | 'light' {
  if (typeof window === 'undefined') return 'dark';
  const saved = window.localStorage.getItem('deployops-theme');
  if (saved === 'light' || saved === 'dark') return saved;
  return window.matchMedia?.('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
}

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage: (message: unknown) => void;
      };
    };
  }
}

function applyThemeClass(theme: 'dark' | 'light') {
  if (typeof document === 'undefined') return;
  const root = document.documentElement;
  if (theme === 'dark') {
    root.classList.add('dark');
  } else {
    root.classList.remove('dark');
  }
  window.localStorage.setItem('deployops-theme', theme);
  try {
    window.chrome?.webview?.postMessage({ type: 'theme-changed', theme });
  } catch {
    // ignore outside WebView2 host
  }
}

const initialTheme = getInitialTheme();
applyThemeClass(initialTheme);

function getInitialSidebarCollapsed(): boolean {
  if (typeof window === 'undefined') return false;
  return window.localStorage.getItem('deployops-sidebar-collapsed') === '1';
}

export const useAppStore = create<AppState>((set) => ({
  theme: initialTheme,
  toggleTheme: () =>
    set((s) => {
      const next = s.theme === 'dark' ? 'light' : 'dark';
      applyThemeClass(next);
      return { theme: next };
    }),

  sidebarCollapsed: getInitialSidebarCollapsed(),
  toggleSidebar: () =>
    set((s) => {
      const next = !s.sidebarCollapsed;
      if (typeof window !== 'undefined') {
        window.localStorage.setItem('deployops-sidebar-collapsed', next ? '1' : '0');
      }
      return { sidebarCollapsed: next };
    }),

  drawerOpen: false,
  drawerTab: 'deploy',
  drawerHeight: 320,
  activeRunId: null,
  activeProjectId: null,
  activeProjectName: null,
  activeHostId: null,
  activeBoundUnit: null,
  activeStatus: 'Idle',
  currentStage: 'Idle',
  logs: [],
  transferProgress: null,
  errorMessage: null,

  setDrawerOpen: (open) => set({ drawerOpen: open }),
  setDrawerTab: (tab) => set({ drawerTab: tab }),
  openDrawerTab: (tab) => set({ drawerOpen: true, drawerTab: tab }),
  setDrawerHeight: (h) => set({ drawerHeight: Math.max(180, Math.min(620, h)) }),

  startTrackingRun: (meta) =>
    set({
      drawerOpen: true,
      drawerTab: 'deploy',
      activeRunId: meta.runId,
      activeProjectId: meta.projectId,
      activeProjectName: meta.projectName,
      activeHostId: meta.hostId,
      activeBoundUnit: meta.boundServiceUnit ?? null,
      activeStatus: 'Running',
      currentStage: 'Initializing',
      logs: [
        {
          timestamp: new Date().toISOString(),
          stage: 'Initializing',
          level: 'Info',
          message: `已提交部署任务 ${meta.runId}，正在连接实时日志流...`,
        },
      ],
      transferProgress: null,
      errorMessage: null,
    }),

  loadHistoricalLog: (meta) =>
    set({
      drawerOpen: true,
      drawerTab: 'deploy',
      activeRunId: meta.runId,
      activeProjectId: meta.projectId,
      activeProjectName: meta.projectName,
      activeHostId: meta.hostId,
      activeBoundUnit: meta.boundServiceUnit ?? null,
      activeStatus: meta.status,
      currentStage: meta.status,
      transferProgress: null,
      errorMessage: null,
      logs: meta.content
        .split(/\r?\n/)
        .filter((l) => l.trim().length > 0)
        .map((line) => ({
          timestamp: '',
          stage: 'History',
          level: line.includes('[Error]') ? 'Error' : line.includes('[Warn]') ? 'Warn' : 'Info',
          message: line,
        })),
    }),

  appendLog: (entry) => set((s) => ({ logs: [...s.logs, entry] })),
  setStage: (stage, status) => set((s) => ({ currentStage: stage, activeStatus: status ?? s.activeStatus })),
  setProgress: (p) => set({ transferProgress: p }),
  completeRun: (status, errorMessage) =>
    set({
      activeStatus: status,
      currentStage: status,
      errorMessage: errorMessage ?? null,
    }),
  clearLogs: () => set({ logs: [] }),

  journalOpen: false,
  journalHostId: null,
  journalUnitName: null,
  openJournal: (hostId, unitName) => set({ journalOpen: true, journalHostId: hostId, journalUnitName: unitName }),
  closeJournal: () => set({ journalOpen: false }),
}));
