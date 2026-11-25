import { useEffect, useRef } from 'react';
import Editor, { type BeforeMount, type OnMount } from '@monaco-editor/react';
import { useAppStore } from '../stores/appStore';
import {
  BASE_MONACO_OPTIONS,
  getDeployOpsEditorTheme,
  MonacoLoadingFallback,
  registerDeployOpsThemes,
} from './monacoTheme';

interface NginxCodeEditorProps {
  value: string;
  onChange?: (value: string) => void;
  height?: string;
  className?: string;
  readOnly?: boolean;
  wordWrap?: 'on' | 'off';
  onSave?: () => void;
  onCursorChange?: (pos: { lineNumber: number; column: number }) => void;
  errorLine?: number | null;
  jumpTrigger?: number;
}

const registerNginxLanguage: BeforeMount = (monaco) => {
  registerDeployOpsThemes(monaco);
  if (monaco.languages.getLanguages().some((lang: { id: string }) => lang.id === 'nginx')) {
    return;
  }

  monaco.languages.register({ id: 'nginx' });

  monaco.languages.setLanguageConfiguration('nginx', {
    comments: {
      lineComment: '#',
    },
    brackets: [
      ['{', '}'],
      ['[', ']'],
      ['(', ')'],
    ],
    autoClosingPairs: [
      { open: '{', close: '}' },
      { open: '[', close: ']' },
      { open: '(', close: ')' },
      { open: '"', close: '"' },
      { open: "'", close: "'" },
    ],
    surroundingPairs: [
      { open: '{', close: '}' },
      { open: '[', close: ']' },
      { open: '(', close: ')' },
      { open: '"', close: '"' },
      { open: "'", close: "'" },
    ],
  });

  monaco.languages.setMonarchTokensProvider('nginx', {
    defaultToken: '',
    tokenPostfix: '.nginx',
    blockKeywords: [
      'http',
      'server',
      'location',
      'upstream',
      'events',
      'stream',
      'mail',
      'map',
      'geo',
      'types',
      'if',
      'limit_except',
      'split_clients',
      'match',
    ],
    directives: [
      'listen',
      'server_name',
      'root',
      'alias',
      'index',
      'try_files',
      'return',
      'rewrite',
      'break',
      'last',
      'internal',
      'include',
      'proxy_pass',
      'proxy_set_header',
      'proxy_http_version',
      'proxy_cache_bypass',
      'proxy_read_timeout',
      'proxy_connect_timeout',
      'proxy_send_timeout',
      'proxy_buffering',
      'proxy_buffer_size',
      'proxy_buffers',
      'proxy_busy_buffers_size',
      'proxy_redirect',
      'proxy_ssl_server_name',
      'fastcgi_pass',
      'fastcgi_param',
      'fastcgi_index',
      'fastcgi_split_path_info',
      'uwsgi_pass',
      'uwsgi_param',
      'scgi_pass',
      'scgi_param',
      'ssl_certificate',
      'ssl_certificate_key',
      'ssl_protocols',
      'ssl_ciphers',
      'ssl_prefer_server_ciphers',
      'ssl_session_cache',
      'ssl_session_timeout',
      'ssl_stapling',
      'ssl_stapling_verify',
      'ssl_trusted_certificate',
      'add_header',
      'expires',
      'error_page',
      'access_log',
      'error_log',
      'log_format',
      'client_max_body_size',
      'client_body_buffer_size',
      'gzip',
      'gzip_vary',
      'gzip_proxied',
      'gzip_comp_level',
      'gzip_min_length',
      'gzip_types',
      'keepalive_timeout',
      'keepalive',
      'worker_processes',
      'worker_connections',
      'multi_accept',
      'use',
      'user',
      'pid',
      'sendfile',
      'tcp_nopush',
      'tcp_nodelay',
      'types_hash_max_size',
      'server_tokens',
      'default_type',
      'charset',
      'allow',
      'deny',
      'auth_basic',
      'auth_basic_user_file',
      'limit_req',
      'limit_req_zone',
      'limit_conn',
      'limit_conn_zone',
      'set',
      'resolver',
    ],
    constants: [
      'on',
      'off',
      'always',
      'permanent',
      'redirect',
      'default_server',
      'ssl',
      'http2',
      'ipv6only',
      'TLSv1.2',
      'TLSv1.3',
      'public',
      'immutable',
      'auto',
    ],
    tokenizer: {
      root: [
        [/#.*$/, 'comment'],
        [/\$[a-zA-Z_][a-zA-Z0-9_]*/, 'variable'],
        [/~\*|\^~|!~\*|!~|~/, 'operator'],
        [/[{}()\[\];]/, 'delimiter'],
        [/"([^"\\]|\\.)*$/, 'string.invalid'],
        [/'([^'\\]|\\.)*$/, 'string.invalid'],
        [/"/, 'string', '@string_double'],
        [/'/, 'string', '@string_single'],
        [/\b\d+(?:\.\d+)?(?:[kKmMgG]|[mM]?s|[hHdDwW])?\b/, 'number'],
        [
          /[a-zA-Z_][a-zA-Z0-9_.-]*/,
          {
            cases: {
              '@blockKeywords': 'keyword',
              '@directives': 'type',
              '@constants': 'keyword',
              '@default': 'identifier',
            },
          },
        ],
        [/[ \t\r\n]+/, ''],
      ],
      string_double: [
        [/\$[a-zA-Z_][a-zA-Z0-9_]*/, 'variable'],
        [/[^\\"$]+/, 'string'],
        [/\\./, 'string.escape'],
        [/"/, 'string', '@pop'],
      ],
      string_single: [
        [/[^\\']+/, 'string'],
        [/\\./, 'string.escape'],
        [/'/, 'string', '@pop'],
      ],
    },
  });
};

type MonacoEditorInstance = Parameters<OnMount>[0];
type MonacoApi = Parameters<OnMount>[1];

/**
 * Monaco editor configured with Nginx syntax highlighting, Ctrl+S save shortcut, and error-line highlighting.
 */
export function NginxCodeEditor({
  value,
  onChange,
  height = '100%',
  className,
  readOnly = false,
  wordWrap = 'off',
  onSave,
  onCursorChange,
  errorLine = null,
  jumpTrigger = 0,
}: NginxCodeEditorProps) {
  const { theme } = useAppStore();
  const editorRef = useRef<MonacoEditorInstance | null>(null);
  const monacoRef = useRef<MonacoApi | null>(null);
  const decorationIdsRef = useRef<string[]>([]);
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
    monacoRef.current = monaco;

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

  useEffect(() => {
    const editor = editorRef.current;
    const monaco = monacoRef.current;
    if (!editor || !monaco) return;

    if (!errorLine || errorLine <= 0) {
      decorationIdsRef.current = editor.deltaDecorations(decorationIdsRef.current, []);
      return;
    }

    decorationIdsRef.current = editor.deltaDecorations(decorationIdsRef.current, [
      {
        range: new monaco.Range(errorLine, 1, errorLine, 1),
        options: {
          isWholeLine: true,
          className: 'nginx-error-line',
          glyphMarginClassName: 'nginx-error-glyph',
        },
      },
    ]);
    editor.revealLineInCenter(errorLine);
  }, [errorLine, jumpTrigger]);

  return (
    <Editor
      height={height}
      className={className}
      language="nginx"
      theme={getDeployOpsEditorTheme(theme)}
      beforeMount={registerNginxLanguage}
      loading={<MonacoLoadingFallback />}
      onMount={handleMount}
      value={value}
      onChange={(val) => onChange?.(val ?? '')}
      options={{
        ...BASE_MONACO_OPTIONS,
        readOnly,
        tabSize: 4,
        insertSpaces: true,
        wordWrap,
        glyphMargin: Boolean(errorLine),
      }}
    />
  );
}
