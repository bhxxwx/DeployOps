export type LogSeverity = 'error' | 'warn' | 'success' | 'info' | 'debug' | 'meta' | 'default';

export interface ParsedJournalLine {
  timestamp?: string;
  hostProc?: string;
  body: string;
  severity: LogSeverity;
}

// eslint-disable-next-line no-control-regex
const ANSI_REGEX = /\x1B\[[0-9;?]*[ -/]*[@-~]/g;
const SYSLOG_LINE_REGEX = /^([A-Z][a-z]{2}\s+\d{1,2}\s+\d{2}:\d{2}:\d{2}|\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:?\d{2})?)\s+(\S+\s+\S+?):\s*(.*)$/;
const SERILOG_FILE_LINE_REGEX = /^(\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}\.\d+\s+[+-]\d{2}:\d{2})\s+\[([A-Z]{3})\]\s+\[(.*?)\]\s+(.*)$/;

export function stripAnsi(text: string): string {
  return text.replace(ANSI_REGEX, '');
}

export function detectJournalSeverity(body: string): LogSeverity {
  if (/^--\s.*\s--$/.test(body.trim())) return 'meta';

  if (
    /\b(fail|crit|fatal|error|err|exception|unhandled|panic|segfault)\b/i.test(body) ||
    /\[(ERR|FTL)\]/i.test(body) ||
    /^\s+at\s+\S+\(/i.test(body) ||
    /Failed with result|Main process exited|Address already in use/i.test(body)
  ) {
    return 'error';
  }

  if (
    /\b(warn|warning|deprecated|timeout|timed out|retrying)\b/i.test(body) ||
    /\[(WRN)\]/i.test(body)
  ) {
    return 'warn';
  }

  if (
    /Now listening on|Application started|Started\s+\S+|Succeeded|active \(running\)/i.test(body)
  ) {
    return 'success';
  }

  if (/\b(info)\b:|\[(INF)\]/i.test(body)) {
    return 'info';
  }

  if (/\b(dbug|trce|debug|trace)\b:|\[(DBG|VRB)\]/i.test(body)) {
    return 'debug';
  }

  return 'default';
}

export function parseJournalLine(rawLine: string): ParsedJournalLine {
  const clean = stripAnsi(rawLine);
  const trimmed = clean.trim();

  if (trimmed.startsWith('--') && trimmed.endsWith('--')) {
    return { body: clean, severity: 'meta' };
  }

  const m = SYSLOG_LINE_REGEX.exec(clean);
  if (m) {
    const [, timestamp, hostProc, body] = m;
    return {
      timestamp,
      hostProc,
      body,
      severity: detectJournalSeverity(body),
    };
  }

  return {
    body: clean,
    severity: detectJournalSeverity(clean),
  };
}

export function getJournalRowClasses(severity: LogSeverity): { rowBg: string; bodyText: string } {
  switch (severity) {
    case 'error':
      return { rowBg: 'bg-rose-500/8', bodyText: 'text-rose-400' };
    case 'warn':
      return { rowBg: 'bg-amber-500/5', bodyText: 'text-amber-300' };
    case 'success':
      return { rowBg: '', bodyText: 'text-emerald-400' };
    case 'info':
      return { rowBg: '', bodyText: 'text-sky-300' };
    case 'debug':
      return { rowBg: '', bodyText: 'text-slate-400' };
    case 'meta':
      return { rowBg: 'bg-indigo-500/8', bodyText: 'text-indigo-300' };
    default:
      return { rowBg: '', bodyText: 'text-slate-200' };
  }
}

export function getSerilogLevelRank(level: string): number {
  switch (level.toUpperCase()) {
    case 'VRB': return 0;
    case 'DBG': return 1;
    case 'INF': return 2;
    case 'WRN': return 3;
    case 'ERR': return 4;
    case 'FTL': return 5;
    default: return 2;
  }
}

export function getSerilogBadgeClass(level: string): string {
  switch (level.toUpperCase()) {
    case 'FTL':
    case 'ERR':
      return 'bg-rose-500/20 text-rose-400 border-rose-500/30';
    case 'WRN':
      return 'bg-amber-500/20 text-amber-300 border-amber-500/30';
    case 'INF':
      return 'bg-sky-500/15 text-sky-300 border-sky-500/30';
    default:
      return 'bg-slate-700/50 text-slate-400 border-slate-600/40';
  }
}

export function getSerilogMessageClass(level: string): string {
  switch (level.toUpperCase()) {
    case 'FTL':
    case 'ERR':
      return 'text-rose-300';
    case 'WRN':
      return 'text-amber-200';
    case 'DBG':
    case 'VRB':
      return 'text-slate-400';
    default:
      return 'text-slate-200';
  }
}

export function parseSerilogFileContent(content: string): {
  timestamp: string;
  level: string;
  sourceContext: string;
  message: string;
}[] {
  const result: { timestamp: string; level: string; sourceContext: string; message: string }[] = [];
  for (const line of content.split(/\r?\n/)) {
    if (!line.trim()) continue;
    const m = SERILOG_FILE_LINE_REGEX.exec(line);
    if (m) {
      result.push({
        timestamp: m[1],
        level: m[2],
        sourceContext: m[3],
        message: m[4],
      });
    } else if (result.length > 0) {
      // Continuation line (e.g. exception stack trace)
      const prev = result[result.length - 1];
      prev.message = `${prev.message}\n${line}`;
    } else {
      result.push({ timestamp: '', level: 'INF', sourceContext: '', message: line });
    }
  }
  return result;
}
