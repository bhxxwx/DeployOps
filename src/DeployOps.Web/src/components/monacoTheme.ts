import { createElement } from 'react';
import type { BeforeMount, EditorProps } from '@monaco-editor/react';
import { Loader2 } from 'lucide-react';

export const DEPLOYOPS_DARK_THEME = 'deployops-dark';
export const DEPLOYOPS_LIGHT_THEME = 'deployops-light';

type MonacoInstance = Parameters<BeforeMount>[0];
const registeredMonacos = new WeakSet<object>();

export function getDeployOpsEditorTheme(theme: 'dark' | 'light'): string {
  return theme === 'dark' ? DEPLOYOPS_DARK_THEME : DEPLOYOPS_LIGHT_THEME;
}

/**
 * Registers DeployOps dark & light Monaco themes aligned with the Tailwind Slate + Indigo palette.
 */
export function registerDeployOpsThemes(monaco: MonacoInstance): void {
  if (registeredMonacos.has(monaco as object)) {
    return;
  }
  registeredMonacos.add(monaco as object);

  monaco.editor.defineTheme(DEPLOYOPS_DARK_THEME, {
    base: 'vs-dark',
    inherit: true,
    rules: [
      { token: 'comment', foreground: '64748b', fontStyle: 'italic' },
      { token: 'keyword', foreground: 'a5b4fc' },
      { token: 'type', foreground: '7dd3fc' },
      { token: 'type.identifier', foreground: '7dd3fc' },
      { token: 'key', foreground: '7dd3fc' },
      { token: 'attribute.name', foreground: '7dd3fc' },
      { token: 'metatag', foreground: 'c4b5fd' },
      { token: 'tag', foreground: 'c4b5fd' },
      { token: 'string', foreground: '6ee7b7' },
      { token: 'string.value', foreground: '6ee7b7' },
      { token: 'string.escape', foreground: '34d399' },
      { token: 'string.invalid', foreground: 'fb7185' },
      { token: 'number', foreground: 'fcd34d' },
      { token: 'variable', foreground: 'fbbf24' },
      { token: 'delimiter', foreground: '94a3b8' },
    ],
    colors: {
      'editor.background': '#0b1120',
      'editorGutter.background': '#0b1120',
      'editor.foreground': '#e2e8f0',
      'editorLineNumber.foreground': '#475569',
      'editorLineNumber.activeForeground': '#94a3b8',
      'editor.lineHighlightBackground': '#1e293b55',
      'editor.lineHighlightBorder': '#00000000',
      'editor.selectionBackground': '#6366f140',
      'editor.inactiveSelectionBackground': '#6366f122',
      'editor.selectionHighlightBackground': '#6366f125',
      'editor.wordHighlightBackground': '#38bdf822',
      'editor.findMatchBackground': '#f59e0b45',
      'editor.findMatchHighlightBackground': '#f59e0b25',
      'editorCursor.foreground': '#818cf8',
      'editorIndentGuide.background1': '#1e293b',
      'editorIndentGuide.activeBackground1': '#334155',
      'editorWhitespace.foreground': '#334155',
      'editorBracketMatch.background': '#6366f128',
      'editorBracketMatch.border': '#6366f180',
      'editorWidget.background': '#0f172a',
      'editorWidget.foreground': '#e2e8f0',
      'editorWidget.border': '#334155',
      'editorHoverWidget.background': '#0f172a',
      'editorHoverWidget.border': '#334155',
      'editorSuggestWidget.background': '#0f172a',
      'editorSuggestWidget.border': '#334155',
      'editorSuggestWidget.selectedBackground': '#1e293b',
      'input.background': '#020617',
      'input.border': '#334155',
      'input.foreground': '#f1f5f9',
      focusBorder: '#6366f1',
      'scrollbar.shadow': '#00000000',
      'scrollbarSlider.background': '#94a3b838',
      'scrollbarSlider.hoverBackground': '#94a3b866',
      'scrollbarSlider.activeBackground': '#94a3b888',
      'editorOverviewRuler.border': '#00000000',
    },
  });

  monaco.editor.defineTheme(DEPLOYOPS_LIGHT_THEME, {
    base: 'vs',
    inherit: true,
    rules: [
      { token: 'comment', foreground: '94a3b8', fontStyle: 'italic' },
      { token: 'keyword', foreground: '4f46e5' },
      { token: 'type', foreground: '0369a1' },
      { token: 'type.identifier', foreground: '0369a1' },
      { token: 'key', foreground: '0369a1' },
      { token: 'attribute.name', foreground: '0369a1' },
      { token: 'metatag', foreground: '7c3aed' },
      { token: 'tag', foreground: '7c3aed' },
      { token: 'string', foreground: '047857' },
      { token: 'string.value', foreground: '047857' },
      { token: 'string.escape', foreground: '059669' },
      { token: 'string.invalid', foreground: 'e11d48' },
      { token: 'number', foreground: 'b45309' },
      { token: 'variable', foreground: 'd97706' },
      { token: 'delimiter', foreground: '64748b' },
    ],
    colors: {
      'editor.background': '#ffffff',
      'editorGutter.background': '#f8fafc',
      'editor.foreground': '#0f172a',
      'editorLineNumber.foreground': '#94a3b8',
      'editorLineNumber.activeForeground': '#475569',
      'editor.lineHighlightBackground': '#f1f5f9aa',
      'editor.lineHighlightBorder': '#00000000',
      'editor.selectionBackground': '#6366f128',
      'editor.inactiveSelectionBackground': '#6366f116',
      'editor.selectionHighlightBackground': '#6366f118',
      'editor.findMatchBackground': '#f59e0b45',
      'editor.findMatchHighlightBackground': '#f59e0b22',
      'editorCursor.foreground': '#4f46e5',
      'editorIndentGuide.background1': '#e2e8f0',
      'editorIndentGuide.activeBackground1': '#cbd5e1',
      'editorBracketMatch.background': '#6366f11a',
      'editorBracketMatch.border': '#6366f170',
      'editorWidget.background': '#ffffff',
      'editorWidget.foreground': '#0f172a',
      'editorWidget.border': '#cbd5e1',
      'editorHoverWidget.background': '#ffffff',
      'editorHoverWidget.border': '#cbd5e1',
      'editorSuggestWidget.background': '#ffffff',
      'editorSuggestWidget.border': '#cbd5e1',
      'editorSuggestWidget.selectedBackground': '#eef2ff',
      'input.background': '#f8fafc',
      'input.border': '#cbd5e1',
      'input.foreground': '#0f172a',
      focusBorder: '#4f46e5',
      'scrollbar.shadow': '#00000000',
      'scrollbarSlider.background': '#94a3b840',
      'scrollbarSlider.hoverBackground': '#94a3b870',
      'scrollbarSlider.activeBackground': '#64748b80',
      'editorOverviewRuler.border': '#00000000',
    },
  });
}

export const BASE_MONACO_OPTIONS: NonNullable<EditorProps['options']> = {
  minimap: { enabled: false },
  fontSize: 13,
  lineHeight: 21,
  fontFamily: "'JetBrains Mono', 'Cascadia Code', 'Fira Code', Consolas, 'Courier New', monospace",
  scrollBeyondLastLine: false,
  automaticLayout: true,
  renderLineHighlight: 'line',
  padding: { top: 10, bottom: 10 },
  smoothScrolling: true,
  cursorBlinking: 'smooth',
  cursorSmoothCaretAnimation: 'on',
  overviewRulerBorder: false,
  hideCursorInOverviewRuler: true,
  scrollbar: {
    verticalScrollbarSize: 8,
    horizontalScrollbarSize: 8,
    useShadows: false,
  },
};

export function MonacoLoadingFallback() {
  return createElement(
    'div',
    {
      className:
        'h-full w-full flex items-center justify-center gap-2 text-xs text-slate-400 bg-white dark:bg-[#0b1120]',
    },
    createElement(Loader2, { className: 'w-4 h-4 animate-spin text-indigo-500' }),
    createElement('span', null, '正在初始化编辑器...')
  );
}
