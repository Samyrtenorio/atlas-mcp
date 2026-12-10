// Cliente HTTP do Atlas. Também tem um "modo demo" (VITE_DEMO=true) que simula a API
// no navegador: útil para publicar só o frontend (ex.: Vercel) e para screenshots.
import { demoApi } from './demo';

export interface DocumentInfo {
  id: string;
  title: string;
  status: 'Queued' | 'Indexing' | 'Indexed' | 'Failed';
  chunkCount: number;
  error?: string | null;
  createdAt: string;
  indexedAt?: string | null;
}

export interface SearchHit {
  documentId: string;
  title: string;
  position: number;
  text: string;
  score: number;
  source: string;
}

export type AgentEvent =
  | { type: 'tools'; data: string[] }
  | { type: 'llm'; data: { model: string; round: number; ms: number; wantsTools: boolean } }
  | { type: 'tool_call'; data: { id: string; name: string; arguments: string } }
  | { type: 'tool_result'; data: { id: string; name: string; ms: number; output: string } }
  | { type: 'answer'; data: { content: string } }
  | { type: 'error'; data: { message: string } }
  | { type: 'done'; data: Record<string, never> };

export interface ChatTurn {
  role: 'user' | 'assistant';
  content: string;
}

export interface AtlasApi {
  listDocuments(): Promise<DocumentInfo[]>;
  upload(title: string, content: string): Promise<{ id: string }>;
  search(q: string, k?: number): Promise<SearchHit[]>;
  chat(messages: ChatTurn[], onEvent: (e: AgentEvent) => void, signal?: AbortSignal): Promise<void>;
}

const httpApi: AtlasApi = {
  async listDocuments() {
    const res = await fetch('/api/documents');
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    return res.json();
  },

  async upload(title, content) {
    const res = await fetch('/api/documents', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ title, content }),
    });
    if (!res.ok) throw new Error((await res.json()).detail ?? `HTTP ${res.status}`);
    return res.json();
  },

  async search(q, k = 5) {
    const res = await fetch(`/api/search?q=${encodeURIComponent(q)}&k=${k}`);
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    return res.json();
  },

  /**
   * POST com resposta em Server-Sent Events.
   * EventSource só faz GET, então lemos o corpo como stream e fazemos o parse
   * do protocolo SSE na mão: blocos separados por linha em branco,
   * com linhas "event: <tipo>" e "data: <json>".
   */
  async chat(messages, onEvent, signal) {
    const res = await fetch('/api/chat', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ messages }),
      signal,
    });
    if (!res.ok || !res.body) throw new Error(`HTTP ${res.status}`);

    const reader = res.body.pipeThrough(new TextDecoderStream()).getReader();
    let buffer = '';
    for (;;) {
      const { value, done } = await reader.read();
      if (done) break;
      buffer += value;

      let sep: number;
      while ((sep = buffer.indexOf('\n\n')) >= 0) {
        const block = buffer.slice(0, sep);
        buffer = buffer.slice(sep + 2);
        const type = block.match(/^event: (.+)$/m)?.[1];
        const data = block.match(/^data: (.+)$/m)?.[1];
        if (type && data) onEvent({ type, data: JSON.parse(data) } as AgentEvent);
      }
    }
  },
};

export const isDemo = import.meta.env.VITE_DEMO === 'true';
export const api: AtlasApi = isDemo ? demoApi : httpApi;
