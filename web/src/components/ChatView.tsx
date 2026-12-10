import { useRef, useState } from 'react';
import { api, type AgentEvent, type ChatTurn } from '../lib/api';

interface TraceStep {
  id: string;
  kind: 'llm' | 'tool';
  title: string;
  detail: string;
  ms?: number;
  pending?: boolean;
}

interface Message extends ChatTurn {
  trace?: TraceStep[];
}

const SUGGESTIONS = [
  'O que fazer quando a API de pagamentos fica lenta?',
  'Por que escolhemos pgvector?',
  'Quando usar Kafka e quando usar RabbitMQ?',
  'Qual o tamanho máximo de um pull request?',
];

/** Markdown mínimo e seguro: escapa o HTML antes de aplicar a formatação. */
function render(md: string): string {
  const esc = md.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  return esc
    .replace(/\*\*(.+?)\*\*/g, '<strong>$1</strong>')
    .replace(/`([^`]+)`/g, '<code>$1</code>')
    .replace(/\[([^\]]+#\d+)\]/g, '<span class="cite">$1</span>')
    .replace(/\n/g, '<br/>');
}

export function ChatView() {
  const [messages, setMessages] = useState<Message[]>([]);
  const [input, setInput] = useState('');
  const [busy, setBusy] = useState(false);
  const abort = useRef<AbortController | null>(null);

  async function send(text: string) {
    if (!text.trim() || busy) return;
    const history: ChatTurn[] = [...messages.map(({ role, content }) => ({ role, content })), { role: 'user', content: text }];
    setMessages([...history, { role: 'assistant', content: '', trace: [] }]);
    setInput('');
    setBusy(true);
    abort.current = new AbortController();

    // Atualiza só a última mensagem (a do assistente) de forma imutável.
    const patchLast = (fn: (m: Message) => Message) =>
      setMessages(prev => [...prev.slice(0, -1), fn(prev[prev.length - 1])]);

    const onEvent = (e: AgentEvent) => {
      switch (e.type) {
        case 'llm':
          patchLast(m => ({ ...m, trace: [...(m.trace ?? []), {
            id: `llm-${e.data.round}`, kind: 'llm', title: `${e.data.model} · rodada ${e.data.round}`,
            detail: e.data.wantsTools ? 'decidiu chamar tools' : 'gerou a resposta final', ms: e.data.ms }] }));
          break;
        case 'tool_call':
          patchLast(m => ({ ...m, trace: [...(m.trace ?? []), {
            id: e.data.id, kind: 'tool', title: `MCP · ${e.data.name}`, detail: e.data.arguments, pending: true }] }));
          break;
        case 'tool_result':
          patchLast(m => ({ ...m, trace: (m.trace ?? []).map(t => t.id === e.data.id
            ? { ...t, pending: false, ms: e.data.ms, detail: `${t.detail}\n→ ${summarize(e.data.output)}` } : t) }));
          break;
        case 'answer':
          patchLast(m => ({ ...m, content: e.data.content }));
          break;
        case 'error':
          patchLast(m => ({ ...m, content: `⚠ ${e.data.message}` }));
          break;
      }
    };

    try {
      await api.chat(history, onEvent, abort.current.signal);
    } catch (err) {
      if ((err as Error).name !== 'AbortError') patchLast(m => ({ ...m, content: '⚠ Não foi possível falar com o agente.' }));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="chat">
      <div className="messages">
        {messages.length === 0 && (
          <div className="welcome">
            <h1>Pergunte à base de conhecimento</h1>
            <p>O agente usa as tools do <b>servidor MCP</b> para buscar em ADRs, runbooks e guias — e cita as fontes.</p>
            <div className="suggestions">
              {SUGGESTIONS.map(s => <button key={s} onClick={() => send(s)}>{s}</button>)}
            </div>
          </div>
        )}
        {messages.map((m, i) => (
          <div key={i} className={`msg ${m.role}`}>
            {m.trace && m.trace.length > 0 && (
              <ol className="trace">
                {m.trace.map(t => (
                  <li key={t.id} className={`${t.kind} ${t.pending ? 'pending' : ''}`}>
                    <div className="trace-head">
                      <span className="mono">{t.title}</span>
                      {t.ms !== undefined && <span className="mono ms">{t.ms} ms</span>}
                    </div>
                    <pre>{t.detail}</pre>
                  </li>
                ))}
              </ol>
            )}
            {m.content
              ? <div className="bubble" dangerouslySetInnerHTML={{ __html: render(m.content) }} />
              : m.role === 'assistant' && <div className="bubble typing"><i /><i /><i /></div>}
          </div>
        ))}
      </div>

      <form className="composer" onSubmit={e => { e.preventDefault(); send(input); }}>
        <input value={input} onChange={e => setInput(e.target.value)} placeholder="Pergunte sobre arquitetura, incidentes, processos…" />
        {busy
          ? <button type="button" onClick={() => abort.current?.abort()}>Parar</button>
          : <button type="submit" disabled={!input.trim()}>Enviar ↵</button>}
      </form>
    </div>
  );
}

function summarize(output: string): string {
  try {
    const parsed = JSON.parse(output);
    if (Array.isArray(parsed)) return `${parsed.length} resultado(s): ${parsed.map((h: { source?: string; score?: number }) => `${h.source} (${h.score})`).join(', ')}`;
  } catch { /* não era JSON */ }
  return output.length > 160 ? output.slice(0, 160) + '…' : output;
}
