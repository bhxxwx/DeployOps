import { useEffect, useRef } from 'react';
import Editor, { type OnMount } from '@monaco-editor/react';
import { useAppStore } from '../stores/appStore';
import {
  BASE_MONACO_OPTIONS,
  getDeployOpsEditorTheme,
  MonacoLoadingFallback,
  registerDeployOpsThemes,
} from './monacoTheme';

interface ProjectCodeEditorProps {
  value: string;
  fileName: string;
  onChange?: (value: string) => void;
  onSave?: () => void;
  onCursorChange?: (pos: { lineNumber: number; column: number }) => void;
  readOnly?: boolean;
  wordWrap?: 'on' | 'off';
  height?: string;
  className?: string;
}

export function detectMonacoLanguage(fileName: string): string {
  const lower = fileName.trim().toLowerCase();
  if (lower === 'dockerfile' || lower.startsWith('dockerfile.')) return 'dockerfile';
  if (lower === '.env' || lower.startsWith('.env.')) return 'ini';

  const dotIdx = lower.lastIndexOf('.');
  if (dotIdx < 0) return 'plaintext';
  const ext = lower.slice(dotIdx);

  switch (ext) {
    case '.json':
    case '.jsonc':
      return 'json';
    case '.yml':
    case '.yaml':
      return 'yaml';
    case '.xml':
    case '.csproj':
    case '.fsproj':
    case '.vbproj':
    case '.props':
    case '.targets':
    case '.config':
    case '.svg':
      return 'xml';
    case '.cs':
      return 'csharp';
    case '.ts':
    case '.tsx':
    case '.mts':
    case '.cts':
      return 'typescript';
    case '.js':
    case '.jsx':
    case '.mjs':
    case '.cjs':
      return 'javascript';
    case '.sh':
    case '.bash':
    case '.zsh':
      return 'shell';
    case '.sql':
      return 'sql';
    case '.html':
    case '.htm':
      return 'html';
    case '.css':
    case '.scss':
    case '.less':
      return 'css';
    case '.md':
    case '.markdown':
      return 'markdown';
    case '.py':
      return 'python';
    case '.ini':
    case '.conf':
    case '.toml':
    case '.properties':
    case '.service':
    case '.timer':
      return 'ini';
    default:
      return 'plaintext';
  }
}

type MonacoEditorInstance = Parameters<OnMount>[0];

export function ProjectCodeEditor({
  value,
  fileName,
  onChange,
  onSave,
  onCursorChange,
  readOnly = false,
  wordWrap = 'off',
  height = '100%',
  className,
}: ProjectCodeEditorProps) {
  const { theme } = useAppStore();
  const editorRef = useRef<MonacoEditorInstance | null>(null);
  const onSaveRef = useRef<(() => void) | undefined>(onSave);
  const onCursorChangeRef = useRef<((pos: { lineNumber: number; column: number }) => void) | undefined>(onCursorChange);
  const cursorDisposableRef = useRef<{ dispose: () => void } | null>(null);

  useEffect(() => {
    onSaveRef.current = onSave;
  }, [onSave]);

  useEffect(() => {
    onCursorChangeRef.current = onCursorChange;
  }, [onCursorChange]);

  useEffect(() => {
    return () => {
      cursorDisposableRef.current?.dispose();
    };
  }, []);

  const handleMount: OnMount = (editor, monaco) => {
    editorRef.current = editor;
    editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyS, () => {
      onSaveRef.current?.();
    });

    cursorDisposableRef.current?.dispose();
    cursorDisposableRef.current = editor.onDidChangeCursorPosition((e) => {
      onCursorChangeRef.current?.({
        lineNumber: e.position.lineNumber,
        column: e.position.column,
      });
    });

    const pos = editor.getPosition();
    if (pos) {
      onCursorChangeRef.current?.({ lineNumber: pos.lineNumber, column: pos.column });
    }
  };

  return (
    <Editor
      height={height}
      className={className}
      language={detectMonacoLanguage(fileName)}
      theme={getDeployOpsEditorTheme(theme)}
      beforeMount={registerDeployOpsThemes}
      loading={<MonacoLoadingFallback />}
      onMount={handleMount}
      value={value}
      onChange={(val) => onChange?.(val ?? '')}
      options={{
        ...BASE_MONACO_OPTIONS,
        readOnly,
        tabSize: 2,
        insertSpaces: true,
        wordWrap,
      }}
    />
  );
}
