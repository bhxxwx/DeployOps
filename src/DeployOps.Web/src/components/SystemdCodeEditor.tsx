import Editor, { type BeforeMount } from '@monaco-editor/react';
import { useAppStore } from '../stores/appStore';
import {
  BASE_MONACO_OPTIONS,
  getDeployOpsEditorTheme,
  MonacoLoadingFallback,
  registerDeployOpsThemes,
} from './monacoTheme';

interface SystemdCodeEditorProps {
  value: string;
  onChange: (value: string) => void;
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
        [/[^\\"]+/, 'string'],
        [/\\./, 'string.escape'],
        [/\\$/, 'string.escape'],
        [/"/, 'string', '@pop'],
      ],
      string_single: [
        [/[^\\']+/, 'string'],
        [/\\./, 'string.escape'],
        [/\\$/, 'string.escape'],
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
  height = '100%',
  className,
}: SystemdCodeEditorProps) {
  const { theme } = useAppStore();

  return (
    <Editor
      height={height}
      className={className}
      language="systemd"
      theme={getDeployOpsEditorTheme(theme)}
      beforeMount={registerSystemdLanguage}
      loading={<MonacoLoadingFallback />}
      value={value}
      onChange={(val) => onChange(val ?? '')}
      options={{
        ...BASE_MONACO_OPTIONS,
        tabSize: 2,
        wordWrap: 'off',
      }}
    />
  );
}
