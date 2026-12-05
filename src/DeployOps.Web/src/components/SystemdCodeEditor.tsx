import Editor, { type BeforeMount, type OnMount } from '@monaco-editor/react';
import { useAppStore } from '../stores/appStore';
import {
  BASE_MONACO_OPTIONS,
  getDeployOpsEditorTheme,
  MonacoLoadingFallback,
  registerDeployOpsThemes,
} from './monacoTheme';

export interface SystemdCodeEditorApi {
  insertText: (text: string) => void;
}

interface SystemdCodeEditorProps {
  value: string;
  onChange?: (value: string) => void;
  readOnly?: boolean;
  onReady?: (api: SystemdCodeEditorApi) => void;
  height?: string;
  className?: string;
}

const registerSystemdLanguage: BeforeMount = (monaco) => {
  registerDeployOpsThemes(monaco);
  if (monaco.languages.getLanguages().some((lang: { id: string }) => lang.id === 'systemd')) {
    return;
  }

  monaco.languages.register({ id: 'systemd' });

  monaco.languages.setLanguageConfiguration('systemd', {
    comments: {
      lineComment: '#',
    },
    brackets: [
      ['[', ']'],
      ['{', '}'],
      ['(', ')'],
    ],
    autoClosingPairs: [
      { open: '[', close: ']' },
      { open: '{', close: '}' },
      { open: '(', close: ')' },
      { open: '"', close: '"' },
      { open: "'", close: "'" },
    ],
    surroundingPairs: [
      { open: '[', close: ']' },
      { open: '{', close: '}' },
      { open: '(', close: ')' },
      { open: '"', close: '"' },
      { open: "'", close: "'" },
    ],
  });

  monaco.languages.setMonarchTokensProvider('systemd', {
    defaultToken: '',
    tokenPostfix: '.systemd',
    tokenizer: {
      root: [
        [/^\s*[#;].*$/, 'comment'],
        [/^\s*\[[^\]]*\]/, 'metatag'],
        [/^([A-Za-z][A-Za-z0-9-]*)(\s*)(=)/, ['key', '', 'delimiter']],
        [/\{\{[a-zA-Z0-9_]+\}\}/, 'variable'],
        [/%[a-zA-Z%]/, 'variable'],
        [
          /\b(?:true|false|yes|no|on-failure|on-abnormal|on-abort|on-watchdog|on-success|always|exec|simple|forking|oneshot|notify|idle|strict|full|read-only|SIGTERM|SIGINT|SIGKILL|SIGHUP|SIGQUIT)\b/,
          'keyword',
        ],
        [/\b\d+(?:[KMGTPE]|ms|us|s|min|h|d)?\b/, 'number'],
        [/=/, 'delimiter'],
        [/"([^"\\]|\\.)*$/, 'string.invalid'],
        [/'([^'\\]|\\.)*$/, 'string.invalid'],
        [/"/, 'string', '@string_double'],
        [/'/, 'string', '@string_single'],
        [/[ \t\r\n]+/, ''],
      ],
      string_double: [
        [/\{\{[a-zA-Z0-9_]+\}\}/, 'variable'],
        [/[^\\"{]+/, 'string'],
        [/\\./, 'string.escape'],
        [/\\$/, 'string.escape'],
        [/\{/, 'string'],
        [/"/, 'string', '@pop'],
      ],
      string_single: [
        [/\{\{[a-zA-Z0-9_]+\}\}/, 'variable'],
        [/[^\\'{]+/, 'string'],
        [/\\./, 'string.escape'],
        [/\\$/, 'string.escape'],
        [/\{/, 'string'],
        [/'/, 'string', '@pop'],
      ],
    },
  });
};

/**
 * Shared Monaco editor configured with systemd unit syntax highlighting and '#' comment toggling.
 */
export function SystemdCodeEditor({
  value,
  onChange,
  readOnly = false,
  onReady,
  height = '100%',
  className,
}: SystemdCodeEditorProps) {
  const { theme } = useAppStore();

  const handleMount: OnMount = (editor) => {
    if (!onReady) return;
    onReady({
      insertText: (text: string) => {
        if (readOnly) return;
        const selection = editor.getSelection();
        if (!selection) return;
        editor.executeEdits('insert-placeholder', [
          {
            range: selection,
            text,
            forceMoveMarkers: true,
          },
        ]);
        editor.focus();
      },
    });
  };

  return (
    <Editor
      height={height}
      className={className}
      language="systemd"
      theme={getDeployOpsEditorTheme(theme)}
      beforeMount={registerSystemdLanguage}
      onMount={handleMount}
      loading={<MonacoLoadingFallback />}
      value={value}
      onChange={(val) => onChange?.(val ?? '')}
      options={{
        ...BASE_MONACO_OPTIONS,
        readOnly,
        tabSize: 2,
        wordWrap: 'off',
      }}
    />
  );
}
